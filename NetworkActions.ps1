# Read-only DNS queries. Names, servers and types arrive in WTK_ environment variables.
function Get-DnsReason($issue) {
    switch -Regex ($issue.FullyQualifiedErrorId) {
        'RCODE_NAME_ERROR' {return 'name does not exist'}
        '^(ERROR_TIMEOUT|WSAETIMEDOUT)' {return 'DNS server did not reply'}
        'RCODE_REFUSED' {return 'DNS server refused the query'}
        'RCODE_SERVER_FAILURE' {return 'DNS server failed'}
    }
    return $issue.Exception.Message
}

function Format-DnsRecord($record) {
    $value=switch([string]$record.Type){
        'A' {$record.IPAddress}
        'AAAA' {$record.IPAddress}
        'MX' {"$($record.Preference) $($record.NameExchange)"}
        'TXT' {$record.Strings -join ''}
        'SRV' {"$($record.NameTarget) port $($record.Port) (priority $($record.Priority), weight $($record.Weight))"}
        'SOA' {"$($record.PrimaryServer) contact $($record.NameAdministrator) serial $($record.SerialNumber)"}
        default {$record.NameHost}
    }
    '{0,-6} {1}  ->  {2}   (TTL {3}s)' -f $record.Type,$record.Name,$value,$record.TTL
}

function Invoke-DnsQuery {
    $name=$env:WTK_dnsname
    $type=$env:WTK_recordtype
    $address=$null
    if([Net.IPAddress]::TryParse($name,[ref]$address) -and $type -ne 'PTR'){
        if($type -notin 'A','AAAA'){throw "An IP address has no $type records. Enter a name or choose PTR."}
        $type='PTR'
        'An IP address was entered, so its name (PTR) is looked up.'
    }
    $query=@{Name=$name;Type=$type;DnsOnly=$true;NoHostsFile=$true;ErrorAction='Stop'}
    if($env:WTK_dnsserver){$query.Server=$env:WTK_dnsserver}
    "Name:   $name"
    "Type:   $type"
    "Server: $(if($env:WTK_dnsserver){$env:WTK_dnsserver}else{'default for this PC'})"
    # Load the DNS cmdlet first so its startup is not counted. CacheOnly sends nothing.
    try{$null=Resolve-DnsName -Name localhost -Type A -CacheOnly -ErrorAction Stop}catch{}
    $watch=[Diagnostics.Stopwatch]::StartNew()
    try{$records=@(Resolve-DnsName @query)}
    catch{"Lookup failed: $(Get-DnsReason $_).";exit 1}
    "Time:   $($watch.ElapsedMilliseconds) ms$(if(!$env:WTK_dnsserver){' (a repeat can come from this PC''s DNS cache)'})"
    ''
    $answers=@($records | Where-Object Section -eq 'Answer')
    if(!$answers.Count){"No $type records were returned for $name.";return}
    foreach($record in $answers){Format-DnsRecord $record}
}

function Get-AddressScope([Net.IPAddress]$address) {
    $b=$address.GetAddressBytes()
    if($b.Count -eq 4){
        if($b[0] -eq 10 -or ($b[0] -eq 172 -and $b[1] -ge 16 -and $b[1] -le 31) -or ($b[0] -eq 192 -and $b[1] -eq 168)){return 'private'}
        if($b[0] -eq 100 -and $b[1] -ge 64 -and $b[1] -le 127){return 'provider internal'}
        if($b[0] -eq 127){return 'this PC'}
        if($b[0] -eq 169 -and $b[1] -eq 254){return 'link-local'}
    }else{
        if([Net.IPAddress]::IPv6Loopback.Equals($address)){return 'this PC'}
        if($address.IsIPv6LinkLocal){return 'link-local'}
        if(($b[0] -band 254) -eq 252){return 'private'}
    }
    'public'
}

function Get-HostLookup($address) {
    try{$names=@(Resolve-DnsName -Name $address -Type PTR -DnsOnly -QuickTimeout -ErrorAction Stop | Where-Object NameHost | Select-Object -ExpandProperty NameHost -Unique)}
    catch{return "no name ($(Get-DnsReason $_))"}
    if(!$names.Count){return 'no name (none returned)'}
    # A name can be out of date, so check that it still leads back to the same address.
    $type=if($address -match ':'){'AAAA'}else{'A'}
    try{$found=@(Resolve-DnsName -Name $names[0] -Type $type -DnsOnly -QuickTimeout -ErrorAction Stop | Where-Object IPAddress | Select-Object -ExpandProperty IPAddress)}
    catch{$found=@()}
    $check=if($found -contains $address){'confirmed'}elseif($found.Count){"name now points to $($found -join ', ')"}else{'name has no matching address record'}
    "$($names -join ', ')   [$check]"
}

# Adds the address on one tracert or pathping line to the list of hosts found.
function Add-Hop($hops,$line) {
    if($line -notmatch '^\s*(\d+)\s+(.+)$'){return}
    $hop=$Matches[1]
    if($hop -eq '0'){return}
    foreach($word in $Matches[2] -split '\s+'){
        $address=$null
        if($word -match '[.:]' -and [Net.IPAddress]::TryParse($word,[ref]$address)){
            if(!$hops.Contains($word)){$hops.Add($word,$hop)}
            elseif(($hops[$word] -split ', ') -notcontains $hop){$hops[$word]+=", $hop"}
            return
        }
    }
}

function Show-HopLookups($hops) {
    if(!$hops.Count){'No hosts replied, so there is nothing to look up.';return}
    ''
    "Looking up $($hops.Count) host(s) found on the route"
    foreach($item in $hops.GetEnumerator()){
        'Hop {0,-5} {1,-16} {2,-18} {3}' -f $item.Value,$item.Key,(Get-AddressScope $item.Key),(Get-HostLookup $item.Key)
    }
}

function Invoke-TraceLookup {
    $hops=[ordered]@{}
    # Trace by address first. Waiting on names for every reply makes tracert much slower.
    & (Join-Path ([Environment]::SystemDirectory) 'tracert.exe') -d $env:WTK_host | ForEach-Object {$_;Add-Hop $hops $_}
    $code=$LASTEXITCODE
    Show-HopLookups $hops
    exit $code
}

function Invoke-PathPing {
    $hops=[ordered]@{}
    $samples=[int]$env:WTK_pathsamples
    "Sending $samples probes to each host after the route is found. Allow about $([math]::Ceiling($samples*0.25)) seconds per host."
    & (Join-Path ([Environment]::SystemDirectory) 'pathping.exe') -n -q $samples $env:WTK_host | ForEach-Object {$_;Add-Hop $hops $_}
    $code=$LASTEXITCODE
    if($hops.Count){
        ''
        'Reading the results: loss that starts at one hop and continues to the last one points to a real problem.'
        'Loss at a middle hop only usually means that router ignores probes.'
    }
    Show-HopLookups $hops
    exit $code
}

# A small DNS client for tracing. Windows' own cmdlet rejects some referrals from name servers.
function Read-DnsNumber($bytes,$at,$size) {
    if($at -lt 0 -or $at+$size -gt $bytes.Length){throw 'Malformed DNS reply.'}
    $number=[long]0
    for($i=0;$i -lt $size;$i++){$number=$number*256+$bytes[$at+$i]}
    $number
}

function Read-DnsText($bytes,$at,$size) {
    if($at+$size -gt $bytes.Length){throw 'Malformed DNS reply.'}
    [Text.Encoding]::ASCII.GetString($bytes,$at,$size) -replace '[^\x20-\x7e]','?'
}

function Read-DnsName($bytes,$at) {
    $labels=@();$next=-1;$jumps=0
    while($size=Read-DnsNumber $bytes $at 1){
        if(($size -band 192) -eq 192){
            if($next -lt 0){$next=$at+2}
            if(++$jumps -gt 20){throw 'Malformed DNS reply.'}
            $at=(Read-DnsNumber $bytes $at 2) -band 16383
            continue
        }
        if($size -gt 63 -or $labels.Count -gt 127){throw 'Malformed DNS reply.'}
        $labels+=Read-DnsText $bytes ($at+1) $size
        $at+=$size+1
    }
    if($next -lt 0){$next=$at+1}
    [pscustomobject]@{Name=($labels -join '.');Next=$next}
}

$dnsCodes=@{A=1;NS=2;CNAME=5;SOA=6;PTR=12;MX=15;TXT=16;AAAA=28;SRV=33}
function New-DnsPacket($id,$name,$type) {
    $packet=New-Object Collections.Generic.List[byte]
    # No recursion requested, one question and one EDNS record that allows 1232 byte replies.
    $packet.AddRange([byte[]]($id[0],$id[1],0,0,0,1,0,0,0,0,0,1))
    foreach($label in $name.Split('.')){
        $packet.Add([byte]$label.Length)
        $packet.AddRange([Text.Encoding]::ASCII.GetBytes($label))
    }
    $packet.AddRange([byte[]](0,0,$dnsCodes[$type],0,1,0,0,41,4,208,0,0,0,0,0,0))
    ,$packet.ToArray()
}

function ConvertFrom-DnsPacket($bytes,$id,$name) {
    if((Read-DnsNumber $bytes 0 1) -ne $id[0] -or (Read-DnsNumber $bytes 1 1) -ne $id[1] -or !($bytes[2] -band 128)){throw 'Unexpected DNS reply.'}
    $question=Read-DnsName $bytes 12
    if((Read-DnsNumber $bytes 4 2) -ne 1 -or $question.Name -ne $name){throw 'Unexpected DNS reply.'}
    $at=$question.Next+4
    $records=@(foreach($section in 'Answer','Authority','Additional'){
        $total=Read-DnsNumber $bytes @{Answer=6;Authority=8;Additional=10}[$section] 2
        for($n=0;$n -lt $total;$n++){
            $owner=Read-DnsName $bytes $at
            $at=$owner.Next
            $code=Read-DnsNumber $bytes $at 2
            $size=Read-DnsNumber $bytes ($at+8) 2
            $r=[ordered]@{Section=$section;Name=$owner.Name;Type="TYPE$code";TTL=(Read-DnsNumber $bytes ($at+4) 4);NameHost='';IPAddress=''}
            foreach($known in $dnsCodes.GetEnumerator()){if($known.Value -eq $code){$r.Type=$known.Key}}
            $at+=10
            if($at+$size -gt $bytes.Length){throw 'Malformed DNS reply.'}
            switch($r.Type){
                {$_ -in 'NS','CNAME','PTR'} {$r.NameHost=(Read-DnsName $bytes $at).Name}
                {($_ -eq 'A' -and $size -eq 4) -or ($_ -eq 'AAAA' -and $size -eq 16)} {
                    $r.IPAddress=[Net.IPAddress]::new([byte[]]$bytes[$at..($at+$size-1)]).ToString()
                }
                'MX' {$r.Preference=Read-DnsNumber $bytes $at 2;$r.NameExchange=(Read-DnsName $bytes ($at+2)).Name}
                'SRV' {
                    $r.Priority=Read-DnsNumber $bytes $at 2;$r.Weight=Read-DnsNumber $bytes ($at+2) 2
                    $r.Port=Read-DnsNumber $bytes ($at+4) 2;$r.NameTarget=(Read-DnsName $bytes ($at+6)).Name
                }
                'SOA' {
                    $primary=Read-DnsName $bytes $at;$contact=Read-DnsName $bytes $primary.Next
                    $r.PrimaryServer=$primary.Name;$r.NameAdministrator=$contact.Name;$r.SerialNumber=Read-DnsNumber $bytes $contact.Next 4
                }
                'TXT' {
                    $r.Strings=@(for($i=$at;$i -lt $at+$size;){$length=Read-DnsNumber $bytes $i 1;Read-DnsText $bytes ($i+1) $length;$i+=$length+1})
                }
            }
            $at+=$size
            if($code -ne 41){[pscustomobject]$r}
        }
    })
    [pscustomobject]@{Code=$bytes[3] -band 15;Truncated=[bool]($bytes[2] -band 2);Records=$records}
}

function Send-DnsPacket($address,[byte[]]$packet,$tcp) {
    $ip=[Net.IPAddress]::Parse($address)
    if(!$tcp){
        $client=[Net.Sockets.UdpClient]::new($ip.AddressFamily)
        try{
            $client.Client.ReceiveTimeout=2500
            $client.Connect($ip,53)
            [void]$client.Send($packet,$packet.Length)
            $from=[Net.IPEndPoint]::new([Net.IPAddress]::Any,0)
            return ,$client.Receive([ref]$from)
        }finally{$client.Close()}
    }
    $client=[Net.Sockets.TcpClient]::new($ip.AddressFamily)
    try{
        if(!$client.ConnectAsync($ip,53).Wait(3000)){throw 'No reply.'}
        $stream=$client.GetStream();$stream.ReadTimeout=3000
        $stream.Write([byte[]]([math]::Floor($packet.Length/256),($packet.Length%256)),0,2)
        $stream.Write($packet,0,$packet.Length)
        $reader=[IO.BinaryReader]::new($stream)
        $size=$reader.ReadByte()*256+$reader.ReadByte()
        return ,$reader.ReadBytes($size)
    }finally{$client.Close()}
}

function Get-DnsReply($address,$name,$type) {
    $id=[byte[]]::new(2)
    $random=[Security.Cryptography.RandomNumberGenerator]::Create()
    try{$random.GetBytes($id)}finally{$random.Dispose()}
    $packet=New-DnsPacket $id $name $type
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $bytes=Send-DnsPacket $address $packet $false
    $time=$watch.ElapsedMilliseconds
    $reply=ConvertFrom-DnsPacket $bytes $id $name
    if($reply.Truncated){
        $watch.Restart()
        $bytes=Send-DnsPacket $address $packet $true
        $time+=$watch.ElapsedMilliseconds
        $reply=ConvertFrom-DnsPacket $bytes $id $name
    }
    $reply | Add-Member Milliseconds $time -PassThru
}

function Get-ReverseName([Net.IPAddress]$address) {
    $b=$address.GetAddressBytes()
    if($b.Count -eq 4){return "$($b[3]).$($b[2]).$($b[1]).$($b[0]).in-addr.arpa"}
    $digits=(($b | ForEach-Object {$_.ToString('x2')}) -join '').ToCharArray()
    [array]::Reverse($digits)
    ($digits -join '.')+'.ip6.arpa'
}

function Invoke-DnsTrace {
    $name=$env:WTK_dnsname.TrimEnd('.')
    $type=$env:WTK_recordtype
    $address=$null
    if([Net.IPAddress]::TryParse($name,[ref]$address)){
        if($type -notin 'A','AAAA','PTR'){throw "An IP address has no $type records. Enter a name or choose PTR."}
        $type='PTR';$name=Get-ReverseName $address
    }
    "Tracing $type records for $name from the root servers. This PC's DNS settings and cache are not used for the answer."
    $zone=''
    $servers=@(foreach($root in @('a','198.41.0.4'),@('c','192.33.4.12'),@('f','192.5.5.241'),@('k','193.0.14.129'),@('l','199.7.83.42')){
        [pscustomobject]@{Name="$($root[0]).root-servers.net";Address=$root[1]}
    })
    for($step=1;$step -le 15;$step++){
        ''
        "$step. $(if($zone){$zone}else{'Root servers'})"
        $reply=$null
        foreach($server in $servers | Select-Object -First 4){
            try{$reply=Get-DnsReply $server.Address $name $type}
            catch{"   $($server.Name) ($($server.Address)) gave no usable reply";continue}
            "   $($server.Name) ($($server.Address)) replied in $($reply.Milliseconds) ms"
            if($reply.Code -in 0,3){break}
            "   It returned DNS error $($reply.Code)$(@{2=' (server failure)';5=' (refused)'}[[int]$reply.Code])";$reply=$null
        }
        if(!$reply){
            ''
            "Trace stopped. No usable reply from the servers for $(if($zone){$zone}else{'the root'})."
            if(!$zone){'This network may block direct DNS queries (port 53). Advanced DNS lookup still works with the servers it allows.'}
            exit 1
        }
        $answers=@($reply.Records | Where-Object {$_.Section -eq 'Answer' -and $_.Type -in $type,'CNAME'})
        if(!$zone -and $answers.Count){'   Root servers do not answer for names directly, so something on this network is intercepting DNS.'}
        if($answers.Count){
            ''
            'Answer'
            foreach($record in $answers){Format-DnsRecord $record}
            if($type -ne 'CNAME' -and $answers.Type -notcontains $type){"This is an alias. Trace $($answers[-1].NameHost) to follow it."}
            return
        }
        if($reply.Code -eq 3){'';"$name does not exist.";exit 1}
        # Accept only a referral that moves closer to the requested name.
        $next=@($reply.Records | Where-Object {
            $_.Section -eq 'Authority' -and $_.Type -eq 'NS' -and $_.Name.Length -gt $zone.Length -and
            ($_.Name -eq $name -or $name.EndsWith('.'+$_.Name,[StringComparison]::OrdinalIgnoreCase))
        })
        if(!$next.Count){'';"No $type records exist for $name.";return}
        $zone=$next[0].Name
        $names=@($next | Where-Object Name -eq $zone | Select-Object -ExpandProperty NameHost -Unique)
        "   Next: $zone is handled by $(($names | Select-Object -First 3) -join ', ')$(if($names.Count -gt 3){" and $($names.Count-3) more"})"
        $servers=@(foreach($server_name in $names){
            $glue=$reply.Records | Where-Object {$_.Section -eq 'Additional' -and $_.Type -eq 'A' -and $_.Name -eq $server_name} | Select-Object -First 1
            if($glue){[pscustomobject]@{Name=$server_name;Address=$glue.IPAddress}}
        })
        if(!$servers.Count){
            $servers=@(foreach($server_name in $names | Select-Object -First 4){
                try{$found=Resolve-DnsName -Name $server_name -Type A -DnsOnly -QuickTimeout -ErrorAction Stop | Where-Object IPAddress | Select-Object -First 1}catch{$found=$null}
                if($found){[pscustomobject]@{Name=$server_name;Address=$found.IPAddress}}
            })
        }
    }
    'Trace stopped after 15 steps.'
    exit 1
}
