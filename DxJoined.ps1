$pc=Get-CimInstance Win32_ComputerSystem
$domain=$pc.Domain
function Joined {if(!$pc.PartOfDomain){throw 'Not domain joined'}}
Probe 'shares' 'Mapped drive read access' 'A failed directory listing can indicate permissions or connectivity. No file was created or changed.' 'Mapped network drives' {
    $bad=0
    $lines=@(foreach($m in Get-SmbMapping | Where-Object LocalPath | Select-Object -First 12){
        try{$null=Get-ChildItem -LiteralPath ($m.LocalPath+'\') -ErrorAction Stop | Select-Object -First 1;"$($m.LocalPath) - directory readable"}
        catch{$bad++;"$($m.LocalPath) - $($_.Exception.GetType().Name)"}
    })
    if(!$lines){Detail 'No mapped drives to test.'}else{ReviewIf ($bad -gt 0) ($lines -join '; ')}
}
if(!$pc.PartOfDomain){Probe 'join' 'Domain membership' 'Run on a domain-joined PC for domain checks.' 'Advanced System Properties' {Detail 'Workgroup PC. Directory and controller tests skipped.'};return}
Probe 'dc' 'Domain controller discovery' 'Verify corporate DNS, VPN and site connectivity.' 'Find domain controller' {
    Native 'nltest.exe' @("/dsgetdc:$domain")
}
Probe 'srv' 'Domain DNS service records' 'If directory records cannot be resolved, verify DNS suffix and domain DNS servers.' 'DNS lookup' {
    try{$records=Resolve-DnsName -Name "_ldap._tcp.dc._msdcs.$domain" -Type SRV -DnsOnly -QuickTimeout | Where-Object NameTarget}
    catch{Result Review 'No SRV response from the current resolver.';return}
    if(!$records){Result Review 'No controller records returned.'}else{Result OK ($records.NameTarget -join ', ')}
}
Probe 'trust' 'Machine secure channel' 'Check time and DNS before considering a trust repair. No repair is attempted.' 'Check domain trust' {
    if($pc.DomainRole -ge 4){Detail 'This workstation test is skipped on domain controllers.';return}
    $valid=Test-ComputerSecureChannel
    ReviewIf (!$valid) "Secure channel verified: $valid"
}
Probe 'sysvol' 'SYSVOL and NETLOGON' 'Check corporate network access and share permissions. A failure does not by itself prove an ACL problem.' 'Group Policy results' {
    $bad=0
    $data=foreach($share in 'SYSVOL','NETLOGON'){
        try{$null=Get-ChildItem -LiteralPath "\\$domain\$share" -ErrorAction Stop | Select-Object -First 1;"$share readable"}
        catch{$bad++;"$share unavailable: $($_.Exception.GetType().Name)"}
    }
    ReviewIf ($bad -gt 0) ($data -join '; ')
}
Probe 'clock' 'Domain clock offset' 'Offsets over 60 seconds warrant investigation. Check the time source and Windows Time status.' 'Time server status' {
    $dc=[DirectoryServices.ActiveDirectory.Domain]::GetComputerDomain().FindDomainController().Name
    $lines=& "$env:SystemRoot\System32\w32tm.exe" /stripchart "/computer:$dc" /samples:3 /dataonly
    $offsets=@(foreach($line in $lines){if($line -match '([+-]\d+[.,]\d+)s'){[math]::Abs([double]::Parse(($Matches[1] -replace ',','.'),[Globalization.CultureInfo]::InvariantCulture))}})
    if(!$offsets){Result Unknown 'Clock comparison unavailable.'}
    else{ReviewIf (($offsets|Measure-Object -Maximum).Maximum -gt 60) "$dc / absolute offsets in seconds: $($offsets -join ', ')"}
}
Probe 'ou' 'Computer directory location' 'Verify the parent container against the intended policy scope.' 'Group Policy results' {
    $search=[adsisearcher]'(objectClass=computer)'
    $search.Filter='(&(objectClass=computer)(sAMAccountName='+[Environment]::MachineName+'$))'
    $entry=$search.FindOne()
    Detail $entry.Properties.distinguishedname[0]
}
Probe 'account' 'Signed-in domain account' 'Check account expiration with the directory administrator. This reads the current identity only.' 'Current user and SID' {
    if([Environment]::UserDomainName -eq [Environment]::MachineName){Detail 'Local account. Domain user query skipped.';return}
    Add-Type -AssemblyName System.DirectoryServices.AccountManagement
    $person=[DirectoryServices.AccountManagement.UserPrincipal]::Current
    $expires=$person.AccountExpirationDate
    $locked=$person.IsAccountLockedOut()
    $pw=$person.LastPasswordSet
    $entry=$person.GetUnderlyingObject()
    $entry.RefreshCache(@('msDS-UserPasswordExpiryTimeComputed'))
    $raw=$entry.Properties['msDS-UserPasswordExpiryTimeComputed'].Value
    $pwEnd=if($raw -and $raw -lt [long]::MaxValue){[datetime]::FromFileTime([long]$raw)}else{'never or unavailable'}
    ReviewIf ($locked -or !$person.Enabled -or ($expires -and $expires -lt (Get-Date).AddDays(14)) -or ($pwEnd -is [datetime] -and $pwEnd -lt (Get-Date).AddDays(14))) "Enabled: $($person.Enabled) / locked: $locked / account expiry: $expires / password set: $pw / password expiry: $pwEnd"
}
