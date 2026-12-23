$ErrorActionPreference='Stop'
$WarningPreference=$ProgressPreference=$InformationPreference='SilentlyContinue'
[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
$wanted=$env:WTT_TESTS -split ','
function Result($status,$evidence) {
    [pscustomobject]@{Status=$status;Evidence=("$evidence").Trim()}
}
function ReviewIf($condition,$detail) {
    if($condition){Result Review $detail}else{Result OK $detail}
}
function Detail($value) {
    if([string]::IsNullOrWhiteSpace("$value")){Result Unknown 'No supported data was returned.'}
    else{Result Info $value}
}
function Probe($id,$label,$advice,$tool,[scriptblock]$body) {
    if($wanted -notcontains '*' -and $wanted -notcontains $id){return}
    try {
        $r=& $body
        if($null -eq $r -or $r -is [array] -or !$r.Status){throw 'No single measurement'}
    } catch {
        $r=Result Unknown ("Unavailable - "+$_.Exception.GetType().Name+". Check permissions and Windows feature support.")
    }
    $text="$($r.Evidence)".Trim()
    if($text.Length -gt 2400){$text=$text.Substring(0,2400)+' ...'}
    [pscustomobject]@{Id=$id;Name=$label;Status=$r.Status;Evidence=$text;Next=$advice;Tool=$tool} | ConvertTo-Json -Compress
}
function Events($log,$ids,$provider='',$days=14,$max=80,$levels=$null,$pattern='') {
    $filter=@{LogName=$log;StartTime=(Get-Date).AddDays(-$days)}
    if($ids){$filter.Id=$ids}
    if($levels){$filter.Level=$levels}
    try{
        # Let Windows filter registered providers before reading the log.
        if($provider){
            $filter.ProviderName=$provider
            try{
                Get-WinEvent -FilterHashtable $filter -MaxEvents $max
                return
            }catch{
                if($_.FullyQualifiedErrorId -notmatch '^(NoMatchingProvidersFound|NoMatchingLogsFoundForProvider|LogsAndProvidersDontOverlap)(,|$)'){throw}
                # Mixed or unregistered providers can still have historical records.
                $filter.Remove('ProviderName')
            }
        }
        if($pattern -or $provider){
            Get-WinEvent -FilterHashtable $filter | Where-Object {
                if($pattern){$_.ProviderName -match $pattern}else{$provider -contains $_.ProviderName}
            } | Select-Object -First $max
        }else{Get-WinEvent -FilterHashtable $filter -MaxEvents $max}
    }
    catch{if($_.FullyQualifiedErrorId -notlike 'NoMatchingEventsFound*'){throw}}
}
function EventSummary($events,$level='Review') {
    $list=@($events | Where-Object {$_})
    if(!$list.Count){Result OK 'No matching events in the last 14 days.';return}
    $lines=$list | Select-Object -First 4 | ForEach-Object {
        $msg=("$($_.Message)" -replace '\s+',' ').Trim()
        '{0:g}  {1}  #{2}  {3}' -f $_.TimeCreated,$_.ProviderName,$_.Id,$msg.Substring(0,[Math]::Min(280,$msg.Length))
    }
    Result $level ("$($list.Count) recent events (up to 80)."+[Environment]::NewLine+($lines -join [Environment]::NewLine))
}
function Svc($name) {
    $s=Get-Service -Name $name
    ReviewIf ($s.Status -ne 'Running') "$($s.DisplayName) - $($s.Status)"
}
function Native($exe,[string[]]$params) {
    $p=Join-Path ([Environment]::SystemDirectory) $exe
    $data=& $p @params 2>&1 | Out-String -Width 240
    if($LASTEXITCODE -ne 0){Result Review "Exit $LASTEXITCODE - $data"}else{Detail $data}
}
