using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace WindowsTroubleshootingToolkit;

internal record Finding(string Name,string Status,string Value,string Guidance);
internal record HealthReport(DateTimeOffset Captured,string WindowsBuild,List<Finding> Checks)
{
    // Set only for another PC, so local reports stay free of computer names.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string? Target { get; init; }
    private string Heading => Target==null?"Local health check":"Remote health check of "+Target;
    public string Summary => $"{Checks.Count(x=>x.Status=="Review")} to review    /    " +
        $"{Checks.Count(x=>x.Status=="Unknown")} unavailable    /    {Checks.Count} checks";

    public string Export(bool html)
    {
        if (!html) return JsonSerializer.Serialize(this,new JsonSerializerOptions { WriteIndented=true });
        static string E(string s)=>WebUtility.HtmlEncode(s);
        var doc=new StringBuilder("""
            <!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <title>@HEADING@</title>
            <style>
            body{max-width:960px;margin:4% auto;padding:0 4%;font:16px/1.5 'Segoe UI',sans-serif;color:#142438}
            header{color:#15608b;font-weight:600;letter-spacing:.08em}h1{margin:.4em 0}
            table{border-collapse:collapse;width:100%}th,td{text-align:left;vertical-align:top;padding:.7em;border-bottom:1px solid #ccd8e2}
            thead{background:#edf5fb}tr{break-inside:avoid}strong{color:#914807}small{display:block;color:#465870;font-size:.93em}
            @media(max-width:620px){th,td{display:block;padding:.3em}thead{display:none}tr{display:block;margin-bottom:1em}}
            </style><body><header>WINDOWS TROUBLESHOOTING TOOLKIT @VERSION@</header>
            <h1>@HEADING@</h1>
            """.Replace("@VERSION@",BuildInfo.Version).Replace("@HEADING@",E(Heading)));
        doc.Append($"<p>{Captured:u} · Windows {E(WindowsBuild)}</p><h2>{E(Summary)}</h2>")
            .Append("<table><thead><tr><th>Check</th><th>Status</th><th>Reading and next step</th></tr></thead><tbody>");
        foreach(var f in Checks)
        {
            var status=f.Status=="Review" ? $"<strong>{E(f.Status)}</strong>" : E(f.Status);
            doc.Append($"<tr><th scope=\"row\">{E(f.Name)}</th><td>{status}</td><td>{E(f.Value)}<small>{E(f.Guidance)}</small></td></tr>");
        }
        return doc.Append("</tbody></table><p>Read-only snapshot. A brief spike can be normal. No repairs were run.</p></body></html>").ToString();
    }
}

// Deliberately independent of the tool catalog and shell. Only local counters,
// Windows volume capacity, uptime, OS version and restart flags are read.
internal static class Health
{
    public static async Task<HealthReport> CaptureAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var metrics=new LiveMetrics();
        metrics.Sample();
        await Task.Delay(1250,token).ConfigureAwait(false);
        var sample=metrics.Sample();
        double? free=null;
        long? bytes=null;
        try
        {
            var drive=new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
            if (drive.DriveType==DriveType.Fixed && drive.IsReady && drive.TotalSize>0)
            {
                bytes=drive.AvailableFreeSpace;
                free=100d*bytes/drive.TotalSize;
            }
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        token.ThrowIfCancellationRequested();
        return Evaluate(sample,free,bytes,Inventory.RebootStatus(),DateTimeOffset.UtcNow);
    }

    internal static HealthReport Evaluate(Reading sample,double? free,long? bytes,string reboot,DateTimeOffset time)
    {
        Finding Unknown(string name)=>new(name,"Unknown","Unavailable","Check permissions or try again later.");
        Finding Load(string name,double? pct,string advice)
        {
            if (!pct.HasValue || !double.IsFinite(pct.Value)) return Unknown(name);
            bool high=pct>=90;
            return new(name,high?"Review":"OK",$"{pct:0.#}%"+(name=="Memory"?" used · "+sample.Capacity:""),
                high?advice:"Below 90% during this sample.");
        }
        bool low=free<10 || bytes<5L*1073741824;
        bool pending=reboot.StartsWith("Pending",StringComparison.Ordinal);
        return new(time,Environment.OSVersion.Version.ToString(),[
            free==null || bytes==null ? Unknown("Windows drive") :
                new("Windows drive",low?"Review":"OK",$"{bytes/1073741824d:0.#} GiB free ({free:0.#}%)",
                low?"Under 10% or 5 GiB free. Review Storage settings before removing files.":"At least 10% and 5 GiB available."),
            reboot.StartsWith("Info",StringComparison.Ordinal) ? new("Restart flags","Info",reboot,"File changes alone do not establish a required restart.") :
            reboot.StartsWith("Unknown",StringComparison.Ordinal) ? Unknown("Restart flags") :
                new("Restart flags",pending?"Review":"OK",reboot,
                    pending?"Check Windows Update and plan a restart if required.":"Some installers use other indicators."),
            Load("Processor",sample.Cpu,"If usage stays high, sort Task Manager by CPU."),
            Load("Memory",sample.Memory,"Check the Memory column in Task Manager for large apps."),
            Load("Disk activity",sample.Disk,"Check Resource Monitor if disk activity stays high."),
            new("Uptime","Info",sample.Elapsed,"Time since Windows started. Fast Startup can extend this period.")
        ]);
    }
}
