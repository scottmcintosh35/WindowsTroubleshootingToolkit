Probe 'bsod' 'Blue screens and stop codes' 'Compare the timestamp with driver changes. For a recurring crash, inspect the dump with a debugger.' 'Reliability Monitor' {
    $e=@(Events System 1001 'Microsoft-Windows-WER-SystemErrorReporting')
    EventSummary $e
}
Probe 'dump' 'Crash dump inventory' 'Preserve the dump for analysis. Dump contents are never collected.' 'Event Viewer' {
    $dir=Join-Path $env:SystemRoot 'Minidump'
    $files=@(if(Test-Path -LiteralPath $dir){Get-ChildItem -LiteralPath $dir -Filter *.dmp -File | Sort-Object LastWriteTime -Descending | Select-Object -First 5})
    $full=Join-Path $env:SystemRoot 'MEMORY.DMP'
    if(Test-Path -LiteralPath $full){$files+=Get-Item -LiteralPath $full}
    if($files){Detail (($files|ForEach-Object {"$($_.Name) - $($_.LastWriteTime) - $($_.Length) bytes"}) -join '; ')}
    else{Detail 'No dump files found at the standard paths.'}
}
Probe 'power' 'Unexpected shutdowns' 'Check outage records, power, overheating and crash times. A shutdown event alone does not identify the cause.' 'Event Viewer' {
    EventSummary @(Events System @(41,6008) -provider 'Microsoft-Windows-Kernel-Power','EventLog')
}
Probe 'appcrash' 'Application crashes and hangs' 'Match the application and faulting module with recent upgrades before repairing the app.' 'Reliability Monitor' {
    $e=@(Events Application @(1000,1002) -provider 'Application Error','Application Hang')
    if(!$e){Result OK 'No recorded application crashes or hangs in 14 days.';return}
    $top=$e | Group-Object {$_.Properties[0].Value} | Sort-Object Count -Descending | Select-Object -First 6 | ForEach-Object {
        $f=$_.Group[0];$module=if($f.Id -eq 1000){$f.Properties[3].Value}else{'Hang'}
        "$($_.Name) - $($_.Count) events - $module - latest $($f.TimeCreated)"
    }
    Result Review ($top -join [Environment]::NewLine)
}
Probe 'reliability' 'Recurring reliability events' 'Compare recurring sources in the Windows reliability timeline.' 'Reliability Monitor' {
    $records=@(Get-CimInstance Win32_ReliabilityRecords -Filter 'EventIdentifier=1000 OR EventIdentifier=1001 OR EventIdentifier=20 OR EventIdentifier=6008' | Where-Object TimeGenerated -gt (Get-Date).AddDays(-14))
    $groups=@($records | Group-Object SourceName,ProductName | Where-Object Count -ge 2 | Sort-Object Count -Descending)
    if(!$groups){Detail 'No repeated failures in the available 14-day records.'}else{Result Review (($groups | Select-Object -First 6 | ForEach-Object {"$($_.Name) x $($_.Count)"}) -join '; ')}
}
Probe 'drivers' 'Device and driver problems' 'Inspect the reported device code. Code 22 can mean a device was disabled on purpose.' 'Device Manager' {
    $bad=@(Get-CimInstance Win32_PnPEntity -Filter 'ConfigManagerErrorCode <> 0' | Where-Object ConfigManagerErrorCode -ne 45)
    if(!$bad){Result OK 'No active configuration errors reported.'}else{Result Review (($bad|Select-Object -First 15|ForEach-Object {"$($_.Name) - code $($_.ConfigManagerErrorCode)"}) -join '; ')}
}
Probe 'updates' 'Windows Update failures' 'Check the update ID and error code against later successes before resetting anything.' 'Check pending updates' {
    EventSummary @(Events System 20 'Microsoft-Windows-WindowsUpdateClient')
}
Probe 'boot' 'Boot delays' 'Inspect recurring app, driver or service delays in Startup performance impact.' 'Startup performance impact' {
    $log='Microsoft-Windows-Diagnostics-Performance/Operational'
    $events=@(Events $log @(100,101,102,103))
    $times=@($events|Where-Object Id -eq 100 | Select-Object -First 5 | ForEach-Object {
        $ms=(([xml]$_.ToXml()).Event.EventData.Data|Where-Object Name -eq BootTime).'#text'
        if($ms){[Math]::Round([double]$ms/1000,1)}
    })
    $delays=@($events|Where-Object Id -ne 100)
    if(!$times -and !$delays){Result Unknown 'No recent boot samples.';return}
    $text="Seconds, latest first: $($times -join ', '). Delay events: $($delays.Count)."
    if($delays){$text+=' '+(($delays|Select-Object -First 3|ForEach-Object {$_.Message}) -join ' ')}
    ReviewIf ($delays.Count -gt 0 -or $times[0] -gt 90) $text
}
Probe 'disklog' 'Disk and storage errors' 'Preserve important data. Check drive health and controller connections before making changes.' 'Drive reliability counters' {
    $pattern='disk|stor|ntfs|iastor|nvme'
    $faults=@(Events System @(7,11,51,55,129,153) -pattern $pattern)
    if($faults){EventSummary $faults Critical}
    else{EventSummary @(Events System 157 -pattern $pattern) Info}
}
Probe 'memorylog' 'Memory test history' 'A failed result warrants a scheduled memory test. Save work first. Opening this report never reboots Windows.' 'Windows Memory Diagnostic' {
    $e=@(Events System $null 'Microsoft-Windows-MemoryDiagnostics-Results' 90 4)
    if(!$e){Result Unknown 'No memory test recorded in the last 90 days.'}
    elseif($e[0].Level -in 1,2,3){EventSummary $e 'Critical'}else{EventSummary $e 'Info'}
}
Probe 'whea' 'Windows hardware errors' 'Repeated WHEA entries warrant a hardware review. Compare component names and timestamps.' 'Event Viewer' {
    EventSummary @(Events System $null 'Microsoft-Windows-WHEA-Logger')
}
Probe 'pending' 'Installer and pending update indicators' 'Check servicing and restart status. Do not interrupt Windows Installer.' 'Check pending updates' {
    $keys=@('HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\InProgress')
    $present=@($keys|Where-Object {Test-Path $_})
    $volatile=(Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Updates' -ErrorAction SilentlyContinue).UpdateExeVolatile
    if($volatile -and $volatile -ne 0){$present+='Pending update installer'}
    if($present){Result Review ($present -join '; ')}else{Detail 'No in-progress installer keys found. See Restart flags for servicing and file operations.'}
}
