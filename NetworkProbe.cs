using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace WindowsTroubleshootingToolkit;

internal static class NetworkProbe
{
    private static NetworkInterface[] Connected()=>NetworkInterface.GetAllNetworkInterfaces()
        .Where(n=>n.OperationalStatus==OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)).ToArray();
    private static bool V4(IPAddress ip)=>ip.AddressFamily==AddressFamily.InterNetwork;
    private static IPAddress[] Gateways()=>Connected().SelectMany(n=>n.GetIPProperties().GatewayAddresses)
        .Select(g=>g.Address).Where(ip=>V4(ip) && !ip.Equals(IPAddress.Any)).Distinct().Take(3).ToArray();
    private static long Errors(NetworkInterface n)
    {
        var s=n.GetIPStatistics();
        return s.IncomingPacketsWithErrors+s.OutgoingPacketsWithErrors+s.IncomingPacketsDiscarded+s.OutgoingPacketsDiscarded;
    }
    internal static Observation Address(IEnumerable<string> ips)
    {
        var list=ips.ToList();
        var usable=list.Where(x=>!x.StartsWith("169.254.") && !x.StartsWith("127.") && x!="0.0.0.0").ToList();
        return new("ipv4","IPv4 configuration",usable.Count>0?"OK":"Review",list.Count>0?string.Join(", ",list):"No IPv4 address found.",
            usable.Count>0?"An assigned address alone does not verify reachability.":"Check DHCP and link state. IPv6-only networks may be intentional.","DHCP lease details");
    }
    public static async Task<List<Observation>> Local(Department profile,CancellationToken token)
    {
        List<Observation> rows=[];
        try
        {
            var adapters=Connected();
            var ips=adapters.SelectMany(n=>n.GetIPProperties().UnicastAddresses).Where(x=>V4(x.Address)).Select(x=>x.Address.ToString()).ToArray();
            rows.Add(Address(ips));
            var auto=ips.Where(x=>x.StartsWith("169.254.")).ToList();
            rows.Add(new("apipa","Link-local addresses",auto.Count>0?"Review":"OK",auto.Count>0?string.Join(", ",auto):"No 169.254.x.x address detected.",
                "A self-assigned IPv4 address can indicate a missing DHCP lease. Check the affected adapter.","Network adapter properties"));
            var gates=Gateways();
            rows.Add(new("gateway","Configured IPv4 gateways",gates.Length>0?"Info":"Review",gates.Length==0?"No IPv4 gateway reported.":string.Join(", ",gates.Select(x=>x.ToString())),
                "Check the default route. Isolated and IPv6-only networks may have no IPv4 gateway.","Routing table"));
            var stats=new List<(NetworkInterface Nic,long Before)>();
            foreach(var n in adapters)
            {
                try
                {
                    long rate=n.Speed/1000000;
                    bool slow=n.NetworkInterfaceType==NetworkInterfaceType.Ethernet && rate>0 && rate<profile.MinimumMbps;
                    rows.Add(new("link."+n.Id,"Link • "+n.Name,rate<=0?"Unknown":slow?"Review":"Info",
                        $"{n.NetworkInterfaceType} • {(rate>0?rate+" Mbps":"speed unavailable")}",
                        slow?$"Below the {profile.MinimumMbps} Mbps Ethernet threshold. Check cable, docking station and switch negotiation.":"Reported link speed is independent of internet throughput.","Adapter statistics"));
                    stats.Add((n,Errors(n)));
                }catch(Exception){rows.Add(Observation.Missing("nic."+n.Id,n.Name,"Adapter counters unavailable."));}
            }
            await Task.Delay(1100,token);
            foreach(var (nic,before) in stats)
            {
                try
                {
                    long change=Errors(nic)-before;
                    rows.Add(new("errors."+nic.Id,"Errors and discards • "+nic.Name,change>0?"Review":change<0?"Unknown":"Info",
                        $"{before} cumulative at start • change {change:+0;-0;0} over about one second.",
                        "Resample during the issue. A discard can also reflect congestion or software filtering.","Adapter statistics"));
                }catch(Exception){rows.Add(Observation.Missing("err."+nic.Id,nic.Name,"The adapter changed during sampling."));}
            }
        }
        catch(Exception ex) when(ex is not OperationCanceledException){rows.Add(Observation.Missing("adapter","Network adapters",ex.GetType().Name));}
        return rows;
    }

    internal static async Task<bool> Tcp(string host,int port,CancellationToken token)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(3500);
        using var c=new TcpClient();
        try{await c.ConnectAsync(host,port,limit.Token);return true;}
        catch(Exception) when(!token.IsCancellationRequested){return false;}
    }

    private static async Task<PingReply?> Echo(IPAddress target,int bytes,bool df,CancellationToken token)
    {
        using var ping=new Ping();
        try{return await ping.SendPingAsync(target,TimeSpan.FromMilliseconds(950),new byte[bytes],new PingOptions(64,df),token);}
        catch(Exception) when(!token.IsCancellationRequested){return null;}
    }

    internal static Observation Stats(List<int?> points)
    {
        var replies=points.OfType<int>().ToList();
        if(replies.Count==0)return Observation.Missing("latency","Latency and packet loss","No echo replies. ICMP may be filtered.");
        var deltas=points.Zip(points.Skip(1)).Where(t=>t.First.HasValue && t.Second.HasValue)
            .Select(t=>Math.Abs(t.First!.Value-t.Second!.Value)).ToList();
        var jitter=deltas.Count==0?"n/a":$"{deltas.Average():0.0} ms";
        return new("latency","Latency, jitter and loss",replies.Count<points.Count?"Review":"Info",
            $"{replies.Count}/{points.Count} replies • loss {100d*(points.Count-replies.Count)/points.Count:0.#}% • average {replies.Average():0.0} ms • mean adjacent change {jitter}",
            "Compare with the gateway and repeat during the fault. Missing ICMP replies may reflect filtering.","Continuous connection monitor");
    }

    public static async Task Active(Department profile,List<Observation> rows,List<int?> points,IProgress<Pulse> plot,bool deep,CancellationToken token)
    {
        var ip=IPAddress.Parse(profile.TestIP);
        var host=profile.DnsName;
        try
        {
            foreach(var gateway in Gateways())
            {
                var echo=await Echo(gateway,32,false,token);
                rows.Add(new("ping."+gateway,"Gateway • "+gateway,echo?.Status==IPStatus.Success?"OK":"Unknown",
                    echo?.Status==IPStatus.Success?$"Reply in {echo.RoundtripTime} ms":"No ICMP reply.",
                    "Some gateways ignore echo requests. Compare the external TCP test.","Network details"));
            }
        }catch(Exception e) when(e is not OperationCanceledException){rows.Add(Observation.Missing("gatewayPing","Gateway ping","Unable to read gateways."));}
        bool open=await Tcp(profile.TestIP,443,token);
        rows.Add(new("external","Direct IP connection",open?"OK":"Review",$"{ip}:443 • "+(open?"connected":"no connection"),
            "Only one TCP endpoint was tested. A firewall can block this endpoint while other sites work.","TCP port connectivity"));
        try
        {
            var ips=await Dns.GetHostAddressesAsync(host,token).WaitAsync(TimeSpan.FromSeconds(5),token);
            if(ips.Length==0)throw new SocketException();
            rows.Add(new("dns","System name resolution","OK",host+" → "+string.Join(", ",ips.Take(5).Select(x=>x.ToString())),
                "Local cache and hosts entries can influence this lookup. Compare direct resolver results.","Compare DNS servers"));
        }
        catch(Exception) when(!token.IsCancellationRequested){rows.Add(new("dns","System name resolution","Review",$"Could not resolve {host}.","Verify the name and configured DNS servers.","DNS lookup"));}
        try
        {
            var rev=await Dns.GetHostEntryAsync(ip).WaitAsync(TimeSpan.FromSeconds(4),token);
            rows.Add(new("reverse","Reverse DNS","Info",$"{ip} → {rev.HostName}","Compare the returned name with your DNS records.","DNS lookup"));
        }
        catch(Exception) when(!token.IsCancellationRequested){rows.Add(Observation.Missing("reverse","Reverse DNS","No PTR response. A reverse record may be optional."));}
        for(int i=0;i<12;i++)
        {
            token.ThrowIfCancellationRequested();
            var reply=await Echo(ip,32,false,token);
            int? ms=reply?.Status==IPStatus.Success?(int)reply.RoundtripTime:null;
            points.Add(ms);plot.Report(new(profile.TestIP,ms));
            if(i<11)await Task.Delay(350,token);
        }
        rows.Add(Stats(points));
        if(!deep)return;
        int lo=575,hi=1500;
        bool unknown=false;
        while(lo<hi)
        {
            int test=(lo+hi+1)/2;
            var response=await Echo(ip,test-28,true,token);
            if(response?.Status==IPStatus.Success)lo=test;
            else if(response?.Status==IPStatus.PacketTooBig)hi=test-1;
            else{unknown=true;break;}
        }
        rows.Add(new("mtu","IPv4 path MTU",unknown||lo==575?"Unknown":"Info",
            unknown||lo==575?"No conclusive fragmentation response.":$"Largest successful test: {lo} bytes including headers (cap 1500).",
            "A VPN or tunnel can reduce the path MTU. Do not change interface settings on this result alone.","Trace route"));
    }
}
