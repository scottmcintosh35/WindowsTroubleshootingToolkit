using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace WindowsTroubleshootingToolkit;

// Runs RemoteHealth.ps1 on this PC. That script only sends read queries to the other one.
internal static class RemoteHealth
{
    private record Line(string? Name,string? Status,string? Value,string? Guidance,string? Error,bool Done,string? Build);
    internal static readonly TimeSpan Limit=TimeSpan.FromSeconds(120);

    public static async Task<HealthReport> CaptureAsync(string target,Action<Finding> found,CancellationToken token)
    {
        target=SupportTools.Target(target);
        return await ReadAsync(ToolkitActions.Child("RemoteHealth","Invoke-RemoteHealth -Json",new(){["target"]=target}),target,Limit,found,token);
    }

    internal static async Task<HealthReport> ReadAsync(ProcessStartInfo start,string target,TimeSpan limit,Action<Finding> found,CancellationToken token)
    {
        List<Finding> checks=[];
        string build="unknown";
        string? stopped="The check stopped early. The connection may have dropped.";
        void Add(Finding f){checks.Add(f);found(f);}
        token.ThrowIfCancellationRequested();
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(limit);
        using var child=new Process{StartInfo=start};
        try
        {
            if(!child.Start())throw new IOException("Windows PowerShell did not start.");
            var error=child.StandardError.ReadToEndAsync(timeout.Token);
            while(await child.StandardOutput.ReadLineAsync(timeout.Token) is string text)
            {
                if(!text.StartsWith('{'))continue;
                var line=JsonSerializer.Deserialize<Line>(text)!;
                if(line.Error!=null)throw new IOException(line.Error);
                if(line.Done){stopped=null;build=line.Build??build;}
                else if(line is {Name:not null,Status:"OK" or "Review" or "Info" or "Unknown",Value:not null,Guidance:not null})
                    Add(new(line.Name,line.Status,line.Value,line.Guidance));
            }
            await child.WaitForExitAsync(timeout.Token);
            string problem=(await error).Trim();
            if(checks.Count==0)throw new IOException(problem.Length>0?problem:"No readings came back.");
        }
        catch(OperationCanceledException) when(!token.IsCancellationRequested)
        {
            if(checks.Count==0)throw new IOException($"No answer within {limit.TotalSeconds:0} seconds.");
            stopped="That PC took too long to answer.";
        }
        finally{try{if(!child.HasExited)child.Kill(true);}catch(Exception){}}
        token.ThrowIfCancellationRequested();
        if(stopped!=null)Add(new("Remaining checks","Unknown","Not finished",stopped+" The readings above are still valid."));
        return new(DateTimeOffset.UtcNow,build,checks){Target=target};
    }
}
