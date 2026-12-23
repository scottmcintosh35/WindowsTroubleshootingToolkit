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
    if($result.Evidence -match 'PRIVATE|LastRemovalDate'){throw 'Raw listing disclosed'}
    function pnputil.exe {throw 'Unsupported command'}
    $result=& ([scriptblock]::Create($body)) | ConvertFrom-Json
    Assert-Reading usb Info Device3
}
