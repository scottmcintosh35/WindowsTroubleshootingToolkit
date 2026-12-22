$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$WarningPreference = 'SilentlyContinue'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$rows = [Collections.Generic.List[object]]::new()
function Add-ItemRow($section, $name, $value) {
    if ([string]::IsNullOrWhiteSpace([string]$value)) { $value = 'Unavailable' }
    $rows.Add([pscustomobject]@{ Section = $section; Name = $name; Value = ([string]$value).Trim() })
}
function Read-Class($class, $ns = 'root\cimv2') {
    try { Get-CimInstance -ClassName $class -Namespace $ns -OperationTimeoutSec 5 } catch {}
}
function Decode-Display($bytes) {
    if ($bytes) { return ([Text.Encoding]::ASCII.GetString([byte[]]$bytes)).Trim([char]0).Trim() }
}
function Detail($items) { ($items | Where-Object { ![string]::IsNullOrWhiteSpace($_) }) -join '  /  ' }

$pc = Read-Class Win32_ComputerSystem
$bios = Read-Class Win32_BIOS
$os = Read-Class Win32_OperatingSystem
Add-ItemRow Overview 'Make and model' (Detail @($pc.Manufacturer, $pc.Model))
Add-ItemRow Overview 'Service tag / serial' $bios.SerialNumber
Add-ItemRow Overview 'Console user' $pc.UserName
if ($pc) {
    $join = if ($pc.PartOfDomain) { 'Domain' } else { 'Workgroup' }
    Add-ItemRow Overview $join $pc.Domain
} else { Add-ItemRow Overview 'Domain / workgroup' $null }
if ($os) { Add-ItemRow Overview 'Windows edition' (Detail @($os.Caption, $os.OSArchitecture)) }
$released = if ($bios.ReleaseDate) { $bios.ReleaseDate.ToString('yyyy-MM-dd') }
Add-ItemRow Hardware 'BIOS' (Detail @($bios.Manufacturer, $bios.SMBIOSBIOSVersion, $released))
$board = Read-Class Win32_BaseBoard
Add-ItemRow Hardware 'Motherboard' (Detail @($board.Manufacturer, $board.Product))
$cpus = @(Read-Class Win32_Processor)
foreach ($c in $cpus) {
    Add-ItemRow Hardware 'Processor' ('{0}  /  {1} cores  /  {2} logical' -f $c.Name, $c.NumberOfCores, $c.NumberOfLogicalProcessors)
}
if (!$cpus.Count) { Add-ItemRow Hardware 'Processor' $null }
$ram = @(Read-Class Win32_PhysicalMemory)
foreach ($r in $ram) {
    $speed = if ($r.ConfiguredClockSpeed) { '{0} MT/s' -f $r.ConfiguredClockSpeed }
    Add-ItemRow Hardware ('RAM ' + $r.DeviceLocator) (Detail @(('{0:0.##} GiB' -f ($r.Capacity / 1GB)), $r.Manufacturer, $r.PartNumber, $speed))
}
if (!$ram.Count) { Add-ItemRow Hardware 'RAM modules' $null }
$disks = @(Read-Class MSFT_PhysicalDisk 'root\Microsoft\Windows\Storage')
if (!$disks.Count) { $disks = @(Read-Class Win32_DiskDrive) }
foreach ($d in $disks) {
    $media = switch ([string]$d.MediaType) { '3' {'HDD'} '4' {'SSD'} '5' {'SCM'} default {'Type unknown'} }
    $model = if ($d.FriendlyName) { $d.FriendlyName } else { $d.Model }
    $bus = switch ([string]$d.BusType) { '17' {'NVMe'} '11' {'SATA'} '7' {'USB'} '10' {'SAS'} '8' {'RAID'} }
    Add-ItemRow Hardware 'Physical disk' (Detail @($model, $media, $bus, ('{0:0.#} GiB' -f ($d.Size / 1GB)), $d.SerialNumber))
}
if (!$disks.Count) { Add-ItemRow Hardware 'Physical disk' $null }
$video = @(Read-Class Win32_VideoController)
foreach ($gpu in $video) { Add-ItemRow Hardware 'Graphics' (Detail @($gpu.Name, $gpu.DriverVersion)) }
if (!$video.Count) { Add-ItemRow Hardware 'Graphics' $null }
$monitors = @(Read-Class WmiMonitorID 'root\wmi' | Where-Object Active)
foreach ($m in $monitors) {
    Add-ItemRow Hardware 'Monitor' (Detail @((Decode-Display $m.ManufacturerName), (Decode-Display $m.UserFriendlyName), (Decode-Display $m.SerialNumberID)))
}
if (!$monitors.Count) { Add-ItemRow Hardware 'Monitor' $null }
try {
    $t = Get-Tpm
    $state = if (!$t.TpmPresent) { 'Not detected' } elseif ($t.TpmReady) { 'Ready' } else { 'Present, not ready' }
    $chip = Read-Class Win32_Tpm 'root\cimv2\Security\MicrosoftTpm'
    Add-ItemRow Overview 'TPM' (Detail @($state, $chip.SpecVersion, $t.ManufacturerIdTxt))
} catch { Add-ItemRow Overview 'TPM' 'Unavailable (check administrator access)' }
try {
    $secure = Confirm-SecureBootUEFI
    if ($null -eq $secure) { throw 'Unknown' }
    $state = if ($secure) { 'Enabled' } else { 'Disabled' }
    Add-ItemRow Overview 'Secure Boot' $state
} catch { Add-ItemRow Overview 'Secure Boot' 'Unavailable (check administrator access or UEFI support)' }
ConvertTo-Json -InputObject $rows.ToArray() -Compress -Depth 3
