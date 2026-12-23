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
function Get-WinEvent($FilterHashtable,$MaxEvents) {
    if($FilterHashtable.Id -contains 1001){
        [pscustomobject]@{Id=1001;TimeCreated=Get-Date;Message='STOP 0x000000EF';ProviderName='Example'}
    }
}
function Get-CimInstance($ClassName) {
    switch($ClassName){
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
