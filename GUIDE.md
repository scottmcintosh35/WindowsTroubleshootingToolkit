# Windows Troubleshooting Toolkit 4.3.0

A .NET 10 WPF app for 64-bit Windows. There are 167 tools across 18 categories. Select **All tools** and press Ctrl+F to search the entire list by name, description or command.

## Starting the toolkit

Extract the portable ZIP into a new folder and launch WindowsTroubleshootingToolkit.exe from there. Keep its runtime files together. The smaller single EXE uses the installed x64 .NET 10 Desktop Runtime. Both have the custom toolbox icon. Drag the divider above Console to resize it or double-click to reset. Windows shortcuts open separately. Their availability depends on Windows features and edition.

## 4.3.0 · What changed

Lists what happened on this PC by day, for problems that started recently. Open **What changed** in the sidebar for filters and a report, or use the **What changed recently** card under Help Desk for text in the console.

- **What it lists:** Windows updates and failed updates, driver changes, programs installed or removed, new services, restarts, unexpected shutdowns, blue screens and app crashes. An app's first crash on record is marked.
- **What it changes:** nothing. It reads Windows logs and the installed apps list on this PC. It does not need administrator rights.
- **How to use it:** find the day the problem began and look at the items just before it. A change near that time is a lead, not proof.
- **Routine items** start hidden: Store app updates, virus definitions, the monthly malicious software removal tool, drivers that come with Windows, repeated drivers and services, and program components. Select **Include routine items** to see them.
- **Time unknown** means the installer recorded only the day. For these programs, Windows does not show whether it was a new install or an update.
- Not every change leaves a record. Settings, Group Policy, browser extensions, Store app installs and programs removed without Windows Installer may not appear. The window says when a log does not go back far enough.
- Export saves what the filters show as HTML or CSV. It includes program and account names. Review it before sharing.

## 4.2.0 · Remote health check

Checks another PC over the network from yours. Open it from **Health check → Check another PC…** for a report you can export, or use the **Remote health check** card under Remote Support for text in the console. Standard view hides both.

- **What it reads:** computer name and signed-in user, drive space, drive health, restart status, uptime, clock, memory, processor, failed automatic services, Microsoft Defender, the last Windows update, blue screens and unexpected shutdowns, app crashes, and device problems. Event checks cover the last 14 days.
- **What it changes:** nothing. It sends read queries only. No script or program runs on the other PC.
- **What it needs:** your Windows account must be an administrator on that PC. If it is not, start the toolkit with an account that is. The other PC must allow Windows Remote Management (WinRM) or WMI through its firewall. The toolkit tries WinRM first, then WMI. It never turns either one on.
- **Names:** use the PC name on a domain. An IPv4 address works only where Windows allows it. If a different PC answers, the first result says so, which usually means an old DNS record.
- **Unknown** means that PC blocked or does not support that reading. If the connection drops, the readings already received are kept.
- Exported remote reports include the PC name, the signed-in user and app names. Review them before sharing.

## 4.1.0 · DNS and route tools

- **Advanced DNS lookup** under Network Technician queries A, AAAA, CNAME, MX, NS, PTR, SOA, SRV or TXT records. Enter a DNS server to ask it directly or leave the field blank for this PC's default. Entering an IP address with type A or AAAA looks up its name instead. Results come from DNS only, not the hosts file. Time shows how long the reply took. A repeated default lookup can come from this PC's DNS cache.
- **DNS trace from root servers** follows a name from the root servers to the servers that hold it, similar to dig +trace. It contacts public DNS servers directly on port 53 and does not use this PC's DNS settings or cache for the answer. Networks that block or redirect direct DNS can stop the trace. DNSSEC signatures are not checked. It stops at an alias and shows the name to trace next.
- **PathPing packet loss** measures loss at every hop, then looks up each host. Choose 5 to 100 samples per host. The default of 20 takes about 5 seconds per host after the route is found. Loss that continues to the last hop matters most. PathPing can stop at a router that does not reply, so compare with Trace route.
- **Trace route** traces by address, then looks up each different host that replied. **Confirmed** means the name leads back to the same address. A name that points elsewhere may be out of date. Many routers have no DNS name, and private addresses usually resolve only on their own network. Selecting Stop Process ends the trace without lookups.

## 4.1.0 · Advanced cleanup

Cleanup now has three tabs. Every removal still starts with a scan, nothing is selected for you, the full list is shown first, and each file is checked again just before it is removed.

- **App caches** cover Chrome, Edge, Firefox and Teams for the current Windows account. Only the cache folders are included. Passwords, cookies, history and bookmarks are kept. The app must be closed. If it is opened during removal, the rest of its cache is left alone.
- **Windows leftovers** cover update downloads (14+ days), old servicing logs (7+ days) and error reports (30+ days). Update downloads are unavailable while Windows is installing updates or waiting for a restart. Most of these need administrator rights.
- **Find large and old files** lists the 200 largest files on the system drive, and items in Downloads that are older than 90 days. A folder is listed only when everything in it is that old. These lists are for review. Nothing in them can be removed from the toolkit. A whole-drive search can take a minute.
- **Profiles and Windows** shows the space used by each user profile and when Windows last loaded it. Sizes for other users need administrator rights. It never deletes a profile.
- **Hibernation** shows the size of the hibernation file and can turn hibernation off or on as administrator. Turning it off also turns off Fast Startup, and a sleeping laptop whose battery runs out loses unsaved work.
- **Previous Windows version** appears when Windows.old exists. The toolkit opens Disk Cleanup, where you select Previous Windows installation(s). After that, the PC cannot go back to the earlier version.

If you start the toolkit with a different administrator account, user items and app caches are for that account, not the signed-in user.

## 4.0.1 · Accuracy and speed

- The app now runs on .NET 10. Version 4.0.0 used .NET 8, so PCs with the smaller EXE need the x64 .NET 10 Desktop Runtime before upgrading. The portable ZIP includes its own runtime.
- Event log checks filter by source before limiting the number of records, so newer unrelated events no longer hide disk, crash or shutdown errors. A surprise disk removal by itself is Info.
- Office and USB checks run separately from the other local checks, with up to three groups at a time. A timeout in one group keeps the results of the others. USB times are shown in local time.
- Idle mapped drives and pending file changes by themselves are Info.
- Cleanup has a separate, unchecked option for all file types in User Temp and its subfolders. See Cleanup and storage below.
- DISM and SFC exit code 3010 counts as success with a restart required, and the sequence continues.
- Choosing to stop and exit during a maintenance profile starts no further steps.
- Built-in tools always load and tools.json applies your changes on top. Removing an entry no longer hides that tool. See Deployment and configuration below.

## 4.0.0 · Guided diagnostics

On Home, select **Diagnose this PC** to start the local checks. Use **Diagnose network** to review the destinations and confirm a live network check. Open **Diagnostics** in the sidebar to customize a run or select a symptom. Switch plans only after exporting any result you need. A new selection, profile or run replaces the previous result.

The diagnostic assistant uses local rules and does not submit data to an AI service. It orders findings by severity and suggests next steps. Critical calls for prompt review. Review means the result may need attention. Unknown means a useful reading could not be obtained. Info supplies context. OK applies only to the individual reading. **Needs review** filters to Critical and Review. Search by check ID, text or status to find other results.

Choose a **Find** link to bring up a matching tool. Reopen Diagnostics in the sidebar to return to the findings. **Verify system files** locates the elevated SFC verification card. **Cleanup** opens the separate storage window. These shortcuts do not execute repairs. Existing elevation, confirmation, preview and Standard mode restrictions still apply to catalog tools. Preview mode allows diagnostics and prompted connectivity tests. Cancel stops the diagnostic run and discards the results.

### Coverage

| Plan | Checks and interpretation |
| --- | --- |
| Diagnose this PC | Includes the local plans below, free space, processor, memory, disk activity, uptime and restart flags. Reviews bug checks and stop codes, dump names and dates, shutdowns, app faults, reliability, drivers, updates, boot delays, disk and memory errors. The typical event window is 14 days, with a limited number of recent records. Dump contents are never opened. |
| Diagnose network | Looks for addressing and DHCP problems, reported conflicts, link speed, adapter error changes, disconnects, Wi-Fi channels, proxies and active firewall profiles. Live tests compare gateway replies, direct TCP, DNS answers, reverse DNS, latency, loss and jitter. Optional tests estimate IPv4 MTU up to 1500 bytes and collect a short PathPing sample. Echo filtering, a blocked test site or split DNS can affect results. |
| Domain & policy | Looks at session identity, Kerberos ticket information, Group Policy errors and last successes, certificate expiry, mappings, Offline Files and Office licensing. With permission, checks controller discovery, DNS records, trust, SYSVOL, NETLOGON, clock difference, computer location, current account lockout and expiration, and mapped drive listing access. Listing a directory cannot establish write permissions. |
| Hardware | Reviews memory slots, speeds and firmware capacity, SSD wear, NVMe health, BIOS, serial number, TPM, Secure Boot, CPU limits, GPU, USB connection history, monitors, battery cycles, power and WHEA events. Select Dell support to open the vendor site manually. No tag is appended. |
| Apps & peripherals | Covers local printer queues, ports and spooler, scanner and WIA, audio, camera consent, Office, PDF and file associations, browsers, mail client, Windows Search, Remote Desktop and pending installers. Use a department endpoint for a TCP reachability test. |

Choose from 14 symptoms covering internet access, a slow PC, printing, missing drives, domain sign-in, email, sound, disk space, Windows Update, crashes, slow startup, connection drops, USB devices and apps that will not open. Each combines related checks and links to a suggested tool.

### Network choices and data handling

The local plan starts with live tests, domain access and profile endpoints off. Windows may perform its usual background activity. **Live network tests** requests permission to check gateways, the configured test address (default 1.1.1.1, TCP 443 and 12 echo samples), and configured resolvers (default name www.microsoft.com). Jitter is mean absolute change between consecutive replies. **Domain and shares** can authenticate to your directory and existing mappings using the process identity. Use the affected account. **Profile endpoints** tests only the listed TCP destinations. Authorize only known hosts. A successful connection does not verify application sign-in or service health.

**Export report** includes all findings, even when filtered. Choose printable HTML, a JSON snapshot or a ZIP containing both plus a ticket draft. **Compare snapshot** reads an earlier JSON from the same plan and department. Confirm the device and time yourself. **Copy for Zoho Desk** opens an editable preview and copies only on request. There is no automatic upload. Reports can contain sensitive account and ticket metadata, internal addresses, share paths, event messages and serial numbers. Keep them private. The smaller Health check remains available for a reduced report.

**Asset QR code** generates a local PNG from an ID or inventory URL of up to 78 printable ASCII characters. It starts with the profile asset or computer name. Anyone who sees the code can read it. **Error code lookup** accepts decimal Windows codes and hexadecimal HRESULTs and uses local messages.

### Department profiles

Open **Department profile** within Diagnostics. Use Example, edit it, then choose Save as to keep a separate JSON file in a private location. Apply uses the profile for this session. Select Remember before applying to store it in plaintext account preferences. Uncheck and apply to forget it. Network tests still require consent. This is separate from maintenance profiles and tools.json.

```json
{
  "Name": "Service desk",
  "TestIP": "1.1.1.1",
  "DnsName": "www.microsoft.com",
  "MinimumMbps": 1000,
  "Asset": "PC-2042",
  "Services": ["Spooler"],
  "Endpoints": [{"Host": "printer.example", "Port": 9100}],
  "Expected": {"svc.Spooler": "Running"}
}
```

Replace example hosts with approved destinations. Up to 20 named local services and 10 exact host and port pairs are supported. MinimumMbps applies to Ethernet. Expected maps the ID printed on a finding to a case-insensitive text fragment. A missing reading is Unknown. Text matching can depend on Windows language and is only an aid to comparison. Never store credentials in a profile.

### Timing Office and USB checks

From Windows PowerShell 5.1, run .\Tests\Measure-Probes.ps1 in the source folder. The three samples per probe exclude shell startup. Output contains timing, status and coverage only. Compare rows with equivalent coverage. An installation-only result leaves Office activation unverified. The USB check reads timestamp properties from a local PnPUtil listing when available, with batched device properties as a fallback.

### Testing and limitations

The source includes Tests/Run.ps1 for Windows x64 with the .NET 10 SDK and Windows PowerShell. It runs parser and mock checks, tests a disposable copy of the app, renders the interface and collects local diagnostic readings. The test suite exercises cleanup only on temporary fixtures. It skips live endpoint, domain, share and internet checks and does not run catalog repairs or shutdowns.

A blocked PowerShell host, restricted event log or CIM class, unsupported firmware, non-English command output or timeout can limit results. The hardware checks cannot independently measure power supply voltages or establish the cause of a crash. Some versions of Office do not expose activation through Windows. Review the results on representative hardware and a test domain before deployment. The review build is unsigned.

## 2.1.0 · Cleanup and storage

Open Cleanup and scan first. Select categories for a full preview, then confirm permanent removal. For the original temporary file options, only top-level .tmp files and thumbnail databases at least seven days old and .dmp files at least 30 days old in the listed Windows locations qualify. The separate unchecked User Temp option includes files of any type in subfolders when both timestamps are at least seven days old. Directories are never removed. Links, changed files, active locks and protected locations are skipped. Windows folders require elevation. Free space differences include unrelated disk activity. The console receives the summary when the window closes.

On the Profiles and Windows tab, use the Windows buttons for the Recycle Bin (review and empty there), Storage Sense, Optimize Drives and Windows Update Cleanup. For Delivery Optimization choose Storage → Temporary files → Delivery Optimization Files. Availability depends on Windows. Physical disk health remains under Disk & Power.

Analyze folder ranks top-level folders and lists large files. Optional SHA-256 comparison reads candidates of matching size at or above the selected threshold. Results are advisory and never deletable from this view. Skips offline and inaccessible files. Limit 250,000 entries. Large scans can be canceled.

## 2.2.0 · Advanced repair

DISM and SFC exit code 3010 means success with a restart required. The sequence continues and keeps the restart notice. Other failures stop it. No restart is launched. Use the individual cards for backup and status checks first. The update reset is a targeted cache rename with service restoration, leaving existing updates installed. Keep the backup for troubleshooting. The indexing card opens Windows' own rebuild controls. Service restart accepts WSearch, Audiosrv, Spooler, BITS or wuauserv. Use the same account as the affected user for profile tools. Never interrupt a repair.

New cards use fixed recipes in FieldActions.cs. Input is sent through child environment variables. See the catalog migration notes below.

## 2.3.0 · Network diagnostics

The IPv4 calculator accepts prefixes 0–32, including point-to-point /31 links and /32 hosts. Save named IP profiles as JSON under Documents. Review them and enter the desired settings in Network adapter properties for manual restoration. No automatic IP changes are made by these new tools. Exports include internal details. Check the destination shown before issuing a network test. VPN results cover built-in Windows profiles.

## 2.4.0 · Help desk

Use the local accounts cards for local lockout and expiration details. Account, mapping, printer, startup and Office management open native Windows interfaces for final selection. Default printer uses the selected local queue and current account. Check Windows activation in Advanced Repair. View errors in the console or open Event Viewer for full logs. For tickets, select the summary text and Copy. Review identifying information before sharing. BitLocker output excludes keys.

## 2.5.0 · Performance tools

Open Dashboard for 60-second CPU, memory and disk activity graphs. Resource Monitor and its Disk tab show per-process disk activity. Process I/O also includes non-disk operations. The new sample cards cover busy processes, adapter throughput, startup history, battery wear, storage and temperature sensors. Missing counters, batteries and blocked event logs may yield no data or a Windows error. Use reported thermal zones as indicators only.

## 3.0.0 · Technician workspace

Use the sidebar to choose a section. Collapse it with the menu button. Narrow windows show icons with tooltips. Ctrl+F searches across categories in the current mode. Home shows storage and uptime. The Dashboard has the live graphs and full inventory. Categories still opens the original filters.

Technician is the default for existing installations and exposes the entire catalog. Standard hides custom, elevated, confirmation-required and Remote Support cards. These are display preferences, not a security boundary. Windows permissions still apply. Use Settings to name the organization, change console preferences and optionally check GitHub at startup. Update checks send a request to the public repository releases API, with no inventory or automatic installation. Manual Check updates always asks first. Choose an optional PNG header logo in Settings (up to 256 KiB and 2048 pixels per side). It is saved in account preferences. Reset restores the original header. The executable retains its toolbox icon.

Preview mode is a session toggle. Catalog commands and maintenance profiles print their plans to the console without launching them, including the PowerShell source for scripted actions. Cleanup can scan but cannot remove files or open system controls in this mode. Read-only health checks, inventory, device pickers, explicitly requested exports, clipboard copies, preferences and update checks remain available. Review output for sensitive fields.

Open Profiles and select supported local tools in sequence. Save a name or run once. The eligible list excludes custom commands, inputs, remote changes, shutdown tools and interactive windows. A profile uses existing confirmation and elevation gates and stops on cancellation or failure. Only built-in cards that match their embedded definitions can participate. Use Reports for the most recent before/after profile and cleanup summaries in the current session. The health sample is a snapshot, not proof that a repair succeeded. Save before closing if needed. Copy for ticket previews a short local summary with PC name and optional organization before touching the clipboard. It never submits a ticket.

Keep a backup of your old tools.json. Extract into a new folder and copy the reviewed original catalog next to the executable before starting. Maintenance profiles, settings, favorites and optional history share account-local preferences. Earlier versions may discard newer settings if used to write preferences. Review builds are unsigned.

## Local health check · 2.0.0

Select Health check or press Ctrl+H for a local, read-only snapshot. No administrator rights are requested. Use F5 to sample again or Escape to close. The local check never launches a tool, accesses a remote PC or runs a repair. **Check another PC…** opens the separate remote check. Opening this window does not add to command history.

- Windows drive space is flagged when less than 10% or less than 5 GiB is available to this account.
- Restart flags cover Windows servicing, Windows Update and pending file renames. These indicators are advisory.
- Processor, memory and disk busy time are flagged from 90%. CPU and disk compare two samples around 1.25 seconds apart. Check the Dashboard trend before acting on a spike.
- Uptime is informational. Unavailable readings are labeled Unknown and counted separately. A clean sample cannot rule out faults.

Export report writes the displayed snapshot to printable HTML or JSON, including the Windows version, UTC time, measurements, statuses and advice. Review the file before sharing. No host name, user name, addresses, serial numbers, tool history or console text are included. The separate Dashboard inventory export contains identifying details. Nothing is sent automatically.

The dark interface uses text alongside status colors and named controls with visible keyboard focus. Press Ctrl+F to search, Ctrl+D for Dashboard and Ctrl+comma for Settings. Use Tab and Shift+Tab to navigate, Space to select a star, and arrow keys or Home on the console divider. Repair & Maintenance now lists checks before confirmed actions.

## Favorites and privacy · 1.7.0

Select the star at the top right of a card to pin or unpin it without running it. Use the Favorites filter to see your choices. A change to a card’s label, command or category gives it a different ID.

Open Settings & history with Ctrl+comma. History starts off. Turn it on to retain the latest 50 completed, stopped or failed runs and launch requests. Select Clear history to erase the list immediately. Saving with history off also erases the list. Records contain a SHA-256 tool ID, UTC time and outcome. Labels are resolved from the current catalog. An ID can be matched to a known tool. This is local plaintext, not an audit log. No input values, raw commands or output are recorded in history.

Settings and favorites share %LOCALAPPDATA%\WindowsTroubleshootingToolkit\preferences.json across versions for this Windows account. Reopen after a conflicting edit in another instance. Close all instances and back up a damaged file before moving it aside to reset. The portable app also uses this account location.

Adjust text size, wrapping and following in settings. Scroll up to pause following. Copy uses the selection if present, otherwise all retained output. Save text writes all retained output to the file you choose. Review sensitive output before copying or saving. Clearing history does not remove console text, clipboard contents, exported files or Windows logs.

## Repair & Maintenance · 1.6.0

Nine new cards join three existing checks and repairs in this category. All nine require an elevated toolkit. Begin with Verify protected files and Check image status. Scan the Windows image for a deeper diagnosis. Use Repair Windows image before Check system files if repairs are indicated. The latter can replace files. Back up important data first. Windows Update may be contacted by RestoreHealth. Review the exact command and choose No to cancel.

Review component storage before cleanup. Cleanup removes superseded components without ResetBase. Find device problems before trying Rescan hardware, which can install drivers. Check backup writers and Find sleep blockers only list current state. Available options depend on the Windows build. The toolkit neither schedules nor forces a reboot after servicing. Review the utility output even when the exit code is zero.

Existing SFC repair, DISM repair and DNS flush commands now prompt even with older flags. Install into a fresh directory and copy your reviewed tools.json beside the executable before first launch. Never extract over a customized installation.

## Dashboard · 1.5.0

Use **Dashboard** beside the search box or press **Ctrl+D**. The resizable dashboard stays open alongside the console while a command runs. Reopening it brings the existing window forward. Closing it stops sampling. The dashboard is built into the app and works with an unchanged v1.4 catalog.

- CPU, physical memory, aggregate physical disk activity and uptime update about every two seconds. The first CPU and disk samples need a second reading. The charts retain up to one minute. Disk activity shows busy time, while the Hardware section shows free space on fixed volumes. Unavailable counters show a dash.
- **Overview** shows computer and account details, Windows version, make, model, BIOS serial number (service tag on Dell PCs), domain or workgroup, TPM, Secure Boot and common reboot indicators. The console user can differ from the account running an elevated toolkit or a remote session. A pending file operation is a hint, not proof that an immediate reboot is necessary. A clear status does not rule out other restart requests.
- **Hardware** shows CPU, RAM modules, BIOS, motherboard, graphics, physical disk type and capacity, fixed volumes and monitor identifiers when available. Firmware and virtual machines may report incomplete or generic details.
- **Network** shows local adapters, addresses, MACs, gateways and DNS servers. **Software** reads the 32-bit and 64-bit uninstall registrations for the computer and the current toolkit account. Store apps, portable tools and other users' apps may be absent.
- Inventory is collected on opening the dashboard. Press **F5** or use **Refresh inventory** after changing hardware, software or network settings. **Ctrl+F** filters the current section. Select a row and press **Ctrl+C** to copy its value. Escape clears a search.
- **Export report** saves every section, regardless of filtering, plus the latest live readings and UTC timestamps. Choose HTML for a printable report or CSV for a spreadsheet. Reports may include identifying information such as account names, service tags, network addresses and installed software. Review the file before sharing it. No inventory is uploaded or automatically saved.

The local probe uses built-in Windows PowerShell, CIM, registry reads and Windows performance APIs. No remote computer or network service is queried by this feature. Missing permissions or providers can cause partial results. If needed, restart as admin and check whether the missing readings appear. The app does not enable services or change PowerShell policy. The hardware script is embedded during compilation. Editing a loose script beside an EXE has no effect.

## Active Directory & Policy

- **Group Policy results** lists user policy for the Windows identity running the toolkit. **Group Policy HTML report** requests the full local report, saves it under Documents / Troubleshooting Reports in a timestamped folder, then opens it in the default browser. Reports may contain names and policy details. Review before sharing.
- **Force Group Policy update** reapplies settings and waits up to five minutes. A sign-out or restart may still be needed. The toolkit does not request an automatic reboot.
- **Find domain controller** shows the session logon server and looks up a controller for the joined domain. These can differ. **Current user and SID** and **User group membership** show the current account and token. Starting as another administrator changes which account is displayed.
- **Check domain trust** tests the machine's secure channel. Check connectivity, DNS and time before using **Repair domain trust**. Repair requires elevation and an authorized account. It skips healthy machines and refuses workgroup computers and domain controllers. It rechecks the channel after an attempted repair. Do not interrupt a repair.
- **Time server status** queries Windows Time. **Synchronize time** requests a resync using the configured time source, without changing the source.
- **Active Directory Users and Computers** and **Group Policy Management** require their respective Remote Server Administration Tools (RSAT) components. The toolkit does not install features or change permissions.

## Remote Support

Choose one computer by host name, DNS name or IPv4 address. Use only computers you administer or are authorized to support. No target is contacted on startup. Use DNS names for domain authentication. The client uses the active Windows account and leaves any sign-in prompts to Windows.

- Open Remote Desktop, Quick Assist, Computer Management, Event Viewer, Services or Shared Folders. Verify the destination displayed in the native console before changing anything. Quick Assist requires the Microsoft app and the other person's consent.
- **Remote uptime** uses CIM over Windows Remote Management. **Remote logged-in users** runs the Windows session query for one PC. Access depends on permissions, enabled services, Windows edition and firewall settings.
- **Open administrative share** accepts one drive share such as C$ or ADMIN$. Confirm the exact network path. Network file sharing and appropriate Windows authorization are required. The app does not enable shares.
- **Wake-on-LAN** sends one local UDP broadcast on port 9 for one unicast MAC address. The PC must support it and have it enabled. Sending a request does not confirm a successful wake.
- **Restart a remote PC** remains accessible in its original category and in Remote Support. **Shut down a remote PC** and **Cancel pending shutdown** also require elevation and confirmation. Verify the displayed target, notify users and allow time to save work. A positive delay can force applications closed. A zero delay leaves no cancellation window. Stop Process cannot cancel an accepted shutdown. Use the cancellation card before the timer expires. The target must grant remote shutdown privileges.

## Printer troubleshooting

- **Installed printers** lists printer names, drivers, ports, sharing and status. **Printer connectivity test** checks one host and TCP port. A successful connection does not prove the printer can print.
- **Print test page** submits one page to the selected Windows queue after confirmation. Choose a printer using the **Choose** button or type its exact installed name.
- **Add network printer** uses separate server and share fields. Enter the server without leading backslashes. Use a known, trusted server and the account that needs the connection. Windows driver policy can restrict installation.
- **Print Server Properties** opens the local management window. **Printer driver management** opens its Drivers tab. The existing classic Devices and Printers and Print Management shortcuts remain under Legacy Windows.
- **Restart Print Spooler** affects all local print queues. **Clear stuck print queue** tries to cancel each job on the selected local queue, including other users' jobs, then restarts the local spooler if jobs were found and reports remaining IDs. Service restarts temporarily stop running dependents, restore them in dependency order and verify status. It refuses remote queue connections. A local queue can be shared with other people. If the spooler is unresponsive, restart it before listing jobs.

## Advanced networking

- Start with **Network adapter properties**, **Wi-Fi signal information**, **Active connections**, **Routing table**, **View ARP cache** or **DNS lookup**. Wi-Fi details may be restricted by Windows privacy settings.
- **TCP port connectivity** checks a single service using a host and a port from 1 to 65535. **Continuous connection monitor** uses ICMP and reports response times, loss and average delay. Choose 1 to 60 seconds between attempts. Use Stop Process when finished. A firewall may block replies.
- **Release and renew IP** only operates on a connected DHCP adapter. **Restart network adapter** cycles a single selected interface. Both interrupt connectivity. Run them locally and let them finish. **Clear ARP cache** clears cached mappings across adapters. These actions require administrator rights and confirmation.
- **Public IP address** asks before contacting api.ipify.org over HTTPS. The service receives your public IP. A proxy or VPN may change the result. No public IP lookup occurs automatically.

## Legacy Windows

The new shortcuts open Advanced System Properties, Environment Variables, User Accounts, Credential Manager, Internet Options, Folder Options, Mouse Properties, Date and Time, Region Settings, Windows Features, Registry Editor, System Restore, DirectX Diagnostics, Character Map, On-Screen Keyboard and Remote Desktop Connection. The registry and restore shortcuts require confirmation. Opening them does not edit the registry or start a restore.

## Catalog upgrades

Use a fresh folder for the complete catalog.

ToolkitActions.cs defines fixed Windows PowerShell routines for the toolkit: templates. Parameter values travel in child-process environment variables. Do not insert user input directly into scripts. The actions use built-in Windows PowerShell 5.1, PrintManagement, NetAdapter and CIM where available. They do not install modules. Interactive commands and arbitrary shell scripts are unsupported. The optional OpenWindow property selects a fixed shortcut in WindowsShortcut. Windows enforces its own permissions.

## Build and publish

Install the [Windows x64 .NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). A runtime by itself cannot build the project. Allow NuGet access for any missing Windows runtime and publishing packs. Use PowerShell in the folder containing the downloaded ZIP.

### Start with the WPF template

Use a fresh folder. The archive includes the complete project and replaces the files generated by the template.

```powershell
dotnet --list-sdks
dotnet new wpf --name WindowsTroubleshootingToolkit --no-restore
Expand-Archive -LiteralPath .\WindowsTroubleshootingToolkit-4.3.0-Source.zip -DestinationPath .\WindowsTroubleshootingToolkit -Force
Set-Location .\WindowsTroubleshootingToolkit
dotnet restore
dotnet build -c Release --no-restore
dotnet run -c Release --no-build
```

Close the test window. Publish a self-contained x64 build into a fresh output folder.

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o .\bin\portable-x64
Get-ChildItem .\bin\portable-x64
& .\bin\portable-x64\WindowsTroubleshootingToolkit.exe
```

### Start with the extracted project

If you already unpacked the ZIP, open PowerShell beside the project file. Skip the template and extraction commands.

```powershell
dotnet build -c Release
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o .\bin\portable-x64
```

The build machine needs the SDK. A published self-contained EXE includes the required .NET runtime. The Windows utilities themselves must exist on the destination PC.

## Review builds and safe tests

Run Tests\Run.ps1 in PowerShell with a Windows .NET 10 SDK. Tests compile in a fresh temporary directory, render WPF off screen and inspect plans without starting tools. The smaller EXE needs the x64 .NET 10 Desktop Runtime. The portable ZIP includes the runtime. Extract it first and keep its files together. Both use embedded defaults. These unsigned builds have no automatic updater.

To reproduce the two distribution types with a regular SDK use separate clean output folders.

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o .\bin\single
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o .\bin\folder
```

## Deployment and configuration

- For single-file publishing, distribute the EXE from the fresh publish folder. The project embeds the source catalog under the logical name `Toolkit.DefaultTools.json`. Native runtime components are bundled for self-extraction. Trimming is off and debug symbols are embedded.
- No catalog is written on launch. Create an optional tools.json beside the executable. Rows identical to the frozen v4 defaults inherit current fixes. Edited rows match by category and label. In full copies of 105 or more entries a unique command can also identify a renamed row. Other rows are added. Omitted tools inherit defaults. Invalid files produce a warning and startup falls back to built-ins. Failed reloads keep the last good catalog.

**Treat the catalog like executable code.** For shared PCs, deploy the EXE and reviewed JSON in a folder where only trusted administrators can modify or replace files. Avoid elevating a copy from a shared writable folder. The app requests confirmation for changed or added entries when elevated. Input validation cannot make an untrusted command template safe.

## Using the app

1. Start as a standard user. Choose a category or press Ctrl+F to search names and descriptions in the active category.
2. Select **Ping a device**. The default is the local machine. Edit the destination and count, then press Enter in either box or click **Run Command**. Press Escape or Cancel to hide the input bar.
3. Select **Continuous ping** to test **Stop Process**. The app runs one command at a time and requests termination of the entire process tree. Stopping a process cannot undo work, cancel an already scheduled restart or guarantee that an independent installer stops. Avoid interrupting repairs.
4. Use **Copy Output** or **Clear Output** as needed. The console streams complete lines from both output streams. A program can buffer its own output. The console keeps recent output and discards older text when it grows beyond 500,000 characters. Review machine names and network details before sharing.
5. For an ADMIN card, select **Restart as Admin** and approve Windows UAC. The new instance loads the catalog again. Elevation does not grant remote privileges automatically. Verify the target and notify affected users before scheduling a restart. A positive delay implies forced application closure and risks unsaved work.
6. The battery report runs in a timestamped folder under **Documents / Troubleshooting Reports**. WinGet requires an enabled App Installer execution alias for the current account. Standard input is closed. Complete any required first-run source agreements in a terminal before upgrading. Individual installers can still display their own prompts.

## Editing the catalog

Edit the external JSON file and select **Reload tools**. The root is an array. Each object needs Category, Label, Description, Command, NeedsAdmin and Confirm. Parameters may be omitted, null, empty or a list of objects. Each field has a unique Key and a Label. DefaultVal is a string or null. Keys match named tokens case-insensitively. Only declared fields may appear in the template. Repeated tokens reuse the same value.

```json
[
  {
    "Category": "Networking",
    "Label": "Ping a device",
    "Description": "Check whether a device responds.",
    "Command": "ping -n {count} {host}",
    "Parameters": [
      { "Key": "host", "Label": "Target host or IP", "DefaultVal": "127.0.0.1" },
      { "Key": "count", "Label": "Ping count", "DefaultVal": "4" }
    ],
    "NeedsAdmin": false,
    "Confirm": false
  }
]
```

The built-in validators handle `host`, `computer`, `count` (1 to 10,000), `seconds` (0 to 315,360,000), `drive` and `process`. Other keys accept simple text beginning with a letter, digit or underscore. Values are limited to 255 characters. Enter a bare computer name without leading backslashes. Use an exact process image name such as `notepad.exe`. Forced termination affects every matching instance.

The app parses templates before substitution and sends each argument through `ProcessStartInfo.ArgumentList`. Bare utility names resolve to Windows System32, with specific paths for Windows PowerShell and WinGet. An absolute .exe path is also accepted. Quote paths with spaces and escape quotes and backslashes in JSON. Use `&&` only between commands. The next command starts on zero or a DISM or SFC result of 3010. The parser treats every `&&` as a separator, even inside quotes. Shell redirection, environment expansion and pipelines are unavailable in ordinary native commands. Use a fixed, noninteractive PowerShell command for a pipeline, as in the disk health example. Dynamic fields are disabled for common script hosts.

## Files and references

- Dashboard.xaml and Dashboard.xaml.cs implement the inventory window. Theme.xaml supplies shared dark styles.
- Inventory.cs and Inventory.ps1 read device information. LiveMetrics.cs samples activity. InventoryReport.cs builds CSV and HTML files.
- ToolkitActions.cs and SupportTools.cs implement the fixed support actions and their validation.

- `WindowsTroubleshootingToolkit.csproj` contains the WPF, build, resource and publish settings.
- `App.xaml` and `App.xaml.cs` define application startup.
- `MainWindow.xaml` and `MainWindow.xaml.cs` contain the complete layout, catalog, validation, execution and process controls.
- `tools.json` contains all 167 tools.

[Microsoft single-file deployment](https://learn.microsoft.com/dotnet/core/deploying/single-file/overview) · [Windows shutdown options](https://learn.microsoft.com/windows-server/administration/windows-commands/shutdown)
