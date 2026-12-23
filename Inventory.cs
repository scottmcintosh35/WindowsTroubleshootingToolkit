using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace WindowsTroubleshootingToolkit;

internal record InventoryRow(string Section, string Name, string Value);

internal static class Inventory
{
    private const string WindowsKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion";
    private const string VersionKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
    private const string SessionKey = @"SYSTEM\CurrentControlSet\Control\Session Manager";
    private const string BiosKey = @"HARDWARE\DESCRIPTION\System\BIOS";

    private static string Read(string path, string name)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(path);
            return key?.GetValue(name)?.ToString()?.Trim() ?? "";
        }
        catch { return ""; }
    }

    private static string Join(params string?[] values) =>
        string.Join("  /  ", values.Where(v => !string.IsNullOrWhiteSpace(v)));

    internal static string RebootStatus()
    {
        List<string> reasons = [];
        bool unknown = false;
        try
        {
            using var cbs = Registry.LocalMachine.OpenSubKey(WindowsKey + @"\Component Based Servicing\RebootPending");
            if (cbs != null) reasons.Add("Windows servicing");
        }
        catch { unknown = true; }
        try
        {
            using var update = Registry.LocalMachine.OpenSubKey(WindowsKey + @"\WindowsUpdate\Auto Update\RebootRequired");
            if (update != null) reasons.Add("Windows Update");
        }
        catch { unknown = true; }
        try
        {
            using var session = Registry.LocalMachine.OpenSubKey(SessionKey);
            if (session == null) unknown = true;
            if (session?.GetValue("PendingFileRenameOperations") is string[] paths && paths.Any(s => s.Length != 0))
                reasons.Add("pending file changes");
        }
        catch { unknown = true; }
        return FormatRestart(reasons,unknown);
    }

    internal static string FormatRestart(List<string> reasons,bool unknown)
    {
        if(reasons.Count==1 && reasons[0]=="pending file changes")
            return unknown?"Unknown - pending file changes, incomplete access":"Info - pending file changes only";
        if (reasons.Count != 0) return "Pending · " + string.Join(", ", reasons);
        return unknown ? "Unknown · incomplete access" : "No common indicators found";
    }

    private static async Task<List<InventoryRow>> ProbeAsync(CancellationToken token)
    {
        using var resource = typeof(Inventory).Assembly.GetManifestResourceStream("Toolkit.Inventory.ps1")
            ?? throw new InvalidDataException("Inventory script missing.");
        using var reader = new StreamReader(resource);
        var options = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            ArgumentList = { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", await reader.ReadToEndAsync(token) }
        };
        ToolkitActions.PrepareChild(options);
        using var child = Process.Start(options) ?? throw new InvalidOperationException();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(35));
        try
        {
            var output = child.StandardOutput.ReadToEndAsync(limit.Token);
            var errors = child.StandardError.ReadToEndAsync(limit.Token);
            await child.WaitForExitAsync(limit.Token);
            await errors;
            if (child.ExitCode != 0) throw new InvalidDataException();
            return JsonSerializer.Deserialize<List<InventoryRow>>(await output) ?? [];
        }
        finally
        {
            try { if (!child.HasExited) child.Kill(true); } catch (InvalidOperationException) { }
        }
    }

    internal static async Task<List<InventoryRow>> ReadAsync(CancellationToken token)
    {
        List<InventoryRow> rows = [new("Overview", "Computer", Environment.MachineName)];
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            rows.Add(new("Overview", "Toolkit account", identity.Name));
        }
        catch { rows.Add(new("Overview", "Toolkit account", Environment.UserName)); }
        var build = Read(VersionKey, "CurrentBuildNumber");
        var revision = Read(VersionKey, "UBR");
        rows.Add(new("Overview", "Windows version", Join(Read(VersionKey, "DisplayVersion"),
            "Build " + (build.Length == 0 ? Environment.OSVersion.Version.ToString() : build + (revision.Length == 0 ? "" : "." + revision)))));
        rows.Add(new("Overview", "Reboot status", RebootStatus()));
        var probe = ProbeAsync(token);
        AddNetwork(rows);
        AddVolumes(rows);
        AddSoftware(rows, token);
        try { rows.AddRange(await probe); }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            rows.Add(new("Overview", "Device query", "Unavailable · check local PowerShell and CIM access, then refresh."));
        }
        token.ThrowIfCancellationRequested();
        void Fallback(string section, string name, string value = "")
        {
            var index = rows.FindIndex(r => r.Section == section && r.Name == name);
            if (index >= 0 && (rows[index].Value != "Unavailable" || value.Length == 0)) return;
            var item = new InventoryRow(section, name, value.Length == 0 ? "Unavailable" : value);
            if (index < 0) rows.Add(item); else rows[index] = item;
        }
        Fallback("Overview", "Make and model", Join(Read(BiosKey, "SystemManufacturer"), Read(BiosKey, "SystemProductName")));
        Fallback("Overview", "Service tag / serial");
        Fallback("Overview", "Console user");
        if (!rows.Any(r => r.Name is "Domain" or "Workgroup")) Fallback("Overview", "Domain / workgroup");
        Fallback("Overview", "TPM");
        Fallback("Overview", "Secure Boot");
        Fallback("Hardware", "BIOS", Join(Read(BiosKey, "BIOSVendor"), Read(BiosKey, "BIOSVersion"), Read(BiosKey, "BIOSReleaseDate")));
        Fallback("Hardware", "Processor", Read(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString"));
        foreach (var name in new[] { "Physical disk", "Graphics", "Monitor" }) Fallback("Hardware", name);
        if (!rows.Any(r => r.Name.StartsWith("RAM ", StringComparison.Ordinal))) Fallback("Hardware", "RAM modules");
        return rows.OrderBy(r => Array.IndexOf(new[] { "Overview", "Hardware", "Network", "Software" }, r.Section)).ToList();
    }

    private static void AddVolumes(List<InventoryRow> rows)
    {
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (drive.DriveType != DriveType.Fixed || !drive.IsReady || drive.TotalSize <= 0) continue;
                    rows.Add(new("Hardware", "Volume " + drive.Name, $"{drive.TotalFreeSpace / 1073741824d:N1} GiB free of {drive.TotalSize / 1073741824d:N1} GiB  /  {drive.DriveFormat}"));
                }
                catch { rows.Add(new("Hardware", "Volume " + drive.Name, "Unavailable")); }
            }
        }
        catch { rows.Add(new("Hardware", "Volumes", "Unavailable")); }
    }

    private static void AddNetwork(List<InventoryRow> rows)
    {
        try
        {
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces()
                         .Where(a => a.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                         .OrderByDescending(a => a.OperationalStatus == OperationalStatus.Up))
            {
                try
                {
                    var ip = adapter.GetIPProperties();
                    var mac = BitConverter.ToString(adapter.GetPhysicalAddress().GetAddressBytes());
                    var addresses = ip.UnicastAddresses.OrderBy(a => a.Address.AddressFamily == AddressFamily.InterNetwork ? 0 : 1)
                        .Select(a => a.Address.ToString());
                    string gateway = string.Join(", ", ip.GatewayAddresses.Select(g => g.Address));
                    string dns = string.Join(", ", ip.DnsAddresses);
                    rows.Add(new("Network", adapter.Name, Join(adapter.OperationalStatus.ToString(), adapter.Description,
                        "IP " + string.Join(", ", addresses.DefaultIfEmpty("unassigned")), mac.Length > 0 ? "MAC " + mac : null,
                        gateway.Length > 0 ? "Gateway " + gateway : null, dns.Length > 0 ? "DNS " + dns : null)));
                }
                catch { rows.Add(new("Network", adapter.Name, "Unavailable")); }
            }
        }
        catch { rows.Add(new("Network", "Adapters", "Unavailable")); }
        if (!rows.Any(r => r.Section == "Network")) rows.Add(new("Network", "Adapters", "No adapters reported"));
    }

    private static void AddSoftware(List<InventoryRow> rows, CancellationToken token)
    {
        var apps = new HashSet<InventoryRow>();
        bool partial = false;
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var uninstall = root.OpenSubKey(WindowsKey + @"\Uninstall");
                if (uninstall == null) continue;
                foreach (var key in uninstall.GetSubKeyNames())
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        using var app = uninstall.OpenSubKey(key);
                        if (app?.GetValue("DisplayName") is not string title || string.IsNullOrWhiteSpace(title) ||
                            app.GetValue("SystemComponent") is 1) continue;
                        apps.Add(new("Software", title.Trim(), Join(app.GetValue("DisplayVersion") as string,
                            app.GetValue("Publisher") as string, hive == RegistryHive.LocalMachine ? "Machine" : "Current user")));
                    }
                    catch { partial = true; }
                }
            }
            catch (Exception) when (!token.IsCancellationRequested) { partial = true; }
        }
        rows.AddRange(apps.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase));
        if (partial || apps.Count == 0)
            rows.Add(new("Software", "Registry coverage", partial ? "Some entries could not be read." : "No registered desktop apps found."));
    }
}
