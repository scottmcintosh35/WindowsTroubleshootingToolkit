# Windows PowerShell parser and synthetic probe tests. No network connections.
$ErrorActionPreference='Stop'
$source=Split-Path $PSScriptRoot
foreach($file in Get-ChildItem "$source\Dx*.ps1"){
    $tokens=$null
    $issues=$null
    $null=[System.Management.Automation.Language.Parser]::ParseInput([IO.File]::ReadAllText($file.FullName),[ref]$tokens,[ref]$issues)
    if($issues){throw "$file failed to parse: $issues"}
}
'PASS parse every embedded script'
. "$source\DxCommon.ps1"
$records=@([pscustomobject]@{Id=1001;TimeCreated=Get-Date;Message='STOP 0x000000EF';ProviderName='Microsoft-Windows-WER-SystemErrorReporting'})
function Get-WinEvent($FilterHashtable,$MaxEvents=[int]::MaxValue){
    if($deny){throw [UnauthorizedAccessException]::new()}
    if($FilterHashtable.ProviderName -contains 'EventLog'){
        Write-Error 'Missing publisher' -ErrorId NoMatchingProvidersFound -ErrorAction Stop
    }
    $records | Where-Object {
        (!$_.LogName -or $_.LogName -eq $FilterHashtable.LogName) -and
        (!$_.TimeCreated -or $_.TimeCreated -ge $FilterHashtable.StartTime) -and
        (!$FilterHashtable.Id -or $FilterHashtable.Id -contains $_.Id) -and
        (!$FilterHashtable.Level -or $FilterHashtable.Level -contains $_.Level) -and
        (!$FilterHashtable.ProviderName -or $FilterHashtable.ProviderName -contains $_.ProviderName)
    } | Select-Object -First $MaxEvents
}
function Get-CimInstance($ClassName) {
    switch($ClassName){
        Win32_OfflineFilesCache {[pscustomobject]@{Enabled=$true;Active=$true}}
        Win32_BIOS {[pscustomobject]@{SMBIOSBIOSVersion='2.0';SerialNumber='EXAMPLE'}}
        Win32_ComputerSystem {[pscustomobject]@{Manufacturer='Demo';Model='Test';PartOfDomain=$false}}
        default {throw 'Unexpected class'}
    }
}
function Get-NetAdapter { [pscustomobject]@{Status='Up';ifIndex=1} }
function Get-DnsClientServerAddress($InterfaceIndex,$AddressFamily){[pscustomobject]@{ServerAddresses=@('192.0.2.1','192.0.2.2')}}
function Resolve-DnsName($Name,$Type,$Server,[switch]$DnsOnly,[switch]$QuickTimeout){
    if($Server -eq '192.0.2.1'){[pscustomobject]@{IPAddress='192.0.2.10'}}else{throw 'Timeout'}
}
function Get-SmbMapping {}
function Get-Service($Name){[pscustomobject]@{Status='Stopped';DisplayName=$Name}}
$wanted='bsod','power','bios','compare','join','spool'
$result=@(foreach($name in 'Pc','Hardware','Active','Joined','Apps'){
    & "$source\Dx$name.ps1" | ConvertFrom-Json
})
function Assert-Reading($id,$state,$pattern){
    $item=$result|Where-Object Id -eq $id
    if($item.Status -ne $state -or $item.Evidence -notmatch $pattern){throw "Failed $id $($item.Status) $($item.Evidence)"}
    "PASS simulated $id"
}
Assert-Reading 'bsod' 'Review' '0x000000EF'
Assert-Reading 'power' 'OK' 'No matching'
Assert-Reading 'bios' 'Info' 'EXAMPLE'
Assert-Reading 'compare' 'Review' 'no A answer'
Assert-Reading 'join' 'Info' 'Workgroup'
Assert-Reading 'spool' 'Review' 'Stopped'

function Get-NetIPAddress($AddressFamily){}
$wanted='policy','offline','power','appcrash','conflict'
$records=@(1..100 | ForEach-Object {
    foreach($id in 41,1000,4199){
        [pscustomobject]@{Id=$id;ProviderName='Unrelated';Level=4}
    }
    [pscustomobject]@{Id=1;ProviderName='Microsoft-Windows-GroupPolicy';Level=4}
})
$records+=@(
    [pscustomobject]@{LogName='System';Id=41;ProviderName='Microsoft-Windows-Kernel-Power';Message='Power fault';Level=2}
    [pscustomobject]@{LogName='System';Id=4199;ProviderName='Tcpip';Message='Conflict';Level=2}
    [pscustomobject]@{LogName='System';Id=2;ProviderName='Microsoft-Windows-GroupPolicy';Message='Policy fault';Level=2}
    [pscustomobject]@{LogName='Microsoft-Windows-OfflineFiles/Operational';Id=3;Level=3}
    [pscustomobject]@{LogName='Application';Id=1002;ProviderName='Application Hang';Properties=@([pscustomobject]@{Value='sample.exe'})}
)
$result=@(foreach($module in 'Pc','Domain','Lan'){& "$source\Dx$module.ps1" | ConvertFrom-Json})
Assert-Reading power Review 'Power fault'
Assert-Reading appcrash Review 'sample.exe'
Assert-Reading policy Review 'Policy fault'
Assert-Reading offline Review 'events: 1'
Assert-Reading conflict Review Conflict

$wanted='disklog'
$records=@(1..100|ForEach-Object {[pscustomobject]@{Id=55;ProviderName='Microsoft-Windows-Kernel-Processor-Power'}})
$records+=[pscustomobject]@{Id=7;ProviderName='disk';Message='bad sector'}
$result=& "$source\DxPc.ps1" | ConvertFrom-Json
Assert-Reading disklog Critical 'bad sector'
$records[-1].Id=157
$result=& "$source\DxPc.ps1" | ConvertFrom-Json
Assert-Reading disklog Info '#157'
$deny=$true
$result=& "$source\DxPc.ps1" | ConvertFrom-Json
Assert-Reading disklog Unknown 'Unauthorized'
$deny=$false

$wanted='maps'
function Get-SmbMapping {
    [pscustomobject]@{LocalPath='';RemotePath='IPC$';Status='Error'}
    [pscustomobject]@{LocalPath='Z:';Status=$mappingState}
}
foreach($mappingState in 'Disconnected','Error','OK'){
    $result=& "$source\DxDomain.ps1" | ConvertFrom-Json
    Assert-Reading maps (@{Disconnected='Info';Error='Review';OK='OK'}[$mappingState]) '^Z:'
}

function Get-CimInstance($ClassName,$Property,$Filter,$ErrorAction,$OperationTimeoutSec){
    if($blocked){throw 'Provider unavailable'}
    if($OperationTimeoutSec -ne 5){throw 'Missing licensing deadline'}
    if($ClassName -ne 'SoftwareLicensingProduct' -or $Property -notcontains 'LicenseStatus' -or
        $Filter -notmatch 'ApplicationID=' -or $Filter -notmatch 'PartialProductKey IS NOT NULL'){throw 'Broad query'}
    [pscustomobject]@{Name='Office Example';LicenseStatus=0}
}
$wanted='office'
$result=& "$source\DxApps.ps1" | ConvertFrom-Json
Assert-Reading office Review 'Office Example'
& {
    $blocked=$true
    function Get-ItemProperty($Path,$ErrorAction){
        if($Path -like '*ClickToRun*'){[pscustomobject]@{ProductReleaseIds='FixtureOffice';VersionToReport='16'}}
    }
    $result=& "$source\DxApps.ps1" | ConvertFrom-Json
    Assert-Reading office Info 'FixtureOffice.*activation unavailable'
}
function Get-PnpDevice {foreach($n in 1..4){[pscustomobject]@{InstanceId="USB\$n";FriendlyName="Device$n"}}}
function Get-PnpDeviceProperty($InstanceId,$KeyName,$ErrorAction){
    if($InstanceId.Count -ne 4){throw 'Not batched'}
    [pscustomobject]@{InstanceId=$InstanceId[2];Data=Get-Date;KeyName='Arrival'}
}
$wanted='usb'
& {
    function pnputil.exe {
        $global:LASTEXITCODE=0
        'Instance ID: PRIVATE'
        '    DEVPKEY_Device_DeviceDesc [String]:'
        '        Fixture'
        '    DEVPKEY_Device_LastArrivalDate [FILETIME]:'
        '        2026-01-01 12:00:00'
        'Instance ID: PRIVATE'
        '    DEVPKEY_Device_LastRemovalDate [FILETIME]:'
        '        2026-02-01 12:00:00'
    }
    $body=(Get-Content "$source\DxHardware.ps1" -Raw).Replace('"$env:SystemRoot\System32\pnputil.exe"','pnputil.exe')
    $result=& ([scriptblock]::Create($body)) | ConvertFrom-Json
    Assert-Reading usb Info 'LastArrivalDate Fixture'
    $utc=[datetime]::new(2026,1,1,12,0,0,[DateTimeKind]::Utc)
    if(!$result.Evidence.StartsWith("$($utc.ToLocalTime()) ")){throw "USB time is not local: $($result.Evidence)"}
    'PASS USB time converted from UTC'
    if($result.Evidence -match 'PRIVATE|LastRemovalDate'){throw 'Raw listing disclosed'}
    function pnputil.exe {throw 'Unsupported command'}
    $result=& ([scriptblock]::Create($body)) | ConvertFrom-Json
    Assert-Reading usb Info Device3
}

. "$source\ServiceActions.ps1"
function Fake-Service($name,$children){
    $svc=[pscustomobject]@{Name=$name;Status='Running';DependentServices=$children}
    $svc | Add-Member ScriptMethod WaitForStatus {if($this.Status -ne 'Running'){throw 'Stopped'}}
    $svc
}
$leaf=Fake-Service Leaf @()
$child=Fake-Service Child @($leaf)
$rootService=Fake-Service Spooler @($child)
$log=New-Object System.Collections.ArrayList
function Get-Service($Name,$ErrorAction){@($rootService,$child,$leaf)|Where-Object Name -eq $Name}
function Stop-Service($InputObject,$ErrorAction){$InputObject.Status='Stopped'}
function Start-Service($InputObject,$ErrorAction){$InputObject.Status='Running';[void]$log.Add($InputObject.Name)}
function Restart-Service($InputObject,$ErrorAction){[void]$log.Add('Restart')}
function Get-Printer {[pscustomobject]@{Name='Mock';Type='Local'}}
function Get-PrintJob($PrinterObject,$ErrorAction){[pscustomobject]@{ID=42}}
function Remove-PrintJob($InputObject,$Confirm,$ErrorAction){throw 'Busy'}
$env:WTK_printer='Mock'
try{Clear-LocalQueue;throw 'Missing queue error'}catch{if($_ -notmatch 'Remaining jobs.*42'){throw}}
if(($log -join ',') -ne 'Restart,Child,Leaf'){throw 'Dependency order'}
'PASS queue failure, restart, verification and remaining jobs'

$log.Clear()
function Start-Service($InputObject,$ErrorAction){
    if($InputObject.Name -eq 'Child'){throw 'Fixture refusal'}
    $InputObject.Status='Running'
    [void]$log.Add($InputObject.Name)
}
function Get-PrintJob($PrinterObject,$ErrorAction){
    [void]$log.Add('Read')
    if($log.Count -eq 1){[pscustomobject]@{ID=43}}
}
try{Clear-LocalQueue;throw 'Missing restoration failure'}
catch{if($_ -notmatch 'Services not restored: Child'){throw}}
if(($log -join ',') -ne 'Read,Restart,Leaf,Read'){throw 'Did not check remaining services and queue'}
'PASS failed service restoration still checks queue and reports failure'

$network=(Get-Content "$source\NetworkActions.ps1" -Raw)
$tokens=$null;$issues=$null
$null=[System.Management.Automation.Language.Parser]::ParseInput($network,[ref]$tokens,[ref]$issues)
if($issues){throw "NetworkActions.ps1 failed to parse: $issues"}
# Exits become errors so one test process can continue. Tracert output is synthetic.
$network=$network.Replace("(Join-Path ([Environment]::SystemDirectory) 'tracert.exe')",'Fake-Tracert').Replace("(Join-Path ([Environment]::SystemDirectory) 'pathping.exe')",'Fake-PathPing').Replace('exit $code','return').Replace('exit 1','return')
if($network -notmatch 'Fake-Tracert' -or $network -match 'tracert\.exe|pathping\.exe'){throw 'Trace was not mocked'}
. ([scriptblock]::Create($network))
function Fake-Tracert {
    $global:LASTEXITCODE=0
    'Tracing route to example.test [203.0.113.9]'
    'over a maximum of 30 hops:'
    '  1    <1 ms    <1 ms    <1 ms  192.168.1.1 '
    '  2     *        *        *     Request timed out.'
    '  3     9 ms     8 ms     9 ms  198.51.100.7 '
    '  4     9 ms     8 ms     9 ms  198.51.100.7 '
    '  5     9 ms     8 ms     9 ms  100.64.0.1 '
    '  6    12 ms    11 ms    12 ms  203.0.113.9 '
    'Trace complete.'
}
$asked=New-Object System.Collections.ArrayList
function Resolve-DnsName($Name,$Type,$Server,[switch]$DnsOnly,[switch]$QuickTimeout,[switch]$NoHostsFile,[switch]$CacheOnly,$ErrorAction){
    if($CacheOnly){return}
    [void]$asked.Add("$Name $Type $Server".Trim())
    switch("$Name $Type"){
        '198.51.100.7 PTR' {return [pscustomobject]@{NameHost='core.example.test'}}
        'core.example.test A' {return [pscustomobject]@{IPAddress='198.51.100.7'}}
        '203.0.113.9 PTR' {return [pscustomobject]@{NameHost='old.example.test'}}
        'old.example.test A' {return [pscustomobject]@{IPAddress='203.0.113.50'}}
        '100.64.0.1 PTR' {Write-Error 'Slow' -ErrorId ERROR_TIMEOUT -ErrorAction Stop}
        '192.168.1.1 PTR' {Write-Error 'Missing' -ErrorId DNS_ERROR_RCODE_NAME_ERROR -ErrorAction Stop}
        'example.test MX' {return [pscustomobject]@{Section='Answer';Type='MX';Name='example.test';TTL=60;Preference=10;NameExchange='mail.example.test'}}
        'example.test TXT' {return [pscustomobject]@{Section='Authority';Type='SOA';Name='example.test'}}
        'broken.test A' {Write-Error 'Failed' -ErrorId RCODE_SERVER_FAILURE -ErrorAction Stop}
        'ns.other.test A' {return [pscustomobject]@{IPAddress='192.0.2.30'}}
        default {Write-Error 'Missing' -ErrorId DNS_ERROR_RCODE_NAME_ERROR -ErrorAction Stop}
    }
}
$env:WTK_host='example.test'
$text=@(Invoke-TraceLookup) -join "`n"
foreach($want in 'Looking up 4 host','Hop 1 .*192\.168\.1\.1 .*private .*no name \(name does not exist\)','Hop 3, 4 .*198\.51\.100\.7 .*public .*core\.example\.test .*confirmed',
    'Hop 5 .*provider internal .*did not reply','Hop 6 .*old\.example\.test .*now points to 203\.0\.113\.50'){
    if($text -notmatch $want){throw "Trace lookup missing '$want' in $text"}
}
if(@($asked -match '^198\.51\.100\.7 PTR').Count -ne 1){throw 'Repeated host looked up twice'}
'PASS trace looks up each different host once'
function Fake-Tracert {$global:LASTEXITCODE=1;'Unable to resolve target system name example.test.'}
if((@(Invoke-TraceLookup) -join ' ') -notmatch 'nothing to look up'){throw 'Empty trace'}
'PASS trace without replies'
function Query($name,$type,$server){$env:WTK_dnsname=$name;$env:WTK_recordtype=$type;$env:WTK_dnsserver=$server;$asked.Clear();@(Invoke-DnsQuery) -join "`n"}
if((Query example.test MX 192.0.2.53) -notmatch '10 mail\.example\.test' -or $asked[0] -ne 'example.test MX 192.0.2.53'){throw 'MX query'}
if((Query example.test TXT '') -notmatch 'No TXT records' -or $asked[0] -ne 'example.test TXT'){throw 'Empty TXT query'}
if((Query missing.test A '') -notmatch 'name does not exist'){throw 'Missing name'}
if((Query broken.test A '192.0.2.53') -notmatch 'Lookup failed: DNS server failed'){throw 'Server failure text'}
if((Query example.test MX 192.0.2.53) -notmatch 'Time:   \d+ ms\n' -or (Query example.test MX '') -notmatch 'Time:   \d+ ms \(a repeat'){throw 'Query time'}
$null=Query 198.51.100.7 A ''
if($asked[0] -ne '198.51.100.7 PTR'){throw 'Address query'}
try{$null=Query 198.51.100.7 MX '';throw 'Accepted MX for an address'}catch{if($_ -notmatch 'has no MX records'){throw}}
'PASS DNS query types, server, empty answers and failures'

function Fake-PathPing {
    $global:LASTEXITCODE=0;$script:pathArgs=$args -join ' '
    '  0  192.168.1.50 ';'  1  192.168.1.1 ';'  2  198.51.100.7 ';'Computing statistics for 3 seconds...'
    '  0                                           192.168.1.50 '
    '                                0/   5 =  0%   |'
    '  1    0ms     0/   5 =  0%     0/   5 =  0%  192.168.1.1 '
    '  2    9ms     1/   5 = 20%     1/   5 = 20%  198.51.100.7 '
}
$env:WTK_pathsamples='5'
$text=@(Invoke-PathPing) -join "`n"
if($pathArgs -ne '-n -q 5 example.test' -or $text -notmatch 'Looking up 2 host' -or $text -notmatch 'Hop 2  .*core\.example\.test' -or $text -match 'Hop 0'){throw "PathPing: $text"}
'PASS PathPing samples, results and lookups'

# Synthetic DNS packets. No name server is contacted.
function Encode-Name($name){$out=@();if($name){foreach($l in $name.Split('.')){$out+=$l.Length;$out+=[Text.Encoding]::ASCII.GetBytes($l)}};$out+0}
function Encode-Record($name,$code,[byte[]]$data){(Encode-Name $name)+0+$code+0+1+0+0+0+60+[int][math]::Floor($data.Length/256)+($data.Length%256)+$data}
function Encode-Reply($packet,$rcode,$answers,$authority,$additional){
    $question=$packet[12..($packet.Length-12)]
    $body=@($packet[0],$packet[1],128,$rcode,0,1,0,$answers.Count,0,$authority.Count,0,$additional.Count)+$question
    foreach($r in @($answers)+@($authority)+@($additional)){if($r){$body+=$r}}
    ,[byte[]]$body
}
$sent=New-Object System.Collections.ArrayList
$blocked=$false
function Send-DnsPacket($address,$packet,$tcp){
    [void]$sent.Add($address)
    if($blocked){throw 'No reply'}
    $wanted=(Read-DnsName $packet 12).Name
    switch($address){
        '198.41.0.4' {throw 'No reply'}
        '192.33.4.12' {return ,(Encode-Reply $packet 0 @() @(,(Encode-Record 'test' 2 (Encode-Name 'ns.test'))) @(,(Encode-Record 'ns.test' 1 @(192,0,2,10))))}
        '192.0.2.10' {
            if($wanted -eq 'gone.test'){return ,(Encode-Reply $packet 3 @() @() @())}
            if($wanted -eq 'loop.test'){return ,(Encode-Reply $packet 0 @() @(,(Encode-Record 'test' 2 (Encode-Name 'ns.test'))) @())}
            return ,(Encode-Reply $packet 0 @() @(,(Encode-Record 'example.test' 2 (Encode-Name 'ns.other.test'))) @())
        }
        '192.0.2.30' {
            if($wanted -eq 'alias.example.test'){return ,(Encode-Reply $packet 0 @(,(Encode-Record $wanted 5 (Encode-Name 'real.example.test'))) @() @())}
            return ,(Encode-Reply $packet 0 @(,(Encode-Record $wanted 15 (@(0,10)+(Encode-Name 'mail.example.test')))) @() @())
        }
    }
}
function Trace($name,$type){$env:WTK_dnsname=$name;$env:WTK_recordtype=$type;$sent.Clear();@(Invoke-DnsTrace) -join "`n"}
$text=Trace example.test MX
if($text -notmatch 'a\.root-servers\.net .* gave no usable reply' -or $text -notmatch 'Next: test is handled by ns\.test' -or $text -notmatch 'example\.test is handled by ns\.other\.test' -or
    $text -notmatch 'MX .*10 mail\.example\.test' -or ($sent -join ',') -ne '198.41.0.4,192.33.4.12,192.0.2.10,192.0.2.30'){throw "DNS trace: $text"}
if((Trace alias.example.test A) -notmatch 'This is an alias\. Trace real\.example\.test'){throw 'Trace alias'}
if((Trace gone.test A) -notmatch 'gone\.test does not exist'){throw 'Trace missing name'}
if((Trace loop.test A) -notmatch 'No A records exist' -or $sent.Count -ne 3){throw 'Trace referral loop'}
$blocked=$true
if((Trace example.test A) -notmatch 'may block direct DNS'){throw 'Blocked trace'}
$blocked=$false
'PASS DNS trace referrals, alias, missing name, loop and blocked network'
if((Get-ReverseName 192.0.2.1) -ne '1.2.0.192.in-addr.arpa' -or (Get-ReverseName '2001:db8::1') -notmatch '^1\.0\.0\..*8\.b\.d\.0\.1\.0\.0\.2\.ip6\.arpa$'){throw 'Reverse names'}
$id=[byte[]](1,2);$good=New-DnsPacket $id 'example.test' 'A'
$reply=Encode-Reply $good 0 @(,(Encode-Record 'example.test' 1 @(192,0,2,1))) @() @()
if((ConvertFrom-DnsPacket $reply $id 'example.test').Records[0].IPAddress -ne '192.0.2.1'){throw 'Valid reply'}
$looped=[byte[]]$reply.Clone();$looped[12]=192;$looped[13]=12
$cases=@(@($reply[0..($reply.Length-3)],'example.test',$id),@($looped,'example.test',$id),@($reply,'other.test',$id),@($reply,'example.test',[byte[]](9,9)),@([byte[]](1,2,128),'example.test',$id))
foreach($case in $cases){
    $accepted=$true
    try{$null=ConvertFrom-DnsPacket ([byte[]]$case[0]) $case[2] $case[1]}catch{$accepted=$false;if($_ -notmatch 'Malformed|Unexpected'){throw}}
    if($accepted){throw 'Accepted a malformed DNS reply'}
}
'PASS malformed, mismatched and looping DNS replies refused'

# A simulated remote PC. No other computer is contacted.
$library=Get-Content "$source\RemoteHealth.ps1" -Raw
$tokens=$null;$issues=$null
$tree=[System.Management.Automation.Language.Parser]::ParseInput($library,[ref]$tokens,[ref]$issues)
if($issues){throw "RemoteHealth.ps1 failed to parse: $issues"}
$own=@($tree.FindAll({$args[0] -is [System.Management.Automation.Language.FunctionDefinitionAst]},$true).Name)
$used=@($tree.FindAll({$args[0] -is [System.Management.Automation.Language.CommandAst]},$true) | ForEach-Object {$_.GetCommandName()} | Where-Object {$_ -and $own -notcontains $_} | Sort-Object -Unique)
$allowed='ConvertTo-Json','ForEach-Object','Get-CimInstance','Get-Date','Group-Object','Invoke-CimMethod','Measure-Object','New-CimSession','New-CimSessionOption','Remove-CimSession','Select-Object','Sort-Object','Where-Object'
$extra=@($used | Where-Object {$allowed -notcontains $_})
$methods=@([regex]::Matches($library,'-MethodName\s+(\S+)') | ForEach-Object {$_.Groups[1].Value} | Sort-Object -Unique)
if($extra -or ($methods -join ',') -ne 'EnumKey'){throw "Remote check uses something new: $extra $methods"}
'PASS remote check uses only read commands'
$library=$library.Replace('exit 1','return').Replace('[Net.Dns]::GetHostAddresses($name)','Resolve-Fake')
if($library -match 'Net\.Dns'){throw 'Name lookup was not mocked'}
. ([scriptblock]::Create($library))
function Resolve-Fake{}
$ports=@(5985,135);$fail=@{};$used=New-Object Collections.ArrayList;$pcName='PC-01';$sick=$false;$broken=$false
function Test-RemotePort($name,$port){$ports -contains $port}
function New-CimSessionOption($Protocol,[switch]$PacketIntegrity,[switch]$PacketPrivacy){if($Protocol){"$Protocol"}elseif($PacketIntegrity -and $PacketPrivacy){'Dcom'}else{throw 'Unprotected session'}}
function New-CimSession($ComputerName,$SessionOption,$OperationTimeoutSec){
    if($OperationTimeoutSec -ne 20){throw 'No time limit'}
    [void]$used.Add($SessionOption)
    if($fail[$SessionOption]){throw $fail[$SessionOption]}
    'session'
}
function Remove-CimSession{}
function Invoke-CimMethod($CimSession,$Namespace,$ClassName,$MethodName,$Arguments){
    if($broken){return [pscustomobject]@{ReturnValue=5}}
    [pscustomobject]@{ReturnValue=if($sick -and $Arguments.sSubKeyName -match 'RebootRequired'){0}else{2}}
}
function Get-CimInstance($ClassName,$Namespace,$CimSession,$Filter){
    if($CimSession -ne 'session'){throw 'Query left the session'}
    if($broken -and $ClassName -ne 'Win32_OperatingSystem'){throw 'Provider unavailable'}
    $now=Get-Date
    switch($ClassName){
        Win32_OperatingSystem {[pscustomobject]@{Caption='Windows 11 Pro';BuildNumber='26200';SystemDrive='C:';LocalDateTime=$(if($sick){$now.AddMinutes(-9)}else{$now});LastBootUpTime=$now.AddDays(-3);FreePhysicalMemory=$(if($sick){500}else{5000});TotalVisibleMemorySize=10000}}
        Win32_ComputerSystem {[pscustomobject]@{Name=$pcName;DNSHostName=$pcName;Manufacturer='Test';Model='One';UserName=''}}
        Win32_LogicalDisk {[pscustomobject]@{DeviceID='C:';Size=100GB;FreeSpace=$(if($sick){4GB}else{40GB})}}
        MSFT_PhysicalDisk {[pscustomobject]@{FriendlyName='SSD';HealthStatus=[uint16]$(if($sick){1}else{0})}}
        Win32_Processor {[pscustomobject]@{LoadPercentage=$(if($sick){97}else{5})}}
        Win32_Service {
            [pscustomobject]@{Name='MapsBroker';DisplayName='Maps';State='Stopped';ExitCode=50}
            [pscustomobject]@{Name='Updater';DisplayName='Updater';State='Stopped';ExitCode=0}
            if($sick){[pscustomobject]@{Name='Spooler';DisplayName='Print Spooler';State='Stopped';ExitCode=0}}
        }
        MSFT_MpComputerStatus {[pscustomobject]@{AMRunningMode='Normal';RealTimeProtectionEnabled=!$sick;AntivirusSignatureAge=1}}
        Win32_QuickFixEngineering {[pscustomobject]@{InstalledOn=$now.AddDays($(if($sick){-90}else{-9}))}}
        Win32_NTLogEvent {
            if(!$sick){return}
            if($Filter -match "'System'"){
                [pscustomobject]@{EventCode=41;SourceName='Microsoft-Windows-Kernel-Power'}
                [pscustomobject]@{EventCode=6008;SourceName='EventLog'}
                [pscustomobject]@{EventCode=1001;SourceName='Microsoft-Windows-WER-SystemErrorReporting'}
            }else{1..3 | ForEach-Object {[pscustomobject]@{SourceName='Application Error';InsertionStrings=@('app.exe')}}}
        }
        Win32_PnPEntity {if($sick){[pscustomobject]@{Name='Camera';ConfigManagerErrorCode=28}}}
    }
}
$env:WTK_target='PC-01.example.test'
function Rows{$used.Clear();@(Invoke-RemoteHealth -Json | ForEach-Object {$_ | ConvertFrom-Json})}
$rows=Rows
if($rows.Count -ne 15 -or !$rows[-1].Done -or @($rows | Where-Object Status -in 'Review','Unknown').Count -or ($used -join ',') -ne 'Wsman'){throw "Healthy remote PC: $($rows | Out-String)"}
$sick=$true;$rows=Rows
$fine=@($rows | Where-Object {$_.Name -and $_.Status -ne 'Review'}).Name -join ','
if($fine -ne 'Computer,Uptime' -or ($rows | Where-Object Name -eq 'Services').Value -notmatch '^Print Spooler' -or ($rows | Where-Object Name -eq 'Crashes and shutdowns').Value -notmatch 'screens: 1 / unexpected shutdowns: 1'){throw "Unhealthy remote PC: $($rows | Out-String)"}
$sick=$false
'PASS remote readings for healthy and unhealthy PCs'
$broken=$true;$rows=Rows;$broken=$false
if(@($rows | Where-Object Status -eq 'Unknown').Count -lt 9 -or ($rows | Where-Object Name -eq 'Restart needed').Status -ne 'Unknown' -or !$rows[-1].Done){throw 'Blocked remote readings'}
$pcName='OTHER';$rows=Rows;$pcName='PC-01'
if($rows[0].Status -ne 'Review' -or $rows[0].Guidance -notmatch 'OTHER answered'){throw 'Wrong PC not noticed'}
'PASS blocked readings and a different PC answering'
$fail['Wsman']='The client cannot connect';$rows=Rows
if(($used -join ',') -ne 'Wsman,Dcom' -or $rows[0].Guidance -notmatch 'WMI'){throw 'No fallback to WMI'}
$fail['Dcom']='Access is denied. (0x80070005)'
if((Rows)[0].Error -notmatch 'WMI: Access denied\. Start the toolkit'){throw 'Access denied text'}
$ports=@()
if((Rows)[0].Error -notmatch 'did not answer' -or $used.Count){throw 'No answer text'}
'PASS remote fallback, access denied and no answer'

# Made-up Windows records. This PC's own logs and programs are not read.
$library=Get-Content "$source\Timeline.ps1" -Raw
$issues=$null
$tree=[Management.Automation.Language.Parser]::ParseInput($library,[ref]$null,[ref]$issues)
if($issues){throw "Timeline.ps1 failed to parse: $issues"}
$own=$tree.FindAll({param($n)$n -is [Management.Automation.Language.FunctionDefinitionAst]},$true).Name
$allowed='Get-WinEvent','Get-ChildItem','Get-ItemProperty','Get-Date','Group-Object','Where-Object','Select-Object','Sort-Object','ForEach-Object','Split-Path','ConvertTo-Json'
$extra=$tree.FindAll({param($n)$n -is [Management.Automation.Language.CommandAst]},$true) | ForEach-Object {$_.GetCommandName()} | Where-Object {$_ -and $_ -notin $own -and $_ -notin $allowed}
if($extra){throw "Timeline uses something new: $extra"}
'PASS timeline uses only read commands'
. ([scriptblock]::Create($library))
$day=(Get-Date).Date.AddDays(-3)
function Event($id,$hours,$values,$xml){
    $e=[pscustomobject]@{Id=$id;TimeCreated=$day.AddHours($hours);Properties=@($values | ForEach-Object {[pscustomobject]@{Value=$_}});Xml=$xml}
    $e | Add-Member ScriptMethod ToXml {$this.Xml} -PassThru
}
function DriverEvent($hours,$device,$inf,$version){Event 400 $hours @() "<Event><EventData><Data Name='DeviceInstanceId'>$device</Data><Data Name='DriverName'>$inf</Data><Data Name='DriverVersion'>$version</Data><Data Name='DriverProvider'>Maker</Data></EventData></Event>"}
$denied=''
function Get-WinEvent($FilterHashtable,$MaxEvents,$LogName,[switch]$Oldest){
    if($LogName){return [pscustomobject]@{TimeCreated=$day.AddDays(-300)}}
    $log=$FilterHashtable.LogName;$ids=@($FilterHashtable.Id)
    if($denied -and $log -like $denied){throw 'Access denied'}
    $all=switch($log){
        System {
            Event 19 1 @('2026-12 Security Update (KB1)')
            Event 19 2 @('9NBLGGH4NNS1-Contoso.App')
            Event 19 3 @('Definitions - KB2267602 (Version 1)');Event 19 4 @('Definitions - KB2267602 (Version 1)')
            Event 20 5 @(-2147009278,'Printer driver');Event 20 5.5 @(2147958018,'Printer driver two')
            Event 7045 6 @('Agent','"C:\Program Files\A\a.exe" --token SECRET','user mode service','auto start','LocalSystem')
            Event 7045 7 @('Updater 1.2','C:\u\u.exe /key SECRET','','','');Event 7045 8 @('Updater 1.3','C:\u\u.exe','','','')
            Event 1074 9 @('C:\W\x.exe (PC)','PC','Planned','0x0','restart','','PC\alex');Event 1074 9.01 @('C:\W\x.exe (PC)','PC','Planned','0x0','restart','','PC\alex')
            Event 41 10 @(0);Event 6008 10.01 @('x');Event 1001 10.02 @('0x0000009f (0x3)','dump')
        }
        Application {
            Event 1033 11 @('Editor','2.0','1033','0','Maker');Event 1033 11.1 @('Editor part','2.0','1033','0','Maker')
            Event 1033 11.2 @('Broken','1.0','1033','1603','Maker');Event 1034 11.3 @('Old tool','1.0','1033','3010','Maker')
            Event 1000 -900 @('known.exe','','','k.dll');Event 1000 12 @('known.exe','','','k.dll')
            Event 1000 13 @('fresh.exe','','','gfx.dll');Event 1000 14 @('fresh.exe','','','gfx.dll')
        }
        default {
            DriverEvent 15 'PCI\GPU' 'oem1.inf' '1.0';DriverEvent 15.1 'PCI\GPU' 'oem2.inf' '2.0'
            DriverEvent 16 'USB\STICK' 'disk.inf' '10.0'
        }
    }
    $found=@($all | Where-Object {$_.Id -in $ids -and $_.TimeCreated -ge $FilterHashtable.StartTime})
    if(!$found){Write-Error 'None' -ErrorId NoMatchingEventsFound -ErrorAction Stop}
    $found
}
function Get-ChildItem($Path){
    if($Path -like '*WOW6432Node*'){'Editor','Editor part','Day only','Ancient' | ForEach-Object {[pscustomobject]@{PSPath=$_}}}
}
function Get-ItemProperty($LiteralPath){
    $stamp=$day.ToString('yyyyMMdd')
    switch($LiteralPath){
        'Editor' {[pscustomobject]@{DisplayName='Editor';DisplayVersion='2.0';Publisher='Maker';InstallDate=$stamp;SystemComponent=$null}}
        'Editor part' {[pscustomobject]@{DisplayName='Editor part';DisplayVersion='2.0';Publisher='Maker';InstallDate=$stamp;SystemComponent=1}}
        'Day only' {[pscustomobject]@{DisplayName='Day only';DisplayVersion='';Publisher='Maker';InstallDate=$stamp;SystemComponent=$null}}
        'Ancient' {[pscustomobject]@{DisplayName='Ancient';DisplayVersion='1';Publisher='Maker';InstallDate='20010101';SystemComponent=$null}}
        default {if($LiteralPath -like '*PCI\GPU'){[pscustomobject]@{FriendlyName='';DeviceDesc='@oem2.inf,%gpu%;Fast GPU'}}}
    }
}
$env:WTK_timelinedays='14'
$rows=@(Invoke-Timeline -Json | ForEach-Object {$_ | ConvertFrom-Json})
if(!$rows[-1].Done -or @($rows | Where-Object Missing)){throw "Timeline did not finish: $($rows | Out-String)"}
$expected=@('Update: 2026-12 Security Update (KB1)','Update: Failed: Printer driver','Update: Failed: Printer driver two','Driver: Fast GPU',
    'Program: Installed: Editor','Program: Install failed: Broken','Program: Removed: Old tool','Program: Installed or updated: Day only',
    'Service: New service: Agent','Service: New service: Updater 1.2','Restart: Restart requested',
    'Crash: Windows started after an unexpected shutdown','Crash: Blue screen','Crash: known.exe crashed','Crash: fresh.exe crashed (2 times)')
$main=@($rows | Where-Object {$_.Kind -and !$_.Routine} | ForEach-Object {"$($_.Kind): $($_.Title)"})
if(Compare-Object $expected $main){throw "Timeline items: $(Compare-Object $expected $main | Out-String)"}
$quiet=@($rows | Where-Object Routine).Title -join '|'
if($quiet -ne 'Contoso.App|Definitions - KB2267602 (Version 1) (2 times)|Device using disk.inf|Installed: Editor part|New service: Updater 1.3'){throw "Routine items: $quiet"}
'PASS timeline items and routine items'
function Detail($title){($rows | Where-Object Title -eq $title).Detail}
if(($rows | ConvertTo-Json) -match 'SECRET'){throw 'Service arguments leaked'}
if((Detail 'Failed: Printer driver') -notmatch '0x80073D02$' -or (Detail 'Failed: Printer driver two') -notmatch '0x80073D02$' -or (Detail 'Fast GPU') -notmatch '^Driver 2\.0 ' -or
    (Detail 'known.exe crashed') -match 'First crash' -or (Detail 'fresh.exe crashed (2 times)') -notmatch 'First crash.*gfx\.dll' -or
    (Detail 'Installed or updated: Day only') -ne 'Maker' -or (Detail 'Blue screen') -ne 'Stop code 0x0000009f'){throw "Timeline details: $($rows | Out-String)"}
'PASS timeline details hide service arguments'
$denied='System';$rows=@(Invoke-Timeline -Json | ForEach-Object {$_ | ConvertFrom-Json});$denied=''
if((@($rows | Where-Object Missing).Missing -join ',') -ne 'Updates,Services,Restarts,Crashes' -or !($rows | Where-Object Title -eq 'Fast GPU') -or !$rows[-1].Done){throw 'Blocked log handling'}
$text=Invoke-Timeline | Out-String
if($text -notmatch 'Fast GPU' -or $text -match 'Contoso' -or $text -notmatch '15 shown\. 5 routine'){throw "Timeline text: $text"}
'PASS timeline keeps other results when a log is blocked'
