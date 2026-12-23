using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace WindowsTroubleshootingToolkit;

internal record Endpoint(string Host,int Port);
internal record Department
{
    public string Name {get;init;}="Local PC";
    public string TestIP {get;init;}="1.1.1.1";
    public string DnsName {get;init;}="www.microsoft.com";
    public int MinimumMbps {get;init;}=1000;
    public string Asset {get;init;}="";
    public string[] Services {get;init;}=[];
    public Endpoint[] Endpoints {get;init;}=[];
    public Dictionary<string,string> Expected {get;init;}=[];
    internal static readonly JsonSerializerOptions Json=new(){WriteIndented=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow};
    internal static Department Parse(string text)
    {
        if(text.Length>32768)throw new InvalidDataException("Profile is too large.");
        var p=JsonSerializer.Deserialize<Department>(text,Json)??throw new InvalidDataException("Empty profile.");
        p.Validate();return p;
    }
    internal void Validate()
    {
        bool ValidHost(string h)=>!string.IsNullOrWhiteSpace(h)&&h.Length<=253 &&
            Uri.CheckHostName(h) is UriHostNameType.Dns or UriHostNameType.IPv4 &&
            h.Split('.').All(s=>Regex.IsMatch(s,@"\A[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?\z"));
        if(string.IsNullOrWhiteSpace(Name)||Name.Length>64||Name.Any(char.IsControl)||Asset==null||!Regex.IsMatch(Asset,@"\A[ -~]{0,78}\z"))
            throw new InvalidDataException("Provide a department name and an optional asset ID or link of up to 78 printable ASCII characters.");
        if(MinimumMbps is <1 or >1000000 || !ValidHost(DnsName)||!IPAddress.TryParse(TestIP,out var addr)||
            addr.AddressFamily!=AddressFamily.InterNetwork||addr.ToString()!=TestIP||addr.GetAddressBytes()[0] is 0 or >=224 ||
            IPAddress.IsLoopback(addr)||addr.GetAddressBytes()[3]==255)
            throw new InvalidDataException("Enter a single IPv4 test address, valid DNS name and positive link threshold.");
        if(Services==null || Services.Length>20 || Services.Any(s=>s==null||!Regex.IsMatch(s,@"\A[a-zA-Z0-9_. -]{1,90}\z")))
            throw new InvalidDataException("Use at most 20 exact local service names.");
        if(Endpoints==null || Endpoints.Length>10 || Endpoints.Any(e=>e==null||!ValidHost(e.Host)||e.Port is <1 or >65535))
            throw new InvalidDataException("Use up to 10 individual hosts and ports. Ranges and commands are invalid.");
        if(Expected==null||Expected.Count>60||Expected.Any(k=>string.IsNullOrWhiteSpace(k.Key)||k.Key.Length>100||string.IsNullOrWhiteSpace(k.Value)||k.Value.Length>256))
            throw new InvalidDataException("Expected maps a check ID to a required text fragment.");
    }
    internal string Consent(Request r)
    {
        List<string> lines=[];
        if(r.Online)lines.Add($"Gateway echo, TCP 443 and 12 latency samples to {TestIP}, reverse DNS and lookup of {DnsName} using system and configured resolvers."+
            (r.Deep?" Also run IPv4 MTU probes and PathPing to the test IP.":""));
        if(r.Directory)lines.Add("Query the joined directory, domain DNS, controller, time and trust. Test read access to applicable mapped drives and SYSVOL/NETLOGON as this user. This can authenticate to existing shares.");
        if(r.Endpoints)lines.Add("Test one TCP connection per configured service:\n"+string.Join("\n",Endpoints.Select(x=>$"{x.Host}:{x.Port}")));
        return string.Join("\n\n",lines);
    }
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode)]
    private static extern IntPtr OpenSCManager(string? host,string? db,uint access);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode)]
    private static extern IntPtr OpenService(IntPtr manager,string name,uint access);
    [DllImport("advapi32.dll")]
    private static extern bool QueryServiceStatus(IntPtr service,[Out] uint[] status);
    [DllImport("advapi32.dll")]
    private static extern bool CloseServiceHandle(IntPtr handle);
    internal static string ServiceState(string name)
    {
        var manager=OpenSCManager(null,null,1);
        if(manager==IntPtr.Zero)throw new IOException();
        try
        {
            var handle=OpenService(manager,name,4);
            if(handle==IntPtr.Zero)throw new IOException();
            try
            {
                uint[] parts=new uint[7];
                if(!QueryServiceStatus(handle,parts))throw new IOException();
                return parts[1] switch{1=>"Stopped",2=>"Starting",3=>"Stopping",4=>"Running",7=>"Paused",_=>"Transitioning"};
            }
            finally{CloseServiceHandle(handle);}
        }
        finally{CloseServiceHandle(manager);}
    }
    internal async Task<List<Observation>> Check(bool endpoints,CancellationToken token)
    {
        List<Observation> result=[];
        foreach(var service in Services.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                using var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\"+service);
                if(key==null){result.Add(new("svc."+service,service,"Review","Service registration not found.","Check the exact service name and application installation.","Services"));continue;}
                string state=ServiceState(service);
                result.Add(new("svc."+service,service,state=="Running"?"OK":"Review",state,"Verify whether this service should run continuously.","Services"));
            }
            catch(Exception){result.Add(Observation.Missing("svc."+service,service,"Cannot read service status."));}
        }
        if(endpoints)foreach(var e in Endpoints.Distinct())
        {
            token.ThrowIfCancellationRequested();
            bool ok=await NetworkProbe.Tcp(e.Host,e.Port,token);
            result.Add(new($"tcp.{e.Host}.{e.Port}",$"{e.Host}:{e.Port}",ok?"OK":"Review",ok?"TCP connection accepted.":"No TCP connection.",
                "This tests reachability only. Check the application or firewall with its owner.","TCP port connectivity"));
        }
        return result;
    }
    internal void Compare(List<Observation> rows)
    {
        foreach(var pair in Expected)
        {
            var item=rows.Find(x=>x.Id==pair.Key);
            if(item==null || item.Status=="Unknown"){rows.Add(Observation.Missing("expected."+pair.Key,pair.Key,"Baseline check not available in this run."));continue;}
            bool equal=item.Evidence.Contains(pair.Value,StringComparison.OrdinalIgnoreCase);
            rows.Add(new("expected."+pair.Key,"Baseline • "+item.Name,equal?"OK":"Review",
                "Expected text: "+pair.Value+" / "+(equal?"found":"missing"),"Compare against the approved department configuration.",item.Tool));
        }
    }
}

internal static class SupportBundle
{
    internal static string Export(DiagnosticReport r)=>JsonSerializer.Serialize(r,Department.Json);
    internal static string Ticket(DiagnosticReport r,string issue)
    {
        var b=new StringBuilder($"Subject: {r.Plan} | {r.Department}\r\nReported problem: {issue}\r\nWindows {r.Build} | {r.Time:u}\r\n{r.Summary}\r\nAssessment: {r.Conclusion}\r\n");
        foreach(var item in r.Checks.Where(x=>x.Actionable||x.Status=="Unknown").Take(15))
            b.AppendLine($"[{item.Status}] {item.Name} • {item.Next}");
        return b.AppendLine("Actions taken: Diagnosis only. Confirm remediation separately.").ToString();
    }
    internal static string Html(DiagnosticReport r)
    {
        static string H(string value)=>WebUtility.HtmlEncode(value);
        var text=new StringBuilder("""
            <!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>Windows diagnostic report</title><style>
            body{margin:38px auto;max-width:960px;padding:0 4%;color:#18324b;font:16px/1.52 'Segoe UI',sans-serif}
            header{color:#006584;font-weight:bold;letter-spacing:.08em}h1,h2{margin:.5em 0}h2{font-size:18px}
            article{border-top:1px solid #cdd8e1;padding:10px 0;break-inside:avoid}p{white-space:pre-wrap;overflow-wrap:anywhere}
            strong{color:#066044}small{color:#536779}.Review{color:#944500}.Critical{color:#ad1a29}.Unknown,.Info{color:#405777}
            aside{padding:15px;background:#ecf5fa;border-left:5px solid #277d9f;margin-bottom:24px}
            </style><body><header>WINDOWS TROUBLESHOOTING TOOLKIT @VERSION@</header>
            """.Replace("@VERSION@",BuildInfo.Version));
        text.Append($"<h1>{H(r.Plan)}</h1><p>{H(r.Department)} · {r.Time:u} · Windows {H(r.Build)}</p><aside><b>{H(r.Summary)}</b><p>{H(r.Conclusion)}</p></aside>");
        if(r.Latency.Count>0)text.Append("<p>Latency samples in ms: "+string.Join(", ",r.Latency.Select(v=>v?.ToString()??"no reply"))+"</p>");
        foreach(var f in r.Checks)
            text.Append($"<article><h2><strong class=\"{H(f.Status)}\">{H(f.Status)}</strong> · {H(f.Name)}</h2><p>{H(f.Evidence)}</p><p>{H(f.Next)}</p><small>{H(f.Id)} · {H(f.Tool)}</small></article>");
        return text.Append("<footer>Point-in-time readings only. Review identifying information before sharing.</footer></body></html>").ToString();
    }

    internal static string Compare(DiagnosticReport before,DiagnosticReport now)
    {
        if(before.Plan!=now.Plan || before.Department!=now.Department)
            throw new InvalidDataException("Compare the same diagnostic plan and department.");
        var b=new StringBuilder($"Earlier: {before.Time:u} • Current: {now.Time:u}\r\n");
        var old=before.Checks.ToDictionary(x=>x.Id);
        foreach(var item in now.Checks)
        {
            if(!old.Remove(item.Id,out var previous))b.AppendLine($"Added • {item.Name} ({item.Status})");
            else if(previous.Status!=item.Status || previous.Evidence!=item.Evidence)
                b.AppendLine($"{item.Name} • {previous.Status} → {item.Status}\r\nEarlier: {previous.Evidence}\r\nCurrent: {item.Evidence}\r\n");
        }
        foreach(var missing in old.Values)b.AppendLine($"Not sampled • {missing.Name}");
        return b.AppendLine("End of differences. Verify both reports came from the intended device.").ToString();
    }

    internal static DiagnosticReport Load(string path)
    {
        if(new FileInfo(path).Length>4_000_000)throw new InvalidDataException("Snapshot exceeds 4 MB.");
        var r=JsonSerializer.Deserialize<DiagnosticReport>(File.ReadAllText(path))??throw new InvalidDataException("Empty snapshot.");
        if(r.Checks==null||r.Checks.Count>500||r.Checks.Any(x=>x==null||string.IsNullOrEmpty(x.Id)||x.Status==null||x.Evidence==null))
            throw new InvalidDataException("Not a toolkit snapshot.");
        return r;
    }
    internal static void Package(Stream output,DiagnosticReport r)
    {
        using var zip=new ZipArchive(output,ZipArchiveMode.Create,true);
        void Add(string file,string contents){using var w=new StreamWriter(zip.CreateEntry(file).Open(),new UTF8Encoding(false));w.Write(contents);}
        Add("Report.html",Html(r));Add("Snapshot.json",Export(r));Add("Support-ticket.txt",Ticket(r,r.Plan));
    }
}
