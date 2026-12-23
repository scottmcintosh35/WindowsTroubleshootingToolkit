# Windows PowerShell 5.1. Only the read-only Office and USB diagnostic probes run.
param([ValidateRange(1,10)][int]$Runs=3)
$ErrorActionPreference='Stop'
$source=Split-Path $PSScriptRoot
. "$source\DxCommon.ps1"
foreach($run in 1..$Runs){
    foreach($part in 'Apps','Hardware'){
        $wanted=if($part -eq 'Apps'){'office'}else{'usb'}
        $watch=[Diagnostics.Stopwatch]::StartNew()
        $result=& "$source\Dx$part.ps1" | ConvertFrom-Json
        $watch.Stop()
        if(@($result).Count -ne 1 -or $result.Id -ne $wanted){throw "Unexpected result for $wanted"}
        $detail=if($result.Status -eq 'Unknown'){'Unavailable'}
            elseif($wanted -eq 'office'){
                if($result.Evidence -match 'activation unavailable'){'Installation only'}else{'License status returned'}
            }elseif($result.Evidence -match 'No recorded USB devices'){'No devices'}else{'Device timestamps returned'}
        [pscustomobject]@{Run=$run;Probe=$wanted;Milliseconds=$watch.ElapsedMilliseconds;Status=$result.Status;Coverage=$detail}
    }
}
