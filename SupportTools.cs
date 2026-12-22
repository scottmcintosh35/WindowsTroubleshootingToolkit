using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace WindowsTroubleshootingToolkit;

internal static class SupportTools
{
    internal const string Restart = @"shutdown /m \\{computer} /r /t {seconds}";
    internal const string PowerOff = @"shutdown /m \\{target} /s /t {seconds}";
    internal const string Cancel = @"shutdown /a /m \\{target}";
    internal const string Share = @"explorer \\{target}\{adminshare}";
    internal const string QuickAssist = "ms-quick-assist:";

    private static readonly HashSet<string> Windows = new(StringComparer.Ordinal)
    {
        "dsa.msc", "gpmc.msc", QuickAssist, Share, "mstsc /v:{target}",
        "compmgmt.msc /computer:{target}", "eventvwr.exe {target}",
        "services.msc /computer:{target}", "fsmgmt.msc /computer:{target}"
    };

    internal static bool IsWindow(string command) => Windows.Contains(command);

    internal static void CheckTool(Tool tool)
    {
        if (IsWindow(tool.Command) && !tool.OpenWindow)
            throw new InvalidDataException($"Enable OpenWindow for {tool.Label}.");
        bool changes = tool.Command is Restart or PowerOff or Cancel or "gpupdate /force /wait:300" or "w32tm /resync";
        if ((changes && (!tool.NeedsAdmin || !tool.Confirm)) || (tool.Command == Share && !tool.Confirm))
            throw new InvalidDataException($"Restore the required administrator or confirmation settings for {tool.Label}.");
    }

    internal static string Target(string name)
    {
        string candidate = name.Trim().TrimEnd('.');
        if (Regex.IsMatch(candidate, @"\A[0-9.]+\z"))
        {
            if (candidate.Split('.').Length == 4 &&
                IPAddress.TryParse(candidate, out var ip) && ip.ToString() == candidate &&
                ip.GetAddressBytes()[0] is > 0 and < 224 && !IPAddress.IsLoopback(ip))
                return candidate;
            throw new ArgumentException("Enter a single remote PC name or a valid IPv4 address.");
        }
        if (candidate.Length is 0 or > 253 || candidate.Split('.').Any(label =>
            !Regex.IsMatch(label, @"\A[A-Za-z0-9](?:[A-Za-z0-9_-]{0,61}[A-Za-z0-9])?\z")))
            throw new ArgumentException("Enter one PC name without slashes, spaces, ports or switches.");
        string first = candidate.Split('.')[0];
        if (first.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            first.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Enter a remote PC, not this computer.");
        return candidate;
    }

    internal static string AdministrativeShare(string value)
    {
        string name = value.Trim().ToUpperInvariant();
        if (name.Length == 1 && char.IsAsciiLetter(name[0])) name += "$";
        if (!Regex.IsMatch(name, @"\A(?:[A-Z]|ADMIN)\$\z"))
            throw new ArgumentException("Enter a drive share such as C$ or ADMIN$. Paths are not accepted.");
        return name;
    }

    internal static string Mac(string input)
    {
        if (!Regex.IsMatch(input, @"\A(?:[0-9a-fA-F]{12}|(?:[0-9a-fA-F]{2}[:-]){5}[0-9a-fA-F]{2})\z"))
            throw new ArgumentException("Enter a six-pair MAC address such as 02-11-22-33-44-55.");
        byte[] octets = Convert.FromHexString(input.Replace("-", "").Replace(":", ""));
        if ((octets[0] & 1) != 0 || octets.All(b => b == 0))
            throw new ArgumentException("A single device MAC address is required.");
        return BitConverter.ToString(octets);
    }

    internal static CommandStep Window(Tool tool, IReadOnlyDictionary<string, string> values)
    {
        string SystemFile(string file) => Path.Combine(Environment.SystemDirectory, file);
        if (!IsWindow(tool.Command)) throw new InvalidDataException("Unknown support window.");
        if (tool.Command is "dsa.msc" or "gpmc.msc") return new(SystemFile("mmc.exe"), [SystemFile(tool.Command)]);
        if (tool.Command == QuickAssist)
        {
            string legacyPath = SystemFile("quickassist.exe");
            return new(File.Exists(legacyPath) ? legacyPath : QuickAssist, []);
        }

        string target = Target(values["target"]);
        return tool.Command switch
        {
            "mstsc /v:{target}" => new(SystemFile("mstsc.exe"), ["/v:" + target]),
            "eventvwr.exe {target}" => new(SystemFile("eventvwr.exe"), [target]),
            Share => new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                [@"\\" + target + @"\" + AdministrativeShare(values["adminshare"])]),
            _ => new(SystemFile("mmc.exe"), [SystemFile(tool.Command.Split(' ')[0]), "/computer:" + target])
        };
    }

    internal static bool IsPolicyReport(CommandStep step) =>
        Path.GetFileName(step.FileName).Equals("gpresult.exe", StringComparison.OrdinalIgnoreCase)
        && step.Arguments.SequenceEqual(new[] { "/h", "GroupPolicy.html" }, StringComparer.OrdinalIgnoreCase);

    internal static string ReportPath(string directory) => Path.Combine(directory, "GroupPolicy.html");

    internal static void OpenReport(string path)
    {
        if (!File.Exists(path) || new FileInfo(path).Length == 0)
            throw new IOException("Windows did not write a Group Policy report.");
        using var browser = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    internal const string DomainMember = """
        $pc = Get-CimInstance -ClassName Win32_ComputerSystem
        if (-not $pc.PartOfDomain) { throw 'This PC is not joined to a Windows Active Directory domain.' }
        if ($pc.DomainRole -notin 1,3) { throw 'Use this only on a domain member workstation or member server. Domain controllers are excluded.' }
        "Computer: $($pc.Name)   Domain: $($pc.Domain)"
        """ + "\n";

    internal const string TrustCheck = DomainMember + """
        if (-not (Test-ComputerSecureChannel -ErrorAction Stop)) {
            throw 'The secure channel could not be verified. Check domain DNS, connectivity and time before attempting a repair.'
        }
        'The secure channel is healthy.'
        """;

    internal const string TrustRepair = DomainMember + """
        if (Test-ComputerSecureChannel -ErrorAction Stop) { 'Trust is healthy. No change made.'; return }
        if (-not (Test-ComputerSecureChannel -Repair -Confirm:$false -ErrorAction Stop)) {
            throw 'Repair failed. Check domain connectivity and the permissions of the current Windows account.'
        }
        if (-not (Test-ComputerSecureChannel -ErrorAction Stop)) { throw 'Repair finished but verification failed.' }
        'Secure channel repaired and verified.'
        """;

    internal const string DomainController = """
        $pc = Get-CimInstance -ClassName Win32_ComputerSystem
        if (-not $pc.PartOfDomain) { throw 'This PC is not joined to a Windows Active Directory domain.' }
        "Joined domain: $($pc.Domain)"
        if ($env:LOGONSERVER) { "Session logon server: $env:LOGONSERVER" }
        $domain = [System.DirectoryServices.ActiveDirectory.Domain]::GetComputerDomain()
        try {
            $dc = $domain.FindDomainController()
            try { "Located domain controller: $($dc.Name)" } finally { $dc.Dispose() }
        } finally { $domain.Dispose() }
        """;

    internal const string RemoteUptime = """
        $os = Get-CimInstance -ClassName Win32_OperatingSystem -ComputerName $env:WTK_target -Property LastBootUpTime,LocalDateTime -OperationTimeoutSec 15
        $span = $os.LocalDateTime - $os.LastBootUpTime
        "Computer: $env:WTK_target"
        "Last boot: $($os.LastBootUpTime)"
        "Uptime: $($span.Days) days, $($span.Hours) hours, $($span.Minutes) minutes"
        """;

    internal const string Wake = """
        [byte[]]$mac = $env:WTK_mac.Split('-') | ForEach-Object { [Convert]::ToByte($_,16) }
        if ($mac.Length -ne 6) { throw 'Invalid MAC address.' }
        [byte[]]$packet = @(255) * 6 + $mac * 16
        $udp = [Net.Sockets.UdpClient]::new()
        try {
            $udp.EnableBroadcast = $true
            $dest = [Net.IPEndPoint]::new([Net.IPAddress]::Broadcast,9)
            $sent = $udp.Send($packet,$packet.Length,$dest)
            if ($sent -ne 102) { throw 'Incomplete wake request.' }
            "Wake request sent for $env:WTK_mac. Power state has not been verified."
        } finally { $udp.Dispose() }
        """;
}
