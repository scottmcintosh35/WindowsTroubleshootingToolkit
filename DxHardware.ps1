Probe 'ram' 'Memory slots and capacity' 'Check the model manual before ordering modules. Firmware can report inaccurate limits.' 'System Information' {
    $array=@(Get-CimInstance Win32_PhysicalMemoryArray)
    $slots=($array|Measure-Object MemoryDevices -Sum).Sum
    $limit=($array|ForEach-Object {if($_.MaxCapacityEx){$_.MaxCapacityEx}else{$_.MaxCapacity}}|Measure-Object -Sum).Sum
    $modules=@(Get-CimInstance Win32_PhysicalMemory)
    if(!$modules){Result Unknown 'No memory modules reported.';return}
    $cap=if($limit -gt 0){"$([math]::Round($limit/1MB,1)) GiB"}else{'unknown'}
    Detail "$($modules.Count) of $slots slots. Firmware maximum: $cap. $(($modules|ForEach-Object {"$($_.DeviceLocator): $([math]::Round($_.Capacity/1GB,1)) GiB, $($_.ConfiguredClockSpeed) MHz"}) -join '; ')"
}
Probe 'storage' 'SSD wear and NVMe health' 'Check manufacturer diagnostics when wear is high or the drive reports a warning. Back up before servicing.' 'Drive reliability counters' {
    $warn=$false
    $rows=@(foreach($d in Get-PhysicalDisk){
        $s=$d|Get-StorageReliabilityCounter -ErrorAction SilentlyContinue
        $life='wear unavailable'
        if($null -ne $s.Wear -and $s.Wear -ge 0 -and $s.Wear -le 100){
            $life="estimated life $(100-$s.Wear)%"
            if($s.Wear -ge 90){$warn=$true}
        }
        if($d.HealthStatus -in 'Warning','Unhealthy'){$warn=$true}
        "$($d.FriendlyName) / $($d.BusType) / $($d.MediaType): $($d.HealthStatus), $life"
    })
    if($warn){Result Review ($rows -join '; ')}else{Detail ($rows -join '; ')}
}
Probe 'bios' 'BIOS and service tag' 'Use the manufacturer support site to verify applicable firmware. Avoid sharing serial numbers in public tickets.' 'Dell service tag / BIOS serial' {
    $b=Get-CimInstance Win32_BIOS
    $c=Get-CimInstance Win32_ComputerSystem
    Detail "$($c.Manufacturer) $($c.Model) - $($b.SMBIOSBIOSVersion) - $($b.ReleaseDate) - serial $($b.SerialNumber)"
}
Probe 'tpm' 'Trusted Platform Module' 'Review TPM status with IT before firmware or encryption changes. Never clear it as a diagnostic step.' 'System Information' {
    $t=Get-Tpm
    if($null -eq $t.TpmReady){Result Unknown 'TPM state unavailable.';return}
    ReviewIf (!$t.TpmReady) "Present: $($t.TpmPresent). Ready: $($t.TpmReady). Enabled: $($t.TpmEnabled)."
}
Probe 'secure' 'Secure Boot' 'Check the expected boot policy for this PC. Legacy firmware may not support this query.' 'System Information' {
    $state=Confirm-SecureBootUEFI
    ReviewIf (!$state) "Secure Boot enabled: $state"
}
Probe 'throttle' 'Processor speed limits' 'Firmware limits can reflect power policy or heat. Inspect temperatures and power source before blaming cooling.' 'Hardware temperatures' {
    EventSummary @(Events System 37 'Microsoft-Windows-Kernel-Processor-Power')
}
Probe 'gpu' 'Graphics and display drivers' 'Compare the driver version with the manufacturer support page.' 'DirectX Diagnostics' {
    $g=Get-CimInstance Win32_VideoController
    Detail (($g|ForEach-Object {"$($_.Name) / driver $($_.DriverVersion) / $($_.CurrentHorizontalResolution) x $($_.CurrentVerticalResolution)"}) -join '; ')
}
# Read only display names and timestamps. Never include the raw device listing.
function Read-UsbHistory {
    $rows=& "$env:SystemRoot\System32\pnputil.exe" /enum-devices /bus USB /properties
    if($LASTEXITCODE -ne 0){return}
    $device=$null
    for($i=0;$i -lt $rows.Count-1;$i++){
        if($rows[$i] -match '^\S'){$device=$null;continue}
        if($rows[$i] -notmatch '^\s+DEVPKEY_Device_(DeviceDesc|FriendlyName|LastArrivalDate|LastRemovalDate)\s+\['){continue}
        $key=$Matches[1]
        if($rows[$i+1] -notmatch '^\s{8,}\S'){continue}
        $value=$rows[$i+1].Trim()
        if($key -eq 'DeviceDesc' -or $key -eq 'FriendlyName'){$device=$value;continue}
        $stamp=[datetime]::MinValue
        if($device -and [datetime]::TryParse($value,[ref]$stamp) -and $stamp.Year -gt 1601){
            # PnPUtil prints FILETIME values in UTC. Technicians compare them with local reports.
            $local=[datetime]::SpecifyKind($stamp,[DateTimeKind]::Utc).ToLocalTime()
            [pscustomobject]@{When=$local;What=$key;Device=$device}
        }
    }
}
Probe 'usb' 'USB connection history' 'Compare timestamps with the reported disconnect. Older devices may not retain these properties.' 'Connected USB devices' {
    try{$history=@(Read-UsbHistory)}catch{$history=@()}
    if(!$history.Count){
        $list=@(Get-PnpDevice | Where-Object InstanceId -like 'USB\*' | Select-Object -First 40)
        if(!$list.Count){Result Info 'No recorded USB devices.';return}
        $names=@{}
        foreach($d in $list){$names[$d.InstanceId]=$d.FriendlyName}
        $props=Get-PnpDeviceProperty -InstanceId $list.InstanceId -KeyName DEVPKEY_Device_LastArrivalDate,DEVPKEY_Device_LastRemovalDate -ErrorAction SilentlyContinue
        $history=@(foreach($item in $props){
            if($item.Data -is [datetime]){
                [pscustomobject]@{When=$item.Data;What=$item.KeyName;Device=$names[$item.InstanceId]}
            }
        })
    }
    Detail (($history|Sort-Object When -Descending|Select-Object -First 12|ForEach-Object {"$($_.When) $($_.What -replace 'DEVPKEY_Device_Last','') $($_.Device)"}) -join [Environment]::NewLine)
}
Probe 'monitor' 'Monitor identifiers' 'Verify that the expected displays are detected. Some docks hide the serial number.' 'Device Manager' {
    $m=Get-CimInstance -Namespace root\wmi -ClassName WmiMonitorID
    Detail (($m|ForEach-Object {"$(-join [char[]]($_.UserFriendlyName|Where-Object {$_})) / serial $(-join [char[]]($_.SerialNumberID|Where-Object {$_}))"}) -join '; ')
}
Probe 'battery' 'Battery and AC power' 'Compare cycle counts and capacity trend with the battery report. Desktop power supply telemetry often requires vendor tools.' 'Battery report' {
    $b=Get-CimInstance Win32_Battery
    $cy=Get-CimInstance -Namespace root\wmi BatteryCycleCount -ErrorAction SilentlyContinue
    $status=Get-CimInstance -Namespace root\wmi BatteryStatus -ErrorAction SilentlyContinue
    $psu=Get-CimInstance CIM_PowerSupply -ErrorAction SilentlyContinue
    if(!$b -and !$psu){Detail 'No battery or power supply telemetry reported.';return}
    $cycles=if($null -ne $cy.CycleCount){$cy.CycleCount -join ', '}else{'unavailable'}
    $ac=if($null -ne $status.PowerOnline){$status.PowerOnline -join ', '}else{'unknown'}
    Detail "Charge: $($b.EstimatedChargeRemaining)% / cycles: $cycles / AC: $ac / supply: $($psu.Status)"
}
