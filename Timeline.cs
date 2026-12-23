using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace WindowsTroubleshootingToolkit;

internal record Change(DateTime When,string Kind,string Title,string Detail,bool Routine,bool DayOnly)
{
    // Some installers record only the day.
    public string Time=>DayOnly?"Time unknown":When.ToString("t");
    public string Day=>When.ToString("D");
}

internal record TimelineReport(DateTimeOffset Captured,int Days,List<Change> Changes,List<string> Notes)
{
    public string Export(bool html)
    {
        if(!html)
        {
            var csv=new StringBuilder("Date,Time,Type,Change,Details\r\n");
            foreach(var c in Changes)
                csv.AppendJoin(',',new[]{c.When.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),c.DayOnly?"":c.When.ToString("HH:mm:ss",CultureInfo.InvariantCulture),
                    c.Kind,c.Title,c.Detail}.Select(InventoryReport.Cell)).Append("\r\n");
            return csv.ToString();
        }
        static string E(string s)=>WebUtility.HtmlEncode(s);
        var page=new StringBuilder("""
            <!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>What changed on this PC</title><style>
            body{max-width:960px;margin:32px auto;padding:0 4%;font:15px/1.5 'Segoe UI',sans-serif;color:#142438}
            header{color:#15608b;font-weight:600;letter-spacing:.08em}h1{margin:.3em 0}h2{font-size:18px;margin:26px 0 6px;break-after:avoid}
            table{border-collapse:collapse;width:100%;table-layout:fixed}td{vertical-align:top;padding:.5em;border-bottom:1px solid #ccd8e2;overflow-wrap:anywhere}
            td:nth-child(1){width:7em}td:nth-child(2){width:5em}tr{break-inside:avoid}.Crash{color:#914807;font-weight:600}
            small{display:block;color:#465870}@media print{body{margin:0;padding:0;font-size:10pt}}
            </style></head><body><header>WINDOWS TROUBLESHOOTING TOOLKIT @VERSION@</header><h1>What changed on this PC</h1>
            """.Replace("@VERSION@",BuildInfo.Version));
        page.Append($"<p>{Captured.LocalDateTime:g} · last {Days} days · {Changes.Count} items, newest first</p>");
        foreach(string note in Notes)page.Append($"<p>{E(note)}</p>");
        foreach(var day in Changes.GroupBy(c=>c.When.Date))
        {
            page.Append($"<h2>{E(day.First().Day)}</h2><table>");
            foreach(var c in day)
                page.Append($"<tr><td>{E(c.Time)}</td><td class=\"{E(c.Kind)}\">{E(c.Kind)}</td><td>{E(c.Title)}<small>{E(c.Detail)}</small></td></tr>");
            page.Append("</table>");
        }
        return page.Append("<p>A change just before a problem is a lead, not proof. This list includes program and account names. Review it before sharing.</p></body></html>").ToString();
    }
}

// Runs Timeline.ps1, which only reads Windows logs and the installed apps list.
internal static class Timeline
{
    internal const string Command="toolkit:what-changed {timelinedays}";
    internal static readonly string[] Kinds=["Update","Driver","Program","Service","Restart","Crash"];
    private record Line(DateTime? When,string? Kind,string? Title,string? Detail,bool Routine,bool DayOnly,string? Missing,string? Log,DateTime? Oldest,bool Done);

    public static Task<TimelineReport> CaptureAsync(int days,CancellationToken token)=>
        ReadAsync(ToolkitActions.Child("Timeline","Invoke-Timeline -Json",new(){["timelinedays"]=days.ToString(CultureInfo.InvariantCulture)}),days,TimeSpan.FromSeconds(120),token);

    internal static async Task<TimelineReport> ReadAsync(ProcessStartInfo start,int days,TimeSpan limit,CancellationToken token)
    {
        List<Change> changes=[];
        List<string> notes=[];
        bool done=false;
        var since=DateTime.Now.AddDays(-days);
        var (finished,problem)=await ToolkitActions.ReadLinesAsync(start,limit,text=>
        {
            var line=JsonSerializer.Deserialize<Line>(text)!;
            if(line.Done)done=true;
            else if(line.Missing!=null)notes.Add($"{line.Missing} could not be read.");
            // Allow an hour, because busy logs start a little after the chosen period.
            else if(line is {Log:not null,Oldest:DateTime oldest}){if(oldest>since.AddHours(1))notes.Add($"{Covers(line.Log)} only go back to {oldest:d}.");}
            else if(line is {When:DateTime when,Title:not null} && Kinds.Contains(line.Kind))
                changes.Add(new(when,line.Kind!,line.Title,line.Detail??"",line.Routine,line.DayOnly));
        },token);
        if(!done && changes.Count==0)throw new IOException(!finished?$"Windows did not return its logs within {limit.TotalSeconds:0} seconds.":problem.Length>0?problem:"Windows returned no records.");
        if(!done)notes.Insert(0,"The list is incomplete because reading stopped early.");
        // Items with a day but no time go last in that day.
        return new(DateTimeOffset.Now,days,[..changes.OrderByDescending(c=>c.When.Date).ThenBy(c=>c.DayOnly).ThenByDescending(c=>c.When)],notes);
    }

    private static string Covers(string log)=>log switch
    {
        "System"=>"Update, service and restart records",
        "Application"=>"Program and app crash records",
        _=>"Driver records"
    };
}
