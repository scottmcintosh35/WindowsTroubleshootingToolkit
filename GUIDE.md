# Windows Troubleshooting Toolkit 1.5.0

A .NET 8 WPF app for 64-bit Windows. There are 105 tools across 13 categories. Select **All tools** and press Ctrl+F to search the entire list by name, description or command.

## Starting version 1.5

Extract the portable ZIP into a new folder and launch WindowsTroubleshootingToolkit.exe from there. Keep its runtime files together. The smaller single EXE uses the installed x64 .NET 8 Desktop Runtime. Both have the custom toolbox icon. Drag the divider above Console to resize it or double-click to reset. Windows shortcuts open separately. Their availability depends on Windows features and edition.

## New in 1.5.0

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
- **Restart Print Spooler** affects all local print queues. **Clear stuck print queue** cancels all jobs on the selected local queue, including other users' jobs, then restarts the local spooler if jobs were found. It refuses remote queue connections. A local queue can be shared with other people. If the spooler is unresponsive, restart it before listing jobs.

## Advanced networking

- Start with **Network adapter properties**, **Wi-Fi signal information**, **Active connections**, **Routing table**, **View ARP cache** or **DNS lookup**. Wi-Fi details may be restricted by Windows privacy settings.
- **TCP port connectivity** checks a single service using a host and a port from 1 to 65535. **Continuous connection monitor** uses ICMP and reports response times, loss and average delay. Choose 1 to 60 seconds between attempts. Use Stop Process when finished. A firewall may block replies.
- **Release and renew IP** only operates on a connected DHCP adapter. **Restart network adapter** cycles a single selected interface. Both interrupt connectivity. Run them locally and let them finish. **Clear ARP cache** clears cached mappings across adapters. These actions require administrator rights and confirmation.
- **Public IP address** asks before contacting api.ipify.org over HTTPS. The service receives your public IP. A proxy or VPN may change the result. No public IP lookup occurs automatically.

## Legacy Windows

The new shortcuts open Advanced System Properties, Environment Variables, User Accounts, Credential Manager, Internet Options, Folder Options, Mouse Properties, Date and Time, Region Settings, Windows Features, Registry Editor, System Restore, DirectX Diagnostics, Character Map, On-Screen Keyboard and Remote Desktop Connection. The registry and restore shortcuts require confirmation. Opening them does not edit the registry or start a restore.

## Catalog upgrades

Use a fresh folder for the complete catalog. Recognized v1.0 through v1.3 catalogs receive new entries in memory when the app loads them. Their external JSON files are left unchanged. A catalog with any entry marked AddedIn 1.4 is treated as customized. No catalog changes are required to upgrade from 1.4 to 1.5. To merge selected tools, copy entire objects from the new tools.json into your reviewed catalog and select **Reload tools**. Back up your file first. SupportTools.cs contains the approved remote window templates, field validation and domain checks. Keep command names, field keys, required confirmation and administrator flags intact.

ToolkitActions.cs defines fixed Windows PowerShell routines for the toolkit: templates. Parameter values travel in child-process environment variables. Do not insert user input directly into scripts. The actions use built-in Windows PowerShell 5.1, PrintManagement, NetAdapter and CIM where available. They do not install modules. Interactive commands and arbitrary shell scripts are unsupported. The optional OpenWindow property selects a fixed shortcut in WindowsShortcut. Windows enforces its own permissions.

## Build and publish

Install the [Windows x64 .NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). A runtime by itself cannot build the project. Allow NuGet access for any missing Windows runtime and publishing packs. Open PowerShell in the repository root.

### Start with the extracted project

If you downloaded a source archive from GitHub, extract it first and open the folder containing the project file.

```powershell
dotnet build -c Release
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o .\bin\portable-x64
```

The build machine needs the SDK. A published self-contained EXE includes the required .NET runtime. The Windows utilities themselves must exist on the destination PC.

## Deployment and configuration

- Distribute just the EXE from the fresh publish folder. The project embeds the source catalog under the logical name `Toolkit.DefaultTools.json`. Native runtime components are bundled for self-extraction. Trimming is off and debug symbols are embedded.
- The first launch in a writable folder creates `tools.json` next to the EXE. Later starts use that file. In a read-only folder without a catalog, the app logs a warning and uses the embedded defaults. An invalid existing file is preserved for correction. A failed reload leaves the last successful catalog in memory.
- Normal builds also copy the JSON into their build output using `PreserveNewest`. To publish a separate, editable catalog along with the EXE, use the following command. Back up any site-specific catalog before replacing it.

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishExternalTools=true -o .\bin\managed-x64
```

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

The app parses templates before substitution and sends each argument through `ProcessStartInfo.ArgumentList`. Bare utility names resolve to Windows System32, with specific paths for Windows PowerShell and WinGet. An absolute .exe path is also accepted. Quote paths with spaces and escape quotes and backslashes in JSON. Use `&&` only between commands. The next command starts only if the previous one returns zero. The parser treats every `&&` as a separator, even inside quotes. Shell redirection, environment expansion and pipelines are unavailable in ordinary native commands. Use a fixed, noninteractive PowerShell command for a pipeline, as in the disk health example. Dynamic fields are disabled for common script hosts.

## Files and references

- Dashboard.xaml and Dashboard.xaml.cs implement the inventory window. Theme.xaml supplies shared dark styles.
- Inventory.cs and Inventory.ps1 read device information. LiveMetrics.cs samples activity. InventoryReport.cs builds CSV and HTML files.
- ToolkitActions.cs and SupportTools.cs implement the fixed support actions and their validation.

- `WindowsTroubleshootingToolkit.csproj` contains the WPF, build, resource and publish settings.
- `App.xaml` and `App.xaml.cs` define application startup.
- `MainWindow.xaml` and `MainWindow.xaml.cs` contain the complete layout, catalog, validation, execution and process controls.
- `tools.json` contains all 105 tools.

[Microsoft single-file deployment](https://learn.microsoft.com/dotnet/core/deploying/single-file/overview) · [Windows shutdown options](https://learn.microsoft.com/windows-server/administration/windows-commands/shutdown)
