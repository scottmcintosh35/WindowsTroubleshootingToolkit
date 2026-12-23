# Lists recent changes and crashes on this PC from Windows logs and the installed apps list. Read only.
function Read-Log($log,$ids,$provider) {
    try{@(Get-WinEvent -FilterHashtable @{LogName=$log;Id=$ids;ProviderName=$provider;StartTime=$since} -MaxEvents 5000)}
    catch{if($_.FullyQualifiedErrorId -notmatch '^(NoMatchingEventsFound|NoMatchingProvidersFound|NoMatchingLogsFoundForProvider)(,|$)'){throw}}
}
function Get-Field($event,$index) {if($event.Properties.Count -gt $index){"$($event.Properties[$index].Value)".Trim()}else{''}}
function Change($when,$kind,$title,$detail='',$routine=$false,$dayOnly=$false) {
    [pscustomobject]@{When=$when;Kind=$kind;Title=("$title" -replace '\s+',' ').Trim();Detail=("$detail" -replace '\s+',' ').Trim();Routine=[bool]$routine;DayOnly=[bool]$dayOnly}
}
function Get-Day($event) {$event.TimeCreated.Date}
function Get-Maker($version,$maker) {(@(if($version){"Version $version"};if($maker){$maker}) -join ' / ')}
function Get-Times($count) {if($count -gt 1){" ($count times)"}else{''}}

function Read-UpdateChanges {
    $events=@(Read-Log System @(19,20) 'Microsoft-Windows-WindowsUpdateClient')
    foreach($g in $events | Group-Object Id,{Get-Field $_ $(if($_.Id -eq 20){1}else{0})},{Get-Day $_}){
        $e=$g.Group[0]
        $failed=$e.Id -eq 20
        $title=Get-Field $e $(if($failed){1}else{0})
        # Store updates start with a product ID. Definitions arrive several times a day.
        $store=$title -cmatch '^9[A-Z0-9]{11}-'
        $title=$title -creplace '^9[A-Z0-9]{11}-',''
        $routine=$store -or $title -match 'KB2267602|KB890830|KB4052623'
        $detail=if($store){'Store app'}else{'Windows Update'}
        if($failed){
            $code=Get-Field $e 0
            if($code -match '^-?\d+$'){$code='0x{0:X8}' -f ([int64]$code -band 4294967295)}
            $detail+=" / error $code"
        }
        Change $e.TimeCreated 'Update' "$(if($failed){'Failed: '})$title$(Get-Times $g.Count)" $detail $routine
    }
    foreach($key in Get-ChildItem 'HKLM:\SYSTEM\Setup' | Where-Object PSChildName -match '^Source OS \(Updated on (.+)\)$'){
        $when=[datetime]::MinValue
        if([datetime]::TryParse(($key.PSChildName -replace '^Source OS \(Updated on (.+)\)$','$1'),[Globalization.CultureInfo]::InvariantCulture,'None',[ref]$when) -and $when -ge $since){
            Change $when 'Update' 'Windows was upgraded to a new version' "Before: $($key.GetValue('ProductName')) $($key.GetValue('DisplayVersion')) build $($key.GetValue('CurrentBuild'))"
        }
    }
}

function Read-DriverChanges {
    $rows=foreach($e in Read-Log 'Microsoft-Windows-Kernel-PnP/Configuration' 400 'Microsoft-Windows-Kernel-PnP'){
        $f=@{};foreach($d in ([xml]$e.ToXml()).Event.EventData.Data){$f[$d.Name]=$d.'#text'}
        [pscustomobject]@{TimeCreated=$e.TimeCreated;Device=$f.DeviceInstanceId;Inf=$f.DriverName;Version=$f.DriverVersion;Provider=$f.DriverProvider}
    }
    $seen=@{}
    # An installer can step through many old versions. Keep the last one for each device and day.
    $last=@($rows | Where-Object Device | Group-Object Device,{Get-Day $_} | ForEach-Object {$_.Group | Sort-Object TimeCreated | Select-Object -Last 1})
    foreach($g in $last | Sort-Object TimeCreated | Group-Object Inf,Version,{Get-Day $_}){
        $r=$g.Group[0]
        $names=@($g.Group | ForEach-Object {
            $info=Get-ItemProperty -LiteralPath "HKLM:\SYSTEM\CurrentControlSet\Enum\$($_.Device)" -ErrorAction SilentlyContinue
            $name=if($info.FriendlyName){$info.FriendlyName}else{$info.DeviceDesc}
            if($name){($name -split ';')[-1]}
        } | Select-Object -Unique)
        $title=if($names){($names | Select-Object -First 3) -join ', '}else{"Device using $($r.Inf)"}
        if($names.Count -gt 3){$title+=" and $($names.Count-3) more"}
        $key="$title|$($r.Version)"
        # Drivers that come with Windows, and the same driver added again, are routine.
        $routine=$r.Inf -notlike 'oem*' -or $seen[$key]
        $seen[$key]=$true
        Change $r.TimeCreated 'Driver' $title "Driver $($r.Version) from $($r.Provider)" $routine
    }
}

function Read-ProgramChanges {
    $apps=@(foreach($root in 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall','HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall','HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall'){
        Get-ChildItem $root -ErrorAction SilentlyContinue | ForEach-Object {Get-ItemProperty -LiteralPath $_.PSPath -ErrorAction SilentlyContinue} | Where-Object DisplayName
    })
    $parts=@{};foreach($a in $apps){if($a.SystemComponent -eq 1){$parts[$a.DisplayName]=$true}}
    foreach($a in $apps){if($a.SystemComponent -ne 1){$parts.Remove($a.DisplayName)}}
    $logged=@{}
    foreach($g in Read-Log Application @(1033,1034) 'MsiInstaller' | Group-Object Id,{Get-Field $_ 0},{Get-Field $_ 1},{Get-Field $_ 3},{Get-Day $_}){
        $e=$g.Group[0]
        $name=Get-Field $e 0;$code=Get-Field $e 3
        $word=if($e.Id -eq 1033){'Installed'}else{'Removed'}
        # 3010 and 1641 mean success with a restart.
        $failed=$code -notin '0','3010','1641'
        if($failed){$word=if($e.Id -eq 1033){'Install failed'}else{'Removal failed'}}
        elseif($e.Id -eq 1033){$logged["$name|$($e.TimeCreated.ToString('yyyyMMdd'))"]=$true}
        Change $e.TimeCreated 'Program' "${word}: $name$(Get-Times $g.Count)" "$(Get-Maker (Get-Field $e 1) (Get-Field $e 4))$(if($failed){" / error $code"})" ($parts[$name] -and !$failed)
    }
    foreach($a in $apps | Where-Object {$_.SystemComponent -ne 1 -and "$($_.InstallDate)" -match '^\d{8}$'} | Sort-Object DisplayName,DisplayVersion,InstallDate -Unique){
        $when=[datetime]::MinValue
        if(![datetime]::TryParseExact("$($a.InstallDate)",'yyyyMMdd',[Globalization.CultureInfo]::InvariantCulture,'None',[ref]$when) -or $when -lt $since.Date -or $logged["$($a.DisplayName)|$($a.InstallDate)"]){continue}
        Change $when 'Program' "Installed or updated: $($a.DisplayName)" (Get-Maker $a.DisplayVersion $a.Publisher) $false $true
    }
}

function Read-ServiceChanges {
    $seen=@{}
    foreach($e in Read-Log System 7045 'Service Control Manager' | Sort-Object TimeCreated){
        $name=Get-Field $e 0
        # Keep the program path only. Arguments can hold private values.
        $path=(Get-Field $e 1)
        $path=if($path -match '^"([^"]+)"'){$Matches[1]}elseif($path -match '^(.+?\.(exe|sys|dll))(\s|$)'){$Matches[1]}else{($path -split '\s')[0]}
        # Some updaters add a service for each version. Only the first is news.
        $key=$name -replace '[\d.]+',''
        Change $e.TimeCreated 'Service' "New service: $name" $path $seen[$key]
        $seen[$key]=$true
    }
}

function Read-RestartChanges {
    $previous=$null
    foreach($e in Read-Log System 1074 'User32' | Sort-Object TimeCreated){
        # Windows can log one restart twice.
        if($previous -and ($e.TimeCreated-$previous).TotalMinutes -lt 3){continue}
        $previous=$e.TimeCreated
        $program=Split-Path ((Get-Field $e 0) -replace '\s+\([^)]*\)$','') -Leaf
        $action=Get-Field $e 4
        $action=if($action){$action.Substring(0,1).ToUpper()+$action.Substring(1)}else{'Shutdown'}
        Change $e.TimeCreated 'Restart' "$action requested" "By $program for $(Get-Field $e 6) / $(Get-Field $e 2)"
    }
}

function Read-CrashChanges {
    $previous=$null
    foreach($e in Read-Log System @(41,6008) @('Microsoft-Windows-Kernel-Power','EventLog') | Sort-Object TimeCreated){
        if($previous -and ($e.TimeCreated-$previous).TotalMinutes -lt 10){continue}
        $previous=$e.TimeCreated
        Change $e.TimeCreated 'Crash' 'Windows started after an unexpected shutdown' 'Power loss, a freeze, a forced power off or a crash. The time shown is when Windows started again.'
    }
    foreach($e in Read-Log System 1001 'Microsoft-Windows-WER-SystemErrorReporting'){
        Change $e.TimeCreated 'Crash' 'Blue screen' "Stop code $((Get-Field $e 0) -replace '\s.*$','')"
    }
    # Look at the whole log here, so a first crash is really the first one on record.
    $first=@{}
    $start=$since;$since=[datetime]'2000-01-01'
    $events=@(Read-Log Application @(1000,1002) @('Application Error','Application Hang') | Sort-Object TimeCreated)
    $since=$start
    foreach($e in $events){$name=Get-Field $e 0;if(!$first.ContainsKey($name)){$first[$name]=$e.TimeCreated}}
    foreach($g in $events | Where-Object {$_.TimeCreated -ge $since} | Group-Object Id,{Get-Field $_ 0},{Get-Day $_}){
        $e=$g.Group[0];$name=Get-Field $e 0
        $detail=if($e.Id -eq 1000){"Faulting module: $(Get-Field $e 3)"}else{'The app stopped responding.'}
        if($first[$name] -eq $e.TimeCreated){$detail="First crash on record for this app. $detail"}
        Change $e.TimeCreated 'Crash' "$name $(if($e.Id -eq 1000){'crashed'}else{'stopped responding'})$(Get-Times $g.Count)" $detail
    }
}

function Read-Timeline {
    foreach($part in ([ordered]@{Updates='Read-UpdateChanges';Drivers='Read-DriverChanges';Programs='Read-ProgramChanges';Services='Read-ServiceChanges';Restarts='Read-RestartChanges';Crashes='Read-CrashChanges'}).GetEnumerator()){
        try{& $part.Value | Where-Object {$_.When -ge $since -or ($_.DayOnly -and $_.When -ge $since.Date)}}
        catch{[pscustomobject]@{Missing=$part.Key}}
    }
    foreach($log in 'System','Application','Microsoft-Windows-Kernel-PnP/Configuration'){
        $oldest=try{(Get-WinEvent -LogName $log -Oldest -MaxEvents 1).TimeCreated}catch{Get-Date}
        [pscustomobject]@{Log=$log;Oldest=$oldest}
    }
}

function Invoke-Timeline([switch]$Json) {
    $since=(Get-Date).AddDays(-[int]$env:WTK_timelinedays)
    if($Json){
        # One line per item, so a slow PC still shows what was read.
        Read-Timeline | ForEach-Object {
            foreach($field in 'When','Oldest'){if($_.$field){$_.$field=$_.$field.ToString('s')}}
            ConvertTo-Json -Compress -InputObject $_
        }
        '{"Done":true}'
        return
    }
    $rows=@(Read-Timeline)
    $changes=@($rows | Where-Object Kind)
    $shown=@($changes | Where-Object {!$_.Routine})
    "Changes and crashes on this PC in the last $env:WTK_timelinedays day(s), newest first."
    foreach($day in $shown | Group-Object {$_.When.Date} | Sort-Object {$_.Group[0].When.Date} -Descending){
        ''
        $day.Group[0].When.ToString('dddd, MMMM d, yyyy')
        foreach($r in $day.Group | Sort-Object When -Descending){
            '  {0,-8} {1,-8} {2}' -f $(if($r.DayOnly){'--'}else{$r.When.ToString('t')}),$r.Kind,$r.Title
            if($r.Detail){'  {0,-17} {1}' -f '',$r.Detail}
        }
    }
    ''
    "$($shown.Count) shown. $($changes.Count-$shown.Count) routine items hidden, such as Store app updates and virus definitions."
    foreach($r in $rows | Where-Object Missing){"Could not read: $($r.Missing)."}
    foreach($r in $rows | Where-Object {$_.Oldest -and $_.Oldest -gt $since}){"The $($r.Log) log only goes back to $($r.Oldest.ToString('d'))."}
}
