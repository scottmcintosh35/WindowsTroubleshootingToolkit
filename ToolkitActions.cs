using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace WindowsTroubleshootingToolkit;

// These fixed templates accept data through the child environment, never by splicing
// field text into PowerShell source. There is no general-purpose shell action.
internal static class ToolkitActions
{
    internal static void PrepareChild(ProcessStartInfo info)
    {
        if(Path.GetFileNameWithoutExtension(info.FileName).Equals("powershell",StringComparison.OrdinalIgnoreCase))
            info.Environment.Remove("PSModulePath");
    }

    private static string PowerShell => Path.Combine(Environment.SystemDirectory,
        @"WindowsPowerShell\v1.0\powershell.exe");

    private const string Prelude = """
        $ErrorActionPreference = 'Stop'
        $ProgressPreference = 'SilentlyContinue'
        [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
        """;

    private const string Tcp = """
        $client = [Net.Sockets.TcpClient]::new()
        try {
            $task = $client.ConnectAsync($env:WTK_host,[int]$env:WTK_port)
            if (-not $task.Wait(5000)) { throw 'No connection within five seconds.' }
            "Connected to $($client.Client.RemoteEndPoint) from $($client.Client.LocalEndPoint)"
        } finally { $client.Dispose() }
        """;

    private const string Monitor = """
        $ping = [Net.NetworkInformation.Ping]::new()
        $sent = 0
        $received = 0
        $total = 0.0
        try {
            while ($true) {
                $sent++
                try {
                    $reply = $ping.Send($env:WTK_host,2000)
                    $state = [string]$reply.Status
                    if ($reply.Status -eq 'Success') {
                        $received++
                        $total += $reply.RoundtripTime
                        $state = "$($reply.Address)  $($reply.RoundtripTime) ms"
                    }
                } catch { $state = $_.Exception.GetBaseException().Message }
                $loss = [math]::Round(100.0 * ($sent - $received) / $sent,1)
                $avg = if ($received) { "$([math]::Round($total/$received,1)) ms" } else { 'n/a' }
                "$(Get-Date -Format HH:mm:ss)  $state  |  $received/$sent replies  |  loss $loss%  |  avg $avg"
                Start-Sleep -Seconds ([int]$env:WTK_interval)
            }
        } finally { $ping.Dispose() }
        """;

    private const string Adapter = """
        $nic = @(Get-NetAdapter | Where-Object { $_.Name -eq $env:WTK_adapter })
        if ($nic.Count -ne 1) { throw 'Choose one installed adapter by its exact name.' }
        """ + "\n";

    private static readonly Dictionary<string,string> Scripts = new(StringComparer.Ordinal)
    {
        ["toolkit:trust-check"] = SupportTools.TrustCheck,
        ["toolkit:trust-repair"] = SupportTools.TrustRepair,
        ["toolkit:domain-controller"] = SupportTools.DomainController,
        ["toolkit:uptime {target}"] = SupportTools.RemoteUptime,
        ["toolkit:wake {mac}"] = SupportTools.Wake,
        ["toolkit:restart-spooler"] = "Restart-WithDependents Spooler",
        ["toolkit:clear-queue {printer}"] = "Clear-LocalQueue",
        ["toolkit:printers"] = """
            $list = @(Get-Printer | Sort-Object Name)
            if ($list.Count -eq 0) { 'No printers installed for this account.' }
            $list | Format-Table Name,DriverName,PortName,Shared,PrinterStatus -AutoSize | Out-String -Width 300
            """,
        ["toolkit:test-page {printer}"] = """
            $q = @(Get-CimInstance Win32_Printer | Where-Object { $_.Name -eq $env:WTK_printer })
            if ($q.Count -ne 1) { throw 'Select an installed printer by its exact name.' }
            $result = Invoke-CimMethod -InputObject $q[0] -MethodName PrintTestPage
            if ($result.ReturnValue -ne 0) { throw "Windows returned printer error $($result.ReturnValue)." }
            "Sent a test page to $env:WTK_printer. Check the printer for output."
            """,
        ["toolkit:add-printer {computer} {share}"] = """
            $connection = '\\' + $env:WTK_computer + '\' + $env:WTK_share
            Add-Printer -ConnectionName $connection
            "Connected to $connection."
            """,
        ["toolkit:printer-tcp {host} {port}"] = Tcp,
        ["toolkit:tcp {host} {port}"] = Tcp,
        ["toolkit:monitor {host} {interval}"] = Monitor,
        ["toolkit:restart-adapter {adapter}"] = Adapter + """
            Restart-NetAdapter -InputObject $nic[0] -Confirm:$false
            "Windows restarted $env:WTK_adapter. Allow time for the connection to return."
            """,
        ["toolkit:renew {adapter}"] = Adapter + """
            $cfg = @(Get-CimInstance Win32_NetworkAdapterConfiguration | Where-Object {
                $_.InterfaceIndex -eq $nic[0].ifIndex -and $_.DHCPEnabled -and $_.IPEnabled
            })
            if ($cfg.Count -ne 1) { throw 'Select a connected adapter using DHCP. Static addresses are left alone.' }
            $released = Invoke-CimMethod -InputObject $cfg[0] -MethodName ReleaseDHCPLease
            if ($released.ReturnValue -ne 0) { throw "DHCP release failed with code $($released.ReturnValue)." }
            $renewed = Invoke-CimMethod -InputObject $cfg[0] -MethodName RenewDHCPLease
            if ($renewed.ReturnValue -ne 0) { throw "Renew failed ($($renewed.ReturnValue)). Check the link and run ipconfig /renew locally." }
            Get-NetIPConfiguration -InterfaceIndex $nic[0].ifIndex | Format-List InterfaceAlias,IPv4Address,IPv4DefaultGateway,DNSServer
            """,
        ["toolkit:adapters"] = """
            Get-NetAdapter | Sort-Object Name | Format-Table Name,InterfaceDescription,Status,LinkSpeed,MacAddress,DriverVersion -AutoSize | Out-String -Width 300
            """,
        ["toolkit:public-ip"] = """
            $ip = Invoke-RestMethod -Uri 'https://api.ipify.org?format=json' -TimeoutSec 10 -MaximumRedirection 0
            $address = [Net.IPAddress]::Parse([string]$ip.ip)
            "Public IP address reported by ipify: $address"
            """
    };

    internal static bool IsAction(string command) => command.StartsWith("toolkit:", StringComparison.Ordinal);

    internal static void CheckTemplate(Tool tool)
    {
        if(FieldActions.Validate(tool))return;
        if (tool.OpenWindow || !Scripts.ContainsKey(tool.Command))
            throw new InvalidDataException($"Invalid built-in action for {tool.Label}.");
        bool admin = tool.Command is "toolkit:restart-spooler" or "toolkit:clear-queue {printer}" or "toolkit:trust-repair"
            or "toolkit:renew {adapter}" or "toolkit:restart-adapter {adapter}";
        bool confirm = admin || tool.Command is "toolkit:public-ip" or "toolkit:test-page {printer}" or "toolkit:wake {mac}"
            or "toolkit:add-printer {computer} {share}";
        if (((admin || tool.Command == "toolkit:trust-check") && !tool.NeedsAdmin) || (confirm && !tool.Confirm))
            throw new InvalidDataException($"Restore the administrator and confirmation settings for {tool.Label}.");
    }

    private static string[] Arguments(string body) =>
        ["-NoLogo","-NoProfile","-NonInteractive","-Command",Prelude + "\n" + body];

    private static string Library(string name)
    {
        using var reader=new StreamReader(typeof(ToolkitActions).Assembly.GetManifestResourceStream("Toolkit."+name+".ps1")!);
        return reader.ReadToEnd();
    }

    // The catalog keeps the plain tracert command so favorites and older catalogs still match it.
    internal const string TraceRoute="tracert {host}";
    internal static CommandStep Trace(Tool tool,IReadOnlyDictionary<string,string> values)
    {
        string host=CommandPlan.Validate(tool.Inputs.Single(),values["host"]);
        return new CommandStep(PowerShell,Arguments(Library("NetworkActions")+"\nInvoke-TraceLookup"))
        {
            Fields=new Dictionary<string,string>{["host"]=host},
            Summary=$"tracert -d {host}, then a DNS lookup of each host found"
        };
    }

    internal static CommandStep Create(Tool tool, IReadOnlyDictionary<string,string> values)
    {
        CheckTemplate(tool);
        var fields = tool.Inputs.ToDictionary(i => i.Key, i => CommandPlan.Validate(i, values[i.Key]),
            StringComparer.OrdinalIgnoreCase);
        var details = tool.Inputs.Select(i => $"{i.Label.TrimEnd(':')}: {fields[i.Key]}");
        string script=FieldActions.Items.TryGetValue(tool.Command,out var recipe)?recipe.Script:Scripts[tool.Command];
        if(tool.Command is "toolkit:restart-spooler" or "toolkit:clear-queue {printer}" or "toolkit:service-cycle {service}")
            script=Library("ServiceActions")+"\n"+script;
        if(tool.Command.Split(' ')[0] is "toolkit:dns-query" or "toolkit:dns-trace" or "toolkit:pathping")
            script=Library("NetworkActions")+"\n"+script;
        if(tool.Command.StartsWith("toolkit:remote-health ",StringComparison.Ordinal))
            script=Library("RemoteHealth")+"\n"+script;
        if(tool.Command==Timeline.Command)
            script=Library("Timeline")+"\n"+script;
        return new CommandStep(PowerShell, Arguments(script))
        {
            Fields = fields,
            Summary = string.Join("  |  ", new[] { tool.Command.Split(' ')[0] }.Concat(details))
        };
    }

    // Starts one embedded library on this PC with its input in the environment.
    internal static ProcessStartInfo Child(string library,string call,Dictionary<string,string> fields)
    {
        var info=new ProcessStartInfo(PowerShell)
        {
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Environment.SystemDirectory,
            RedirectStandardOutput=true,RedirectStandardError=true,
            StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
        };
        foreach(string arg in Arguments(Library(library)+"\n"+call))info.ArgumentList.Add(arg);
        foreach(var (key,value) in fields)info.Environment["WTK_"+key]=value;
        PrepareChild(info);
        return info;
    }

    // Passes each JSON line on as it arrives. Finished is false when the time limit ended the read.
    internal static async Task<(bool Finished,string Error)> ReadLinesAsync(ProcessStartInfo start,TimeSpan limit,Action<string> line,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(limit);
        using var child=new Process{StartInfo=start};
        try
        {
            if(!child.Start())throw new IOException("Windows PowerShell did not start.");
            var error=child.StandardError.ReadToEndAsync(timeout.Token);
            while(await child.StandardOutput.ReadLineAsync(timeout.Token) is string text)
                if(text.StartsWith('{'))line(text);
            await child.WaitForExitAsync(timeout.Token);
            string problem=(await error).Trim();
            token.ThrowIfCancellationRequested();
            return (true,problem);
        }
        catch(OperationCanceledException) when(!token.IsCancellationRequested){return (false,"");}
        finally{try{if(!child.HasExited)child.Kill(true);}catch(Exception){}}
    }

    internal static async Task<string[]> DevicesAsync(string key, bool localOnly)
    {
        string command = key switch
        {
            "adapter" => "Get-NetAdapter",
            "printer" when localOnly => "Get-Printer | Where-Object { $_.Type -eq 'Local' }",
            "printer" => "Get-CimInstance Win32_Printer",
            _ => throw new ArgumentException("Unknown device type.")
        };
        var info = new ProcessStartInfo(PowerShell)
        {
            UseShellExecute = false, CreateNoWindow = true,
            WorkingDirectory = Environment.SystemDirectory,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        string body = "ConvertTo-Json -Compress -InputObject @(" + command +
                      " | Select-Object -ExpandProperty Name | Sort-Object -Unique)";
        foreach (string arg in Arguments(body)) info.ArgumentList.Add(arg);
        PrepareChild(info);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Could not start PowerShell.");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync(limit.Token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            throw new TimeoutException("Device discovery timed out.");
        }
        string json = await output.ConfigureAwait(false);
        string reason = await error.ConfigureAwait(false);
        if (process.ExitCode != 0) throw new InvalidOperationException(reason.Trim());
        return JsonSerializer.Deserialize<string[]>(json) ?? [];
    }
}
