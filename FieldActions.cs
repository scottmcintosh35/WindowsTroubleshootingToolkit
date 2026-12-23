using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;

namespace WindowsTroubleshootingToolkit;

internal record Recipe(bool Admin,bool Confirm,string Script);
internal static class FieldActions
{
    internal static readonly Dictionary<string,Recipe> Items=new(StringComparer.Ordinal)
    {
        ["toolkit:guided-repair"] = new(true, true, """
            throw 'This sequence requires the native command planner.'
            """),
        ["toolkit:update-reset"] = new(true, true, """
            $root=[Environment]::GetFolderPath('Windows')
            $cache=Join-Path $root 'SoftwareDistribution'
            if((Get-Item -LiteralPath $cache -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Redirected cache. Aborting.'}
            if(Get-Process -Name TiWorker,MoUsoCoreWorker -ErrorAction SilentlyContinue){throw 'Servicing may be active. Try later.'}
            $running=@(Get-Service -Name wuauserv,BITS | Where-Object Status -eq Running)
            try {
             foreach($svc in $running){Stop-Service -InputObject $svc}
             if(Get-Service -Name wuauserv,BITS | Where-Object Status -ne Stopped){throw 'Services are still active.'}
             $name='SoftwareDistribution.WTT-'+(Get-Date -Format yyyyMMdd-HHmmss)
             Rename-Item -LiteralPath $cache -NewName $name
             "Backup: $root\$name"
            } finally {
             foreach($svc in $running){Start-Service -InputObject $svc -ErrorAction Continue}
            }
            """),
        ["toolkit:store-reset"] = new(false, true, """
            Start-Process -FilePath (Join-Path ([Environment]::SystemDirectory) 'wsreset.exe')
            """),
        ["toolkit:explorer-restart"] = new(false, true, """
            $explorer=Join-Path ([Environment]::GetFolderPath('Windows')) 'explorer.exe'
            $session=(Get-Process -Id $PID).SessionId
            Get-Process -Name explorer | Where-Object {$_.SessionId -eq $session -and $_.Path -eq $explorer} | Stop-Process
            Start-Sleep -Seconds 2
            if(!(Get-Process -Name explorer -ErrorAction SilentlyContinue | Where-Object SessionId -eq $session)){Start-Process -FilePath $explorer}
            """),
        ["toolkit:icons-refresh"] = new(false, true, """
            Start-Process -FilePath (Join-Path ([Environment]::SystemDirectory) 'ie4uinit.exe') -ArgumentList '-ClearIconCache' -Wait
            Start-Process -FilePath (Join-Path ([Environment]::SystemDirectory) 'ie4uinit.exe') -ArgumentList '-show'
            """),
        ["toolkit:search-index"] = new(false, true, """
            Start-Process -FilePath (Join-Path ([Environment]::SystemDirectory) 'control.exe') -ArgumentList '/name Microsoft.IndexingOptions'
            """),
        ["toolkit:installer-repair"] = new(true, true, """
            foreach($folder in 'System32','SysWOW64'){
             $exe=Join-Path ([Environment]::GetFolderPath('Windows')) "$folder\msiexec.exe"
             if(Test-Path -LiteralPath $exe){
             $p=Start-Process -FilePath $exe -ArgumentList '/regserver' -Wait -PassThru
             if($p.ExitCode -ne 0){throw "Registration returned $($p.ExitCode)"}
             "$folder registration requested"
             }
            }
            """),
        ["toolkit:license-state"] = new(false, false, """
            Get-CimInstance SoftwareLicensingProduct -Filter "ApplicationID='55c92734-d682-4d71-983e-d6ec3f16059f'" | Where-Object PartialProductKey | Select-Object Name,Description,LicenseStatus | Format-List
            """),
        ["toolkit:restore-new"] = new(true, true, """
            Checkpoint-Computer -Description 'Toolkit maintenance' -RestorePointType MODIFY_SETTINGS
            Get-ComputerRestorePoint | Sort-Object SequenceNumber -Descending | Select-Object -First 1 | Format-List
            """),
        ["toolkit:restore-show"] = new(true, false, """
            Get-ComputerRestorePoint | Sort-Object SequenceNumber -Descending | Format-Table SequenceNumber,CreationTime,Description -AutoSize
            """),
        ["toolkit:update-check"] = new(false, true, """
            $session=New-Object -ComObject Microsoft.Update.Session
            $r=$session.CreateUpdateSearcher().Search('IsInstalled=0 and IsHidden=0')
            "Search result $($r.ResultCode), $($r.Updates.Count) pending"
            $r.Updates | Select-Object Title,IsDownloaded | Format-List
            """),
        ["toolkit:service-cycle {service}"] = new(true, true, """
            $name=$env:WTK_service
            if($name -notin 'WSearch','Audiosrv','Spooler','BITS','wuauserv'){throw 'Choose WSearch, Audiosrv, Spooler, BITS or wuauserv.'}
            $svc=Get-Service -Name $name
            if($svc.Status -ne 'Running'){throw 'The selected service is not running.'}
            Restart-Service -InputObject $svc -PassThru | Format-Table Name,Status
            """),
        ["toolkit:subnet {address} {prefix}"] = new(false, false, """
            $ip=[ipaddress]::Parse($env:WTK_address)
            if($ip.AddressFamily -ne 'InterNetwork' -or $ip.ToString() -ne $env:WTK_address){throw 'Enter dotted decimal IPv4.'}
            $n=[int]$env:WTK_prefix
            if($n -lt 0 -or $n -gt 32){throw 'Prefix must be 0 to 32.'}
            function Format-Address([long]$v){(@(24,16,8,0) | ForEach-Object {($v -shr $_) -band 255}) -join '.'}
            [long]$value=0
            foreach($b in $ip.GetAddressBytes()){$value=$value*256+$b}
            [long]$block=[math]::Pow(2,32-$n)
            $start=$value-($value%$block)
            $last=$start+$block-1
            "Network: $(Format-Address $start)/$n"
            "Mask: $(Format-Address (4294967296-$block))"
            if($n -lt 31){"Broadcast: $(Format-Address $last)";$start++;$last--}
            "Usable: $(Format-Address $start) - $(Format-Address $last) ($($last-$start+1))"
            """),
        ["toolkit:ip-save {adapter} {profile}"] = new(false, true, """
            $nic=@(Get-NetAdapter | Where-Object Name -eq $env:WTK_adapter)
            if($nic.Count -ne 1){throw 'Choose one local adapter.'}
            if($env:WTK_profile -notmatch '^[a-zA-Z0-9_-]{1,40}$'){throw 'Use letters, digits, dash or underscore.'}
            $i=$nic[0].ifIndex
            $r=[ordered]@{Name=$nic[0].Name;Dhcp=[string](Get-NetIPInterface -AddressFamily IPv4 -InterfaceIndex $i).Dhcp;Addresses=@(Get-NetIPAddress -AddressFamily IPv4 -InterfaceIndex $i | Select-Object IPAddress,PrefixLength);Gateway=@((Get-NetIPConfiguration -InterfaceIndex $i).IPv4DefaultGateway.NextHop);DNS=@((Get-DnsClientServerAddress -AddressFamily IPv4 -InterfaceIndex $i).ServerAddresses)}
            $dir=[Environment]::GetFolderPath('MyDocuments')
            if(!$dir){throw 'Documents unavailable.'}
            $file=Join-Path $dir ("IP-"+$env:WTK_profile+"-"+(Get-Date -Format yyyyMMdd-HHmmss)+".json")
            $r | ConvertTo-Json -Depth 4 | Out-File -LiteralPath $file -Encoding utf8 -NoClobber
            "Saved $file"
            """),
        ["toolkit:ip-view"] = new(false, false, """
            $dir=[Environment]::GetFolderPath('MyDocuments')
            if(!$dir){throw 'Documents unavailable.'}
            Get-ChildItem -LiteralPath $dir -Filter 'IP-*.json' -File | Where-Object {$_.Name -match '^IP-[a-zA-Z0-9_-]{1,40}-\d{8}-\d{6}\.json$' -and $_.Length -lt 65536 -and !($_.Attributes -band [IO.FileAttributes]::ReparsePoint)} | Sort-Object LastWriteTime -Descending | Select-Object -First 20 | ForEach-Object {$_.Name;Get-Content -LiteralPath $_.FullName -Encoding utf8}
            """),
        ["toolkit:lease"] = new(false, false, """
            Get-CimInstance Win32_NetworkAdapterConfiguration -Filter 'IPEnabled=True' | Format-List Description,DHCPEnabled,DHCPServer,DHCPLeaseObtained,DHCPLeaseExpires,IPAddress
            """),
        ["toolkit:wifi-live"] = new(false, false, """
            1..20 | ForEach-Object {Get-Date; & (Join-Path ([Environment]::SystemDirectory) 'netsh.exe') wlan show interfaces; if($LASTEXITCODE){throw 'Wireless details unavailable.'}; Start-Sleep -Seconds 3}
            """),
        ["toolkit:net-stats"] = new(false, false, """
            Get-NetAdapterStatistics | Format-List Name,ReceivedBytes,SentBytes,ReceivedPacketErrors,OutboundPacketErrors,ReceivedDiscardedPackets,OutboundDiscardedPackets
            """),
        ["toolkit:web-test {host}"] = new(false, true, """
            Resolve-DnsName -Name $env:WTK_host -DnsOnly | Select-Object Name,IPAddress
            Test-NetConnection -ComputerName $env:WTK_host -Port 443 -InformationLevel Detailed | Format-List
            """),
        ["toolkit:dns-compare {host}"] = new(false, true, """
            $servers=Get-NetAdapter | Where-Object Status -eq Up | ForEach-Object {(Get-DnsClientServerAddress -InterfaceIndex $_.ifIndex -AddressFamily IPv4).ServerAddresses} | Sort-Object -Unique
            if(!$servers){throw 'No connected IPv4 resolvers.'}
            foreach($s in $servers){
             $watch=[Diagnostics.Stopwatch]::StartNew()
             try{$r=Resolve-DnsName -Name $env:WTK_host -Server $s -Type A -DnsOnly -QuickTimeout
             "$s   $($watch.ElapsedMilliseconds) ms   $($r.IPAddress -join ', ')"}
             catch{"$s   $($_.Exception.Message)"}
            }
            """),
        ["toolkit:loss-test {host}"] = new(false, true, """
            & (Join-Path ([Environment]::SystemDirectory) 'ping.exe') -n 20 -w 1500 $env:WTK_host
            exit $LASTEXITCODE
            """),
        ["toolkit:net-export"] = new(false, true, """
            $dir=[Environment]::GetFolderPath('MyDocuments')
            if(!$dir){throw 'Documents unavailable.'}
            $file=Join-Path $dir ("Network-"+(Get-Date -Format yyyyMMdd-HHmmss)+".txt")
            & {Get-NetIPConfiguration -Detailed | Format-List *;Get-DnsClientServerAddress | Format-List;Get-NetRoute | Format-Table -AutoSize} | Out-File -LiteralPath $file -Encoding utf8 -Width 260 -NoClobber
            "Saved $file"
            """),
        ["toolkit:vpn-info"] = new(false, false, """
            Get-VpnConnection | Format-Table Name,TunnelType,ConnectionStatus,SplitTunneling -AutoSize
            Get-VpnConnection -AllUserConnection | Format-Table Name,TunnelType,ConnectionStatus,SplitTunneling -AutoSize
            """),
        ["toolkit:nic-driver"] = new(false, false, """
            Get-CimInstance Win32_PnPSignedDriver -Filter "DeviceClass='NET'" | Format-Table DeviceName,DriverProviderName,DriverVersion,DriverDate -AutoSize | Out-String -Width 240
            """),
        ["toolkit:local-state"] = new(false, false, """
            Get-CimInstance Win32_UserAccount -Filter 'LocalAccount=True' | Select-Object Name,Disabled,Lockout,PasswordExpires | Format-Table -AutoSize
            """),
        ["toolkit:expiry"] = new(true, false, """
            Get-LocalUser | Select-Object Name,Enabled,LastLogon,PasswordLastSet,PasswordExpires | Format-Table -AutoSize
            """),
        ["toolkit:users-panel"] = new(false, true, """
            Start-Process 'ms-settings:otherusers'
            """),
        ["toolkit:maps"] = new(false, false, """
            Get-SmbMapping | Format-Table LocalPath,RemotePath,Status -AutoSize
            """),
        ["toolkit:map-manage"] = new(false, true, """
            Start-Process -FilePath (Join-Path ([Environment]::GetFolderPath('Windows')) 'explorer.exe') -ArgumentList 'shell:MyComputerFolder'
            """),
        ["toolkit:printer-admin"] = new(false, true, """
            Start-Process 'ms-settings:printers'
            """),
        ["toolkit:printer-default {printer}"] = new(false, true, """
            $p=@(Get-CimInstance Win32_Printer | Where-Object Name -eq $env:WTK_printer)
            if($p.Count -ne 1){throw 'Select exactly one installed printer.'}
            $r=Invoke-CimMethod -InputObject $p[0] -MethodName SetDefaultPrinter
            if($r.ReturnValue -ne 0){throw "Windows error $($r.ReturnValue)"}
            "Default printer requested: $($p[0].Name)"
            """),
        ["toolkit:apps-find {app}"] = new(false, false, """
            $keys='HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*','HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*','HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*'
            foreach($k in $keys){Get-ItemProperty -Path $k -ErrorAction SilentlyContinue | Where-Object {$_.DisplayName -and $_.DisplayName.IndexOf($env:WTK_app,[StringComparison]::OrdinalIgnoreCase) -ge 0} | Select-Object DisplayName,DisplayVersion,Publisher | Format-List}
            """),
        ["toolkit:startup-panel"] = new(false, true, """
            Start-Process 'ms-settings:startupapps'
            """),
        ["toolkit:service-tag"] = new(false, false, """
            Get-CimInstance Win32_ComputerSystem | Format-List Manufacturer,Model
            Get-CimInstance Win32_BIOS | Format-List SerialNumber
            """),
        ["toolkit:bitlocker-state"] = new(true, false, """
            Get-BitLockerVolume | Select-Object MountPoint,VolumeStatus,EncryptionPercentage,ProtectionStatus,LockStatus | Format-Table -AutoSize
            """),
        ["toolkit:office-manage"] = new(false, true, """
            Start-Process -FilePath (Join-Path ([Environment]::SystemDirectory) 'control.exe') -ArgumentList 'appwiz.cpl'
            """),
        ["toolkit:recent-errors"] = new(false, false, """
            $r=Get-WinEvent -FilterHashtable @{LogName='System','Application';Level=1,2,3;StartTime=(Get-Date).AddDays(-1)} -MaxEvents 40 -ErrorAction SilentlyContinue
            if(!$r){'No matching events available. Check access in Event Viewer.'}
            $r | Format-List TimeCreated,LevelDisplayName,ProviderName,Id,Message
            """),
        ["toolkit:usb-info"] = new(false, false, """
            Get-PnpDevice -PresentOnly | Where-Object InstanceId -like 'USB\*' | Sort-Object FriendlyName | Format-Table FriendlyName,Class,Status -AutoSize
            """),
        ["toolkit:ticket-summary"] = new(false, false, """
            $pc=Get-CimInstance Win32_ComputerSystem
            $os=Get-CimInstance Win32_OperatingSystem
            "PC: $($pc.Name)   Model: $($pc.Manufacturer) $($pc.Model)"
            "OS: $($os.Caption)   Build: $($os.BuildNumber)"
            "RAM: $([math]::Round($pc.TotalPhysicalMemory/1GB,1)) GiB   Last boot: $($os.LastBootUpTime)"
            Get-CimInstance Win32_LogicalDisk -Filter 'DriveType=3' | ForEach-Object {"$($_.DeviceID) $([math]::Round($_.FreeSpace/1GB,1)) GiB free"}
            """),
        ["toolkit:top-cpu"] = new(false, false, """
            $cores=[Environment]::ProcessorCount
            Get-CimInstance Win32_PerfFormattedData_PerfProc_Process | Where-Object IDProcess -gt 0 | Sort-Object PercentProcessorTime -Descending | Select-Object -First 15 Name,IDProcess,@{n='CPU %';e={[math]::Round($_.PercentProcessorTime/$cores,1)}} | Format-Table -AutoSize
            """),
        ["toolkit:top-ram"] = new(false, false, """
            Get-Process | Sort-Object WorkingSet64 -Descending | Select-Object -First 15 Name,Id,@{n='Working MiB';e={[math]::Round($_.WorkingSet64/1MB,1)}} | Format-Table -AutoSize
            """),
        ["toolkit:top-io"] = new(false, false, """
            Get-CimInstance Win32_PerfFormattedData_PerfProc_Process | Where-Object IDProcess -gt 0 | Sort-Object IODataBytesPersec -Descending | Select-Object -First 15 Name,IDProcess,IOReadBytesPersec,IOWriteBytesPersec | Format-Table -AutoSize
            """),
        ["toolkit:net-rate"] = new(false, false, """
            Get-CimInstance Win32_PerfFormattedData_Tcpip_NetworkInterface | Select-Object Name,@{n='Rx KiB/s';e={[math]::Round($_.BytesReceivedPersec/1KB,1)}},@{n='Tx KiB/s';e={[math]::Round($_.BytesSentPersec/1KB,1)}},@{n='Link %';e={if($_.CurrentBandwidth){[math]::Round(800.0*$_.BytesTotalPersec/$_.CurrentBandwidth,1)}}} | Format-Table -AutoSize | Out-String -Width 240
            """),
        ["toolkit:boot-times"] = new(true, false, """
            Get-WinEvent -FilterHashtable @{LogName='Microsoft-Windows-Diagnostics-Performance/Operational';Id=100} -MaxEvents 10 | ForEach-Object {
             $xml=[xml]$_.ToXml()
             $ms=($xml.Event.EventData.Data | Where-Object Name -eq BootTime).'#text'
             if($ms){"$($_.TimeCreated)  $([math]::Round([double]$ms/1000,1)) seconds"}
            }
            """),
        ["toolkit:startup-cost"] = new(true, false, """
            Get-WinEvent -FilterHashtable @{LogName='Microsoft-Windows-Diagnostics-Performance/Operational';Id=101,103} -MaxEvents 15 | Format-List TimeCreated,Message
            """),
        ["toolkit:battery-state"] = new(true, false, """
            $design=Get-CimInstance -Namespace root\wmi -ClassName BatteryStaticData
            $full=Get-CimInstance -Namespace root\wmi -ClassName BatteryFullChargedCapacity
            foreach($d in $design){
             $f=$full | Where-Object InstanceName -eq $d.InstanceName | Select-Object -First 1
             if($d.DesignedCapacity -gt 0 -and $f.FullChargedCapacity -gt 0){
             "Full: $($f.FullChargedCapacity)  Design: $($d.DesignedCapacity)  Estimated health: $([math]::Round(100.0*$f.FullChargedCapacity/$d.DesignedCapacity,1))%"
             }else{'Capacity unavailable'}
            }
            """),
        ["toolkit:thermal"] = new(true, false, """
            $zones=Get-CimInstance -Namespace root\wmi -ClassName MSAcpi_ThermalZoneTemperature -ErrorAction SilentlyContinue
            if(!$zones){'No ACPI zones available.'}
            foreach($z in $zones){if($z.CurrentTemperature -gt 0){"$($z.InstanceName): $([math]::Round($z.CurrentTemperature/10.0-273.15,1)) C"}}
            Get-PhysicalDisk | ForEach-Object {
             $s=$_ | Get-StorageReliabilityCounter -ErrorAction SilentlyContinue
             if($null -ne $s.Temperature){"$($_.FriendlyName): $($s.Temperature) C"}
            }
            """),
        ["toolkit:storage-health"] = new(true, false, """
            Get-PhysicalDisk | Get-StorageReliabilityCounter | Format-Table DeviceId,Temperature,Wear,PowerOnHours,ReadErrorsTotal,WriteErrorsTotal -AutoSize | Out-String -Width 200
            """),
        // Extensions
    };

    internal static bool Validate(Tool tool)
    {
        if(!Items.TryGetValue(tool.Command,out var rule))return false;
        if(tool.OpenWindow || (rule.Admin && !tool.NeedsAdmin) || (rule.Confirm && !tool.Confirm))
            throw new InvalidDataException("Restore the required flags for "+tool.Label);
        return true;
    }

    internal static List<Tool> Merge(List<Tool> configured,List<Tool> stock,ref string? notice)
    {
        var known=configured.Select(t=>t.Command.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if(!configured.Any(t=>t.AddedIn is "1.4" or "1.6" || Items.ContainsKey(t.Command)))return configured;
        var markers=configured.Select(t=>t.AddedIn).ToHashSet();
        int n=configured.Count;
        foreach(var item in stock.Where(t=>Items.ContainsKey(t.Command)))
            if(!markers.Contains(item.AddedIn) && known.Add(item.Command))configured.Add(item);
        if(n!=configured.Count)notice=(notice+" Additional tools available in memory. Your catalog is unchanged.").Trim();
        return configured;
    }
}
