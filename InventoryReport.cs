using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;

namespace WindowsTroubleshootingToolkit;

internal static class InventoryReport
{
    internal static string Cell(string value)
    {
        var clean = value.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();
        if (clean.Length > 0 && "=+-@".Contains(clean[0])) clean = "'" + clean;
        return "\"" + clean.Replace("\"", "\"\"") + "\"";
    }

    internal static string Build(IEnumerable<InventoryRow> source, Reading? reading,
        DateTimeOffset captured, DateTimeOffset? sampled, bool html)
    {
        var rows = new List<InventoryRow> { new("Report", "Inventory collected", captured.ToString("u")) };
        if (reading != null)
        {
            rows.Add(new("Report", "Live sample", sampled?.ToString("u") ?? "Unavailable"));
            rows.Add(new("Report", "CPU", Reading.Percent(reading.Cpu)));
            rows.Add(new("Report", "Memory", Reading.Percent(reading.Memory) + " · " + reading.Capacity));
            rows.Add(new("Report", "Disk active time", Reading.Percent(reading.Disk)));
            rows.Add(new("Report", "Uptime", reading.Elapsed));
        }
        rows.AddRange(source);
        if (!html)
        {
            var csv = new StringBuilder("Section,Item,Value\r\n");
            foreach (var r in rows)
                csv.Append(Cell(r.Section)).Append(',').Append(Cell(r.Name)).Append(',').Append(Cell(r.Value)).Append("\r\n");
            return csv.ToString();
        }

        static string E(string value) => WebUtility.HtmlEncode(value);
        var page = new StringBuilder("""
            <!doctype html><html lang="en"><head><meta charset="utf-8">
            <meta name="viewport" content="width=device-width,initial-scale=1">
            <title>System inventory</title><style>
            body{max-width:980px;margin:32px auto;padding:0 5%;font:15px/1.5 'Segoe UI',sans-serif;color:#18304b}
            header{border-top:5px solid #087cb0;padding-top:14px;color:#116992;font-size:13px;font-weight:bold}
            h1{margin:5px 0}h2{font-size:19px;margin:24px 0 6px;break-after:avoid}
            table{width:100%;table-layout:fixed;border-collapse:collapse}
            tr{break-inside:avoid}tr:nth-child(odd){background:#eff5f9}
            td,th{vertical-align:top;text-align:left;overflow-wrap:anywhere;padding:8px 12px;border-bottom:1px solid #d8e1eb}
            th{width:32%}footer{margin-top:24px;font-size:13px;color:#476180}
            @media print{body{margin:0;padding:0;font-size:10pt}}
            </style></head><body><header>WINDOWS TROUBLESHOOTING TOOLKIT &nbsp; / &nbsp; @VERSION@</header>
            <h1>System inventory</h1>
            """.Replace("@VERSION@",BuildInfo.Version));
        foreach (var group in rows.GroupBy(r => r.Section))
        {
            page.Append($"<h2>{E(group.Key)}</h2><table>");
            foreach (var r in group)
                page.Append($"<tr><th scope=\"row\">{E(r.Name)}</th><td>{E(r.Value)}</td></tr>");
            page.Append("</table>");
        }
        return page.Append("<footer>Software includes registered desktop apps for this computer and the current account. Review identifying information before sharing.</footer></body></html>").ToString();
    }
}
