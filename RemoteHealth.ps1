# Reads another PC through Windows management queries. No script or program runs on that PC.
function Test-RemotePort($name,$port) {
    $client=[Net.Sockets.TcpClient]::new()
    try{$client.ConnectAsync($name,$port).Wait(2500) -and $client.Connected}catch{$false}finally{$client.Dispose()}
}

function Get-ConnectReason($problem) {
    $text="$($problem.FullyQualifiedErrorId) $($problem.Exception.Message)"
    if($text -match '0x80070005|0x80338104|AccessDenied|Access is denied'){
        return 'Access denied. Start the toolkit with an account that is an administrator on that PC.'
    }
    if($text -match '0x800706BA|RPC server'){return 'The PC answered, but its firewall blocks management queries.'}
    if($text -match '0x80090322|0x80090311|0x8009030E|0x803380E4|TrustedHosts|Kerberos'){
        return 'Windows could not verify that PC. Use its full name instead of an IP address, and check that both PCs are in the same domain.'
    }
    ($problem.Exception.Message -replace '\s+',' ').Trim()
}

function Connect-RemotePC($name) {
    try{$null=[Net.Dns]::GetHostAddresses($name)}
    catch{throw "The name $name was not found. Check the spelling, or connect to the network or VPN that PC uses."}
    $reasons=@()
    $open=$false
    foreach($way in @('Wsman',5985,'Windows Remote Management'),@('Dcom',135,'WMI')){
        if(!(Test-RemotePort $name $way[1])){continue}
        $open=$true
        try{
            $option=if($way[0] -eq 'Dcom'){New-CimSessionOption -PacketIntegrity -PacketPrivacy}
                else{New-CimSessionOption -Protocol Wsman}
            $session=New-CimSession -ComputerName $name -SessionOption $option -OperationTimeoutSec 20
            # A session can open before Windows checks access, so read something small.
            $system=Get-CimInstance Win32_OperatingSystem -CimSession $session
            if($system){return [pscustomobject]@{Session=$session;Way=$way[2];System=$system}}
        }catch{$reasons+="$($way[2]): $(Get-ConnectReason $_)"}
    }
    if(!$open){throw "$name did not answer. It may be off, asleep, on another network, or blocking remote management in its firewall."}
    throw ($reasons -join ' ')
}

function Read-Remote($class,$filter='',$namespace='root/cimv2') {
    $query=@{ClassName=$class;Namespace=$namespace;CimSession=$remote.Session}
    if($filter){$query.Filter=$filter}
    Get-CimInstance @query
}

# Returns true or false for a registry key on the other PC. Never writes.
function Test-RemoteKey($path) {
    $answer=Invoke-CimMethod -CimSession $remote.Session -Namespace root/cimv2 -ClassName StdRegProv -MethodName EnumKey -Arguments @{hDefKey=[uint32]2147483650;sSubKeyName=$path}
    if($answer.ReturnValue -eq 0){return $true}
    if($answer.ReturnValue -eq 2){return $false}
    throw 'Registry read failed'
}

function Reading($status,$value,$next) {[pscustomobject]@{Status=$status;Value=$value;Guidance=$next}}

$remoteChecks=[ordered]@{
    'Computer'={
        $pc=Read-Remote Win32_ComputerSystem
        $os=$remote.System
        $text="$($pc.Name) / $($pc.Manufacturer) $($pc.Model) / $($os.Caption) build $($os.BuildNumber)"
        $text+=if($pc.UserName){" / signed in: $($pc.UserName)"}else{' / nobody signed in at the PC'}
        $asked=$env:WTK_target.Split('.')[0]
        $address=$null
        if([Net.IPAddress]::TryParse($env:WTK_target,[ref]$address) -or $asked -eq 'localhost' -or $asked -eq $pc.Name -or $asked -eq $pc.DNSHostName){
            Reading Info $text "Read through $($remote.Way)."
        }else{Reading Review $text "You asked for $asked, but $($pc.Name) answered. The DNS record may be out of date. Check that this is the right PC."}
    }
    'Drive space'={
        $low=$false
        $rows=foreach($d in Read-Remote Win32_LogicalDisk 'DriveType=3' | Where-Object Size){
            $free=100*$d.FreeSpace/$d.Size
            if($free -lt 10 -or ($d.DeviceID -eq $remote.System.SystemDrive -and $d.FreeSpace -lt 5GB)){$low=$true}
            '{0} {1:0.#} GiB free ({2:0.#}%)' -f $d.DeviceID,($d.FreeSpace/1GB),$free
        }
        if(!$rows){throw 'No drives'}
        if($low){Reading Review ($rows -join ' / ') 'A drive is under 10% free, or the Windows drive is under 5 GiB. Review what can be removed.'}
        else{Reading OK ($rows -join ' / ') 'Every drive has at least 10% free.'}
    }
    'Drive health'={
        $state=@{0='Healthy';1='Warning';2='Unhealthy'}
        $disks=@(Read-Remote MSFT_PhysicalDisk '' root/Microsoft/Windows/Storage)
        if(!$disks){throw 'No drives'}
        $text=($disks | ForEach-Object {"$($_.FriendlyName): $(if($state.ContainsKey([int]$_.HealthStatus)){$state[[int]$_.HealthStatus]}else{'unknown'})"}) -join ' / '
        if($disks | Where-Object HealthStatus -in 1,2){Reading Review $text 'Back up important data now, then test or replace the drive.'}
        elseif($disks | Where-Object HealthStatus -ne 0){Reading Info $text 'Some drives do not report their health.'}
        else{Reading OK $text 'Windows reports no drive warnings.'}
    }
    'Restart needed'={
        $why=@()
        if(Test-RemoteKey 'SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired'){$why+='Windows Update'}
        if(Test-RemoteKey 'SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending'){$why+='Windows servicing'}
        if($why){Reading Review "Pending: $($why -join ', ')" 'Agree on a time with the user, then restart.'}
        else{Reading OK 'No restart pending' 'Some installers use other indicators.'}
    }
    'Uptime'={
        $up=$remote.System.LocalDateTime-$remote.System.LastBootUpTime
        Reading Info ('{0} days {1} hours, since {2:g}' -f [math]::Floor($up.TotalDays),$up.Hours,$remote.System.LastBootUpTime) 'Time since Windows started. Fast Startup can extend this period.'
    }
    'Clock'={
        $gap=[math]::Abs(((Get-Date)-(Read-Remote Win32_OperatingSystem).LocalDateTime).TotalMinutes)
        if($gap -ge 5){Reading Review ('{0:0} minutes different from this PC' -f $gap) 'A difference of 5 minutes or more can break domain sign-in. Check both clocks.'}
        else{Reading OK 'Within 5 minutes of this PC' 'Domain sign-in needs matching clocks.'}
    }
    'Memory'={
        $os=Read-Remote Win32_OperatingSystem
        $used=100*(1-$os.FreePhysicalMemory/$os.TotalVisibleMemorySize)
        $text='{0:0.#}% used of {1:0.#} GiB' -f $used,($os.TotalVisibleMemorySize/1MB)
        if($used -ge 90){Reading Review $text 'Check which apps use the most memory.'}else{Reading OK $text 'Below 90% during this sample.'}
    }
    'Processor'={
        $load=(Read-Remote Win32_Processor | Where-Object {$null -ne $_.LoadPercentage} | Measure-Object LoadPercentage -Average).Average
        if($null -eq $load){throw 'No reading'}
        if($load -ge 90){Reading Review ('{0:0}%' -f $load) 'If this stays high, check which apps use the processor.'}else{Reading OK ('{0:0}%' -f $load) 'Below 90% during this sample.'}
    }
    'Services'={
        $core='Dhcp','Dnscache','EventLog','LanmanServer','LanmanWorkstation','mpssvc','BFE','RpcSs','Winmgmt','Schedule','ProfSvc','Spooler','WinDefend'
        # 1077 means never started since boot. Services with a trigger start only when needed.
        $stopped=@(Read-Remote Win32_Service "StartMode='Auto' AND State<>'Running'" | Where-Object {
            # The retired maps service reports a failure on healthy PCs.
            $_.Name -ne 'MapsBroker' -and ($core -contains $_.Name -or ($_.ExitCode -notin 0,1077 -and !(Test-RemoteKey "SYSTEM\CurrentControlSet\Services\$($_.Name)\TriggerInfo")))
        })
        if($stopped){Reading Review (($stopped | Select-Object -First 12 | ForEach-Object {"$($_.DisplayName) ($($_.State), code $($_.ExitCode))"}) -join ' / ') 'These should start by themselves. Check whether each one is still needed before starting it.'}
        else{Reading OK 'No failed automatic services' 'Services that start only when needed are ignored.'}
    }
    'Virus protection'={
        $d=Read-Remote MSFT_MpComputerStatus '' root/Microsoft/Windows/Defender
        if(!$d){throw 'No reading'}
        $text="Real-time protection $(if($d.RealTimeProtectionEnabled){'on'}else{'off'}) / definitions $($d.AntivirusSignatureAge) day(s) old"
        if($d.AMRunningMode -and $d.AMRunningMode -ne 'Normal'){Reading Info "Microsoft Defender mode: $($d.AMRunningMode)" 'Another antivirus may be in charge. Check that product.'}
        elseif(!$d.RealTimeProtectionEnabled -or $d.AntivirusSignatureAge -gt 7){Reading Review $text 'Check Windows Security on that PC.'}
        else{Reading OK $text 'Microsoft Defender is active.'}
    }
    'Windows updates'={
        $dates=@(Read-Remote Win32_QuickFixEngineering | ForEach-Object {
            $when=[datetime]::MinValue
            if($_.InstalledOn -is [datetime]){$_.InstalledOn}
            elseif([datetime]::TryParse("$($_.InstalledOn)",[Globalization.CultureInfo]::InvariantCulture,'None',[ref]$when)){$when}
        } | Sort-Object -Descending)
        if(!$dates){throw 'No dates'}
        $age=[math]::Floor(((Get-Date)-$dates[0]).TotalDays)
        if($age -gt 60){Reading Review ('Last installed {0:d}, {1} days ago' -f $dates[0],$age) 'Windows normally updates every month. Check Windows Update.'}
        else{Reading OK ('Last installed {0:d}' -f $dates[0]) 'This shows the last update, not whether every update is installed.'}
    }
    'Crashes and shutdowns'={
        $from=[Management.ManagementDateTimeConverter]::ToDmtfDateTime((Get-Date).AddDays(-14))
        $events=@(Read-Remote Win32_NTLogEvent "Logfile='System' AND TimeGenerated>='$from' AND (EventCode=41 OR EventCode=6008 OR EventCode=1001)")
        $blue=@($events | Where-Object {$_.EventCode -eq 1001 -and $_.SourceName -match 'WER-SystemErrorReporting|BugCheck'})
        # One power loss writes both 41 and 6008. Count the larger set, not the sum.
        $power=[math]::Max(@($events | Where-Object {$_.EventCode -eq 41 -and $_.SourceName -match 'Kernel-Power'}).Count,@($events | Where-Object {$_.EventCode -eq 6008}).Count)
        if($blue -or $power){Reading Review "Blue screens: $($blue.Count) / unexpected shutdowns: $power, in the last 14 days" 'Ask what happened, then compare the times with driver changes, power and heat.'}
        else{Reading OK 'None in the last 14 days' 'Checked for blue screens and unexpected shutdowns.'}
    }
    'App crashes'={
        $from=[Management.ManagementDateTimeConverter]::ToDmtfDateTime((Get-Date).AddDays(-14))
        $events=@(Read-Remote Win32_NTLogEvent "Logfile='Application' AND TimeGenerated>='$from' AND (EventCode=1000 OR EventCode=1002)" | Where-Object SourceName -in 'Application Error','Application Hang')
        $top=@($events | Where-Object InsertionStrings | Group-Object {$_.InsertionStrings[0]} | Sort-Object Count -Descending)
        if($top | Where-Object Count -ge 3){Reading Review (($top | Select-Object -First 5 | ForEach-Object {"$($_.Name) x $($_.Count)"}) -join ' / ') 'An app has failed at least 3 times in 14 days. Check for an update to it first.'}
        elseif($events){Reading Info (($top | Select-Object -First 5 | ForEach-Object {"$($_.Name) x $($_.Count)"}) -join ' / ') 'A few crashes in 14 days with no clear pattern.'}
        else{Reading OK 'None in the last 14 days' 'Checked for app crashes and hangs.'}
    }
    'Devices'={
        $bad=@(Read-Remote Win32_PnPEntity 'ConfigManagerErrorCode<>0' | Where-Object ConfigManagerErrorCode -ne 45)
        if($bad){Reading Review (($bad | Select-Object -First 10 | ForEach-Object {"$($_.Name) (code $($_.ConfigManagerErrorCode))"}) -join ' / ') 'Check these in Device Manager. Code 22 means the device was turned off.'}
        else{Reading OK 'No device problems' 'Windows reports no driver or device errors.'}
    }
}

function Invoke-RemoteHealth([switch]$Json) {
    $remote=$null
    try{$remote=Connect-RemotePC $env:WTK_target}
    catch{
        if($Json){[pscustomobject]@{Error=$_.Exception.Message} | ConvertTo-Json -Compress}else{"Could not check $env:WTK_target.";$_.Exception.Message}
        exit 1
    }
    $review=0;$missing=0
    if(!$Json){"Health check of $env:WTK_target. Read only, nothing on that PC is changed.";''}
    foreach($check in $remoteChecks.GetEnumerator()){
        try{$r=& $check.Value}
        catch{$r=Reading Unknown 'Unavailable' 'That PC did not allow or support this reading.'}
        if($r.Status -eq 'Review'){$review++}elseif($r.Status -eq 'Unknown'){$missing++}
        if($Json){[pscustomobject]@{Name=$check.Key;Status=$r.Status;Value="$($r.Value)";Guidance=$r.Guidance} | ConvertTo-Json -Compress}
        else{
            '{0,-8} {1,-23} {2}' -f $r.Status.ToUpperInvariant(),$check.Key,$r.Value
            if($r.Status -in 'Review','Unknown'){'{0,-32} {1}' -f '',$r.Guidance}
        }
    }
    if($Json){[pscustomobject]@{Done=$true;Build="$($remote.System.BuildNumber)"} | ConvertTo-Json -Compress}
    else{'';"$review to review, $missing unavailable, $($remoteChecks.Count) checks."}
    Remove-CimSession $remote.Session
}
