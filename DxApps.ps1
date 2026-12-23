Probe 'spool' 'Print Spooler' 'If printing is expected, inspect the spooler and queued work before restarting anything.' 'Restart Print Spooler' {Svc Spooler}
Probe 'queues' 'Printer status and waiting jobs' 'Verify the selected printer and connection. Review other users'' jobs before clearing a shared queue.' 'Installed printers' {
    $printers=@(Get-CimInstance Win32_Printer -Filter 'Local=True')
    if(!$printers){Detail 'No local queues detected. Shared connections may be separate.';return}
    $jobs=@(Get-CimInstance Win32_PrintJob)
    $old=@($jobs|Where-Object {$_.TimeSubmitted -and $_.TimeSubmitted -lt (Get-Date).AddMinutes(-15)})
    $bad=@($printers|Where-Object {$_.WorkOffline -or $_.PrinterStatus -in 6,7})
    ReviewIf ($bad.Count -gt 0 -or $old.Count -gt 0) "$($printers.Count) local queues, $($jobs.Count) jobs, $($old.Count) older than 15 min. Offline or stopped: $($bad.Name -join ', ')"
}
Probe 'port' 'Printer ports' 'Use Printer connectivity test with the expected address and TCP port. WSD and USB ports have different tests.' 'Printer connectivity test' {
    $ports=Get-CimInstance Win32_TCPIPPrinterPort
    Detail (($ports|ForEach-Object {"$($_.HostAddress) / $($_.PortNumber) / protocol $($_.Protocol)"}) -join '; ')
}
Probe 'scanner' 'Scanning and Windows Image Acquisition' 'WIA can be started on demand. Check the scanner driver and USB connection.' 'Device Manager' {
    $devices=Get-CimInstance Win32_PnPEntity -Filter "PNPClass='Image'"
    $state=(Get-Service stisvc).Status
    Detail "WIA: $state. Imaging devices: $($devices.Name -join ', ')"
}
Probe 'audio' 'Audio services and endpoints' 'Check the selected output, mute status and Windows audio services.' 'Sound Devices' {
    $services=@(Get-Service Audiosrv,AudioEndpointBuilder | Where-Object Status -ne Running)
    $devices=@(Get-CimInstance Win32_PnPEntity -Filter "PNPClass='AudioEndpoint' AND Status='OK'")
    ReviewIf ($services.Count -gt 0 -or !$devices.Count) "Stopped services: $($services.Name -join ', '). Available endpoints: $($devices.Name -join ', ')"
}
Probe 'camera' 'Webcam and camera privacy' 'Review Privacy and security > Camera, app permissions and the physical shutter.' 'Device Manager' {
    $cams=@(Get-CimInstance Win32_PnPEntity -Filter "PNPClass='Camera' OR PNPClass='Image'")
    $path='Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam'
    $values=@(foreach($h in 'HKLM:','HKCU:'){(Get-ItemProperty "$h\$path" -ErrorAction SilentlyContinue).Value})
    if(!$cams -and !$values){Result Unknown 'No device or consent data.';return}
    ReviewIf ($values -contains 'Deny') "Camera or imaging: $($cams.Name -join ', '). Recorded consent: $($values -join ', ')"
}
Probe 'office' 'Microsoft Office installation and activation' 'Confirm licensing under File > Account. Some subscription licenses are not listed by Windows.' 'Repair Microsoft Office' {
    $c=Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Office\ClickToRun\Configuration' -ErrorAction SilentlyContinue
    try{
        $licenses=@(Get-CimInstance SoftwareLicensingProduct -Property Name,LicenseStatus -Filter "ApplicationID='0ff1ce15-a989-479d-af46-f275c6370663' AND PartialProductKey IS NOT NULL" -OperationTimeoutSec 5 -ErrorAction Stop)
    }catch{$licenses=@()}
    $installs=@(Get-ItemProperty 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*','HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue | Where-Object DisplayName -match '^Microsoft (Office|365)' | Select-Object -First 4)
    $state=if(!$licenses.Count){'activation unavailable'}else{($licenses|ForEach-Object {"$($_.Name): $($_.LicenseStatus) (1 means licensed)"}) -join '; '}
    if(!$licenses.Count -and !$installs.Count -and !$c.ProductReleaseIds -and !$c.VersionToReport){
        Result Unknown 'No Office installation or licensing information available.';return
    }
    $info="$($c.ProductReleaseIds) $($c.VersionToReport) $($installs.DisplayName -join ', ') / $state"
    if($licenses.Count -and !($licenses.LicenseStatus -contains 1)){Result Review $info}else{Detail $info}
}
Probe 'defaults' 'Default apps and PDF handler' 'Review Settings > Apps > Default apps for missing or incorrect handlers.' 'Folder Options' {
    $rows=foreach($ext in '.pdf','.docx','.xlsx','.jpg','.txt','.html','https','mailto'){
        $key=if($ext.StartsWith('.')){"HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\$ext\UserChoice"}else{"HKCU:\Software\Microsoft\Windows\Shell\Associations\UrlAssociations\$ext\UserChoice"}
        $v=(Get-ItemProperty -LiteralPath $key -ErrorAction SilentlyContinue).ProgId
        if(!$v){$v='system default or unset'}
        "$ext = $v"
    }
    Detail ($rows -join '; ')
}
Probe 'browser' 'Browser versions' 'Check updates in the browser and review proxy settings. Use the network test to check reachability.' 'Internet Options' {
    $versions=foreach($root in $env:ProgramFiles,${env:ProgramFiles(x86)},$env:LocalAppData){
        if(!$root){continue}
        foreach($app in 'Microsoft\Edge\Application\msedge.exe','Google\Chrome\Application\chrome.exe','Mozilla Firefox\firefox.exe'){
            $f=Get-Item -LiteralPath (Join-Path $root $app) -ErrorAction SilentlyContinue
            if($f){"$($f.Name) $($f.VersionInfo.ProductVersion)"}
        }
    }
    Detail ($versions -join '; ')
}
Probe 'search' 'Search service and index' 'Review indexing scope and service status. The indexer may start on demand.' 'Rebuild Search index' {
    $svc=Get-Service WSearch
    $index='unavailable'
    if($svc.Status -eq 'Running'){
        try{$mgr=New-Object -ComObject Microsoft.Windows.Search.Manager; $index=$mgr.GetCatalog('SystemIndex').NumberOfItems()}catch{}
    }
    ReviewIf ($svc.Status -ne 'Running') "Search: $($svc.Status). Indexed items: $index"
}
Probe 'rdp' 'Remote Desktop configuration' 'Confirm policy and Windows edition. Use the optional approved endpoint test for remote connectivity.' 'Remote Desktop Connection' {
    $k='HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server'
    $allow=(Get-ItemProperty -LiteralPath $k).fDenyTSConnections -eq 0
    $port=(Get-ItemProperty -LiteralPath "$k\WinStations\RDP-Tcp").PortNumber
    $listen=[bool](Get-NetTCPConnection -State Listen -LocalPort $port -ErrorAction SilentlyContinue)
    Detail "Allowed locally: $allow / service: $((Get-Service TermService).Status) / listening on $port : $listen"
}
Probe 'mail' 'Email application and configuration' 'Verify the mail client, webmail and account sign-in. Test only the endpoint and port supplied by your mail administrator.' 'Internet Options' {
    $v=(Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\Shell\Associations\UrlAssociations\mailto\UserChoice' -ErrorAction SilentlyContinue).ProgId
    $outlook=[bool](Get-Process OUTLOOK,olk -ErrorAction SilentlyContinue)
    Detail "Default mail handler: $v. Outlook process running: $outlook. No mailbox contents read."
}
