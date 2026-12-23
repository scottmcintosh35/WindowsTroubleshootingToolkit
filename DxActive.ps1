Probe 'compare' 'Configured DNS comparison' 'Compare results with expected policy. Different answers can be normal for load balancing.' 'Compare DNS servers' {
    $servers=@(Get-NetAdapter | Where-Object Status -eq Up | ForEach-Object {(Get-DnsClientServerAddress -InterfaceIndex $_.ifIndex -AddressFamily IPv4).ServerAddresses} | Sort-Object -Unique | Select-Object -First 4)
    if(!$servers){Result Unknown 'No connected IPv4 resolvers.';return}
    $failed=0
    $lines=foreach($server in $servers){
        try{
            $watch=[Diagnostics.Stopwatch]::StartNew()
            $answers=Resolve-DnsName -Name $env:WTT_DOMAIN -Type A -Server $server -DnsOnly -QuickTimeout
            if(!$answers.IPAddress){throw 'No A record'}
            "$server - $($watch.ElapsedMilliseconds) ms - $($answers.IPAddress -join ', ')"
        }catch{$failed++;"$server - no A answer"}
    }
    ReviewIf ($failed -gt 0) ($lines -join '; ')
}
Probe 'route' 'PathPing route and packet loss' 'Compare loss at the destination with earlier hops. Routers may ignore probes even while forwarding traffic.' 'Trace route' {
    $lines=& "$env:SystemRoot\System32\pathping.exe" -4 -n -h 15 -q 4 -p 120 -w 500 $env:WTT_IP
    $last=$lines | Where-Object {$_ -match ('\s'+[regex]::Escape($env:WTT_IP)+'\s*$') -and $_ -match '%'} | Select-Object -Last 1
    $output=($lines|Select-Object -Last 32) -join [Environment]::NewLine
    if($last -match '=\s*(\d+)%'){
        $loss=[int]$Matches[1]
        ReviewIf ($loss -gt 0) "Destination loss: $loss% (short sample).`n$output"
    }else{Result Unknown ("No conclusive destination loss reading. "+$output)}
}
