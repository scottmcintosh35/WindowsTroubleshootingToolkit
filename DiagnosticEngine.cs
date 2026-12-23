using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WindowsTroubleshootingToolkit;

internal record Observation(string Id,string Name,string Status,string Evidence,string Next,string Tool="")
{
    public int Priority=>Status switch {"Critical"=>0,"Review"=>1,"Unknown"=>2,"Info"=>3,_=>4};
    public bool Actionable=>Priority<2;
    public string Color=>Status switch {"Critical"=>"#FF9698","Review"=>"#FFD087","OK"=>"#79E4B8","Unknown"=>"#CDD1E0",_=>"#8ED9FF"};
    public string Link=>Tool.Length==0?"":"Find  "+Tool;
    internal static Observation Missing(string id,string name,string why)=>new(id,name,"Unknown",why,
        "Check permissions, installed features and policy. This check is inconclusive.");
}
internal record RoutePlan(string Label,string Groups,string Keys,string FollowUp,string Tool="",bool Network=false,bool Domain=false)
{
    public static readonly RoutePlan[] All=[
        new("Diagnose this PC","Pc Lan Domain Hardware Apps","*","Use the symptoms list to narrow the investigation."),
        new("Diagnose network","Lan","*","Compare local addressing, gateway, DNS and external access. Use the optional path test if failures persist.","Network details",true),
        new("Domain & policy","Domain Joined Apps","identity maps policy gplast offline kerberos certs office join dc srv trust sysvol clock ou account shares","Check the VPN and internal DNS before considering a trust repair.","Group Policy results",false,true),
        new("Hardware","Hardware Pc","ram storage bios tpm secure throttle gpu usb monitor battery drivers whea disklog memorylog","Compare reported hardware with your inventory and manufacturer specifications.","Device Manager"),
        new("Apps & peripherals","Apps Pc Lan","*","Match the failing application with its crash time and associated service.","Event Viewer"),
        new("No internet","Lan Apps","conflict lease proxy firewall wireless browser compare","Check whether the problem affects every website or only one application.","Internet Options",true),
        new("Slow computer","Pc Hardware","boot drivers appcrash disklog memorylog pending throttle ram storage reliability","Watch CPU and memory over time before closing programs.","Top CPU processes"),
        new("Cannot print","Apps Pc","spool queues port drivers","Verify the queue, address and paper state. Choose a known printer endpoint for a live port test.","Printer connectivity test"),
        new("Network drive missing","Domain Joined Lan","maps shares identity offline policy srv sysvol lease conflict","Run under the same Windows account as the affected user. Confirm the mapping and VPN.","Mapped network drives",false,true),
        new("Domain sign-in fails","Domain Joined Lan","identity kerberos policy gplast dc srv trust sysvol clock ou account join lease conflict","Verify controller access and time before considering account changes.","Check domain trust",false,true),
        new("Email unavailable","Apps Lan Domain","mail defaults office proxy firewall certs lease compare","Compare webmail with the desktop client. Confirm the mail endpoint with your administrator.","Internet Options",true),
        new("No sound","Apps Pc","audio drivers","Review the active playback device, mute button and app-specific output.","Sound Devices"),
        new("Disk nearly full","Hardware Pc","storage disklog dump pending","Open Cleanup to scan, then review each file before removing anything.","Cleanup"),
        new("Windows Update fails","Pc Lan Domain","updates pending proxy certs policy","Compare the failed update ID against later successes. Check disk space and restart indicators.","Check pending updates"),
        new("Crashes or blue screens","Pc Hardware","bsod dump power appcrash reliability memorylog disklog whea throttle gpu drivers storage","Match the stop code to the timestamp and preserve recent dumps before cleaning.","Reliability Monitor"),
        new("Slow startup","Pc Hardware","boot reliability drivers disklog storage pending","Review boot times and recurring startup delays before disabling startup items.","Startup performance impact"),
        new("Connection drops","Lan","*","Compare packet loss with the gateway, interface errors and disconnect timestamps.","Continuous connection monitor",true),
        new("USB device missing","Pc Hardware","drivers usb power","Try another known-good port. Check device status before reinstalling drivers.","Device Manager"),
        new("App will not open","Apps Pc","appcrash reliability office pending defaults search drivers","Look for a recurring faulting module. Verify the app installation before repairing.","Search installed software")
    ];
    public bool Wants(string key)=>Keys=="*" || Keys.Split(' ').Contains(key);
    public string[] Modules=>Groups.Split(' ');
}
internal record Request(RoutePlan Plan,Department Profile,bool Online,bool Directory,bool Deep,bool Endpoints);
internal record Pulse(string Label,int? Milliseconds);
internal record DiagnosticReport(DateTimeOffset Time,string Plan,string Department,string Build,List<Observation> Checks,List<int?> Latency)
{
    public string Summary=>$"{Checks.Count(x=>x.Status=="Critical")} critical   /   {Checks.Count(x=>x.Status=="Review")} to review   /   {Checks.Count(x=>x.Status=="Unknown")} unavailable   /   {Checks.Count} findings";
    public string Conclusion
    {
        get
        {
            bool Has(string id,string status)=>Checks.Any(x=>x.Id==id && x.Status==status);
            if(Has("disklog","Critical"))return "Storage errors were recorded. Protect important data before troubleshooting the drive.";
            if(Has("conflict","Critical"))return "A duplicate IPv4 address is reported. Check address assignments before changing a lease.";
            if(Has("apipa","Review")&&!Has("ipv4","OK"))return "No usable IPv4 lease detected. Check the cable or Wi-Fi association and DHCP before changing DNS.";
            if(Has("spool","Review") && Plan=="Cannot print")return "The Print Spooler is stopped. Check the service and queued jobs first.";
            if(Has("external","OK") && Has("dns","Review"))return "A direct IP connection worked but name resolution failed. Check DNS and VPN settings.";
            if(Has("dns","OK") && Has("external","Review"))return "DNS answered. The direct IP test failed. Check routing, filtering and proxy requirements.";
            if(Has("spool","Review") && !Checks.Any(x=>x.Status=="Critical"))return "The print spooler is stopped. Confirm printing is expected before restarting the service.";
            if(Has("srv","Review"))return "Domain service records were unavailable. Check the VPN and internal DNS first.";
            var first=Checks.OrderBy(x=>x.Priority).FirstOrDefault(x=>x.Actionable);
            if(first!=null)return first.Name+" • "+first.Next;
            return Checks.Any(x=>x.Status=="Unknown")?"No alerts from completed checks. Review unavailable readings before ruling out a problem.":"No alerts in this sample. Intermittent problems may require another observation.";
        }
    }
}

internal static class DiagnosticEngine
{
    internal static string Script(string part)
    {
        using var stream=typeof(DiagnosticEngine).Assembly.GetManifestResourceStream("Toolkit.Dx"+part+".ps1")
            ?? throw new InvalidDataException("Missing diagnostic resource: "+part);
        using var reader=new StreamReader(stream);
        return reader.ReadToEnd();
    }

    internal static bool InPartition(string key,string? isolated)=>
        isolated==null ? key is not ("usb" or "office") : key==isolated;

    internal static async Task<List<Observation>> RunGroup(string group,Request request,CancellationToken token,string? isolated=null)
    {
        if((group=="Joined" && !request.Directory) || (group=="Active"&&!request.Online))
            throw new InvalidOperationException("Active checks were not selected.");
        var script=Script(group);
        var keys=Regex.Matches(script,@"(?m)^Probe '([^']+)' '([^']+)'").Cast<Match>()
            .Where(m=>InPartition(m.Groups[1].Value,isolated))
            .Where(m=>request.Plan.Wants(m.Groups[1].Value)||group=="Active")
            .Where(m=>m.Groups[1].Value!="route" || request.Deep)
            .ToDictionary(m=>m.Groups[1].Value,m=>m.Groups[2].Value);
        if(group=="Joined")keys.TryAdd("join","Domain membership");
        if(keys.Count==0)return [];
        var start=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe")){
            WorkingDirectory=Environment.SystemDirectory,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,
            ArgumentList={"-NoLogo","-NonInteractive","-NoProfile","-Command",Script("Common")+"\n"+script}};
        ToolkitActions.PrepareChild(start);
        start.Environment["WTT_TESTS"]=string.Join(",",keys.Keys);
        start.Environment["WTT_DOMAIN"]=request.Profile.DnsName;
        start.Environment["WTT_IP"]=request.Profile.TestIP;
        return await ReadChild(start,group,keys,TimeSpan.FromSeconds(group=="Active" || group=="Joined"?65:38),token);
    }

    internal static async Task<List<Observation>> ReadChild(ProcessStartInfo start,string group,
        Dictionary<string,string> keys,TimeSpan limit,CancellationToken token)
    {
        List<Observation> results=[];
        string missing="No result. The provider may be blocked or missing.";
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(limit);
        token.ThrowIfCancellationRequested();
        using var child=new Process{StartInfo=start};
        try
        {
            if(!child.Start())throw new InvalidOperationException();
            var error=child.StandardError.ReadToEndAsync(timeout.Token);
            while(await child.StandardOutput.ReadLineAsync(timeout.Token) is string line)
            {
                if(!line.StartsWith('{'))continue;
                var f=JsonSerializer.Deserialize<Observation>(line);
                if(f!=null && keys.ContainsKey(f.Id) && f.Status!=null && f.Name!=null && f.Evidence!=null && f.Next!=null && f.Tool!=null)results.Add(f);
            }
            await child.WaitForExitAsync(timeout.Token);
            if((await error).Length>0 || child.ExitCode!=0)missing="PowerShell or the Windows provider reported an error.";
        }
        catch(OperationCanceledException) when(!token.IsCancellationRequested){missing="Timed out. Other checks are retained.";}
        catch(Exception e) when(e is not OperationCanceledException){missing="Provider unavailable ("+e.GetType().Name+").";}
        finally{try{if(!child.HasExited)child.Kill(true);}catch(Exception){}}
        token.ThrowIfCancellationRequested();
        foreach(var (id,label) in keys)
        {
            if(group=="Joined" && (id=="join" || (id!="shares" && results.Any(x=>x.Id=="join"))))continue;
            if(!results.Any(x=>x.Id==id))results.Add(Observation.Missing(id,label,missing));
        }
        return results;
    }

    internal static async Task<List<Observation>> RunLocalGroups(RoutePlan plan,CancellationToken token,
        Func<string,string?,CancellationToken,Task<List<Observation>>> run)
    {
        var jobs=new List<(string Group,string? Key)>();
        foreach(var group in plan.Modules)
            if(group!="Joined")jobs.Add((group,null));
        foreach(var (group,key) in new[]{("Hardware","usb"),("Apps","office")})
            if(plan.Modules.Contains(group) && plan.Wants(key))jobs.Add((group,key));

        // Preserve display order regardless of which PowerShell child finishes first.
        var results=new List<Observation>[jobs.Count];
        var options=new ParallelOptions{MaxDegreeOfParallelism=3,CancellationToken=token};
        await Parallel.ForEachAsync(Enumerable.Range(0,jobs.Count),options,async (index,ct)=>{
            var job=jobs[index];
            results[index]=await run(job.Group,job.Key,ct);
        }).ConfigureAwait(false);
        return results.SelectMany(group=>group).ToList();
    }

    internal static async Task<DiagnosticReport> Run(Request req,IProgress<string> progress,IProgress<Pulse> graph,CancellationToken token)
    {
        var p=req.Plan;
        req.Profile.Validate();
        List<Observation> rows=[];
        List<int?> points=[];
        progress.Report("Reading local counters…");
        var sample=await Health.CaptureAsync(token);
        foreach(var m in sample.Checks)
            rows.Add(new("health."+m.Name,m.Name,m.Status,m.Value,m.Guidance,m.Name switch{
                "Windows drive"=>"Cleanup","Processor"=>"Top CPU processes","Memory"=>"Top memory processes","Disk activity"=>"Resource Monitor",_=>""}));
        if(p.Modules.Contains("Lan")||req.Online)rows.AddRange(await NetworkProbe.Local(req.Profile,token));
        rows.AddRange(await RunLocalGroups(p,token,(group,key,ct)=>{
            string label=key?.ToUpperInvariant() ?? group switch{
                "Pc"=>"Windows events","Lan"=>"network settings",_=>group.ToLowerInvariant()};
            progress.Report("Checking "+label+".");
            return RunGroup(group,req,ct,key);
        }));
        if(req.Directory)
        {
            progress.Report("Checking directory connectivity.");
            rows.AddRange(await RunGroup("Joined",req,token));
        }
        else if(p.Modules.Contains("Joined"))
            rows.Add(new("passive","Directory tests","Info","Online domain and mapped drive tests skipped.","Enable domain checks to contact your directory and mapped drives."));
        if(req.Online)
        {
            progress.Report("Measuring reachability and latency…");
            await NetworkProbe.Active(req.Profile,rows,points,graph,req.Deep,token);
            progress.Report(req.Deep?"Comparing resolvers and collecting PathPing…":"Comparing configured resolvers…");
            rows.AddRange(await RunGroup("Active",req,token));
        }
        else if(p.Network)rows.Add(new("offline","Live connectivity","Info","Only local settings were examined.","Enable live tests to check reachability and DNS."));
        progress.Report("Checking department settings…");
        rows.AddRange(await req.Profile.Check(req.Endpoints,token));
        req.Profile.Compare(rows);
        rows.Add(new("guide","Next step","Info",p.FollowUp,"Review evidence before running any tool.",p.Tool));
        return new(DateTimeOffset.UtcNow,p.Label,req.Profile.Name,Environment.OSVersion.Version.ToString(),rows.OrderBy(x=>x.Priority).ToList(),points);
    }

    internal static string Explain(string text)
    {
        text=text.Trim();
        bool hex=text.StartsWith("0x",StringComparison.OrdinalIgnoreCase);
        if(!uint.TryParse(hex?text[2..]:text,hex?System.Globalization.NumberStyles.HexNumber:System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture,out uint code))return "Enter a decimal Windows error or a hexadecimal value such as 0x80070005.";
        int native=(int)((code>>16)==0x8007?code&65535:code);
        string message=code switch{
            0x800f081f=>"Windows could not locate the required component source files.",
            0x800f0922=>"A servicing installer failed. Check CBS.log for the failing operation.",
            0x8024402c=>"The update client could not resolve a server or proxy name.",
            0x80072ee2=>"The connection timed out. Check network and proxy settings.",
            0x80004005=>"Unspecified failure. Capture the application and event details.",
            _=>new Win32Exception(native).Message
        };
        return $"0x{code:X8}  •  {code}  •  {message}";
    }
}
