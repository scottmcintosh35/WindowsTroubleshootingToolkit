Probe 'certs' 'Certificate expiration' 'Check which apps use the certificate and plan renewal. An expired unused certificate may be harmless.' 'Certificate Manager (Current User)' {
    $items=@(Get-ChildItem Cert:\LocalMachine\My,Cert:\CurrentUser\My | Where-Object NotAfter -lt (Get-Date).AddDays(30))
    if($items.Count){Result Review (($items|Sort-Object NotAfter|Select-Object -First 12|ForEach-Object {"$($_.Subject) - $($_.NotAfter)"}) -join '; ')}
    else{Result OK 'No personal certificate expires within 30 days.'}
}
Probe 'policy' 'Group Policy processing errors' 'Match the event to the user or computer policy and check DNS and controller access.' 'Group Policy results' {
    EventSummary @(Events System $null 'Microsoft-Windows-GroupPolicy' -levels 1,2,3)
}
Probe 'gplast' 'Last successful policy processing' 'Compare the timestamps with the last policy change. Check gpresult for effective policy.' 'Group Policy results' {
    $ev=@(Events 'Microsoft-Windows-GroupPolicy/Operational' (8000..8007) '' 90 200)
    $pc=$ev|Where-Object {($_.Id % 2) -eq 0}|Select-Object -First 1
    $user=$ev|Where-Object {($_.Id % 2) -eq 1}|Select-Object -First 1
    if(!$pc -and !$user){Result Unknown 'No successful policy completions found in 90 days.';return}
    Detail "Computer: $($pc.TimeCreated) / User: $($user.TimeCreated) (latest available events)"
}
Probe 'identity' 'Domain session and authentication' 'The interactive user can differ from an elevated account. A cached logon does not prove controller access.' 'Current user and SID' {
    $pc=Get-CimInstance Win32_ComputerSystem
    $who=[Security.Principal.WindowsIdentity]::GetCurrent()
    Detail "Joined: $($pc.PartOfDomain) / domain or workgroup: $($pc.Domain) / process identity: $($who.Name) / authenticated: $($who.IsAuthenticated) / logon server: $env:LOGONSERVER"
}
Probe 'kerberos' 'Kerberos ticket summary' 'Check the ticket expiration time and clock before troubleshooting authentication.' 'Time server status' {
    Native 'klist.exe' @()
}
Probe 'offline' 'Offline Files synchronization' 'Open Sync Center to review conflicts before working on shared files.' 'Folder Options' {
    $cache=Get-CimInstance Win32_OfflineFilesCache
    $errors=@(Events 'Microsoft-Windows-OfflineFiles/Operational' $null -levels 1,2,3)
    ReviewIf ($errors.Count -gt 0) "Enabled: $($cache.Enabled) / active: $($cache.Active) / recent warning or error events: $($errors.Count)"
}
Probe 'maps' 'Mapped drive status' 'Compare the mappings in the affected user session. Enable domain checks to verify access.' 'Mapped network drives' {
    $maps=@(Get-SmbMapping | Where-Object LocalPath)
    if(!$maps){Detail 'No mappings in this session.';return}
    $state=if($maps | Where-Object Status -notin 'OK','Disconnected'){'Review'}elseif($maps.Status -contains 'Disconnected'){'Info'}else{'OK'}
    Result $state (($maps|ForEach-Object {"$($_.LocalPath) $($_.RemotePath) - $($_.Status)"}) -join '; ')
}
