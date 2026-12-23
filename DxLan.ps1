Probe 'conflict' 'IPv4 address conflicts' 'Compare DHCP leases, the event details and equipment logs. A duplicate detection event can also be a false positive.' 'DHCP lease details' {
    $dup=@(Get-NetIPAddress -AddressFamily IPv4 | Where-Object AddressState -eq Duplicate)
    if($dup){Result Critical ("Duplicate address state: "+($dup.IPAddress -join ', '))}else{EventSummary @(Events System 4199 | Where-Object ProviderName -match 'tcpip')}
}
Probe 'lease' 'DHCP and lease details' 'A static address can be intentional. For DHCP compare server, lease expiration and adapter configuration.' 'DHCP lease details' {
    $rows=Get-CimInstance Win32_NetworkAdapterConfiguration -Filter 'IPEnabled=True' | ForEach-Object {
        if($_.DHCPEnabled){"$($_.Description): DHCP $($_.DHCPServer), expires $($_.DHCPLeaseExpires)"}else{"$($_.Description): static"}
    }
    Detail ($rows -join '; ')
}
Probe 'disconnect' 'Network disconnect history' 'Check the time against sleep, Wi-Fi roaming, cable or VPN changes. Disconnects can be normal.' 'Event Viewer' {
    EventSummary @(Events 'Microsoft-Windows-NetworkProfile/Operational' 10001) Info
}
Probe 'wifi' 'Nearby Wi-Fi channels' 'Compare nearby strong signals on the same channel. Location permission may be required.' 'Wi-Fi signal monitor' {
    $raw=& "$env:SystemRoot\System32\netsh.exe" wlan show networks mode=bssid
    $channels=@($raw|Where-Object {$_ -match '^\s*Channel\s*:\s*\d+'}|ForEach-Object {($_ -split ':')[-1].Trim()})
    if($channels){Detail (($channels|Group-Object|Sort-Object Count -Descending|ForEach-Object {"Channel $($_.Name): $($_.Count) radios"}) -join '; ')}
    else{Result Unknown 'No channel counts available. Check Wi-Fi, location access and language settings.'}
}
Probe 'proxy' 'Browser and system proxies' 'Check whether these settings match policy. A proxy can affect browsers even when ping succeeds.' 'Internet Options' {
    $s=Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings'
    $sys=& "$env:SystemRoot\System32\netsh.exe" winhttp show proxy | Out-String
    Detail "User proxy enabled: $([bool]$s.ProxyEnable). Automatic script set: $([bool]$s.AutoConfigURL). WinHTTP: $($sys.Trim())"
}
Probe 'firewall' 'Active network and firewall profiles' 'Confirm the location and firewall policy with your administrator before changing a profile.' 'Windows Defender Firewall (Advanced)' {
    $connections=@(Get-NetConnectionProfile)
    $fw=Get-NetFirewallProfile -PolicyStore ActiveStore
    $rows=@(foreach($x in $connections){
        $category=("$($x.NetworkCategory)" -replace 'DomainAuthenticated','Domain')
        $enabled=($fw|Where-Object Name -eq $category).Enabled
        "$($x.InterfaceAlias) - $category, firewall $enabled"
    })
    if(!$rows){Result Unknown 'No active profile.'}else{ReviewIf (@($rows -match 'firewall False').Count -gt 0) ($rows -join '; ')}
}
Probe 'wireless' 'Wireless link' 'Compare signal, channel and connection rate while the problem occurs.' 'Wi-Fi signal monitor' {
    $lines=& "$env:SystemRoot\System32\netsh.exe" wlan show interfaces
    Detail (($lines|Where-Object {$_ -match '^\s*(Signal|Channel|Receive rate|Transmit rate|State)\b'}) -join '; ')
}
