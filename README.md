<p align="center"><img src="./toolkit-icon.png" width="88" alt="Windows Troubleshooting Toolkit icon"></p>

# Windows Troubleshooting Toolkit 4.1.0

Troubleshoot a Windows PC from one place. Start with a symptom, review the evidence, then open the right tool. The toolkit includes **165 tools across 18 categories**, five diagnostic plans and 14 symptom guides.

**[Download portable Windows x64](https://github.com/scottmcintosh35/WindowsTroubleshootingToolkit/releases/download/v4.1.0/WindowsTroubleshootingToolkit-4.1.0-Portable-x64.zip)** · [Smaller x64 EXE](https://github.com/scottmcintosh35/WindowsTroubleshootingToolkit/releases/download/v4.1.0/WindowsTroubleshootingToolkit-4.1.0-x64.exe) · [Release notes and checksums](https://github.com/scottmcintosh35/WindowsTroubleshootingToolkit/releases/tag/v4.1.0) · [User guide and build instructions](./GUIDE.md)

![Toolkit Home with 165 tools, two diagnostic shortcuts and a resizable console](./home.png)

## Get started

1. Extract the portable ZIP into a new folder and run **WindowsTroubleshootingToolkit.exe**. It includes everything it needs, so keep its files together. The smaller EXE requires the x64 [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). Both downloads are unsigned.
2. If upgrading, back up your customized `tools.json` and place a trusted copy beside the new executable before its first launch.
3. Choose **Diagnose this PC** for a read-only local assessment or **Health check** for a quick six-item snapshot. Choose **Diagnostics** in the sidebar to focus on a symptom.

## What's new in 4.1.0

- **Advanced cleanup** adds Chrome, Edge, Firefox and Teams caches, Windows Update downloads, old servicing logs and error reports. Passwords, cookies, history and bookmarks are kept, and an open app's cache is never touched.
- **Find large and old files** lists the largest files on the system drive and Downloads older than 90 days, for review only.
- **Profiles and Windows** shows the size of each user profile and can turn hibernation off or on.
- **Advanced DNS lookup** lets you choose the record type and server, and shows the query time.
- **DNS trace from root servers** follows a name down to the servers that hold it, like `dig +trace`.
- **PathPing packet loss** measures loss at each hop to any host.
- **Trace route** now looks up each host it finds.

See the [guide](./GUIDE.md) for details and limits, and the [4.0.1 notes](https://github.com/scottmcintosh35/WindowsTroubleshootingToolkit/releases/tag/v4.0.1) for earlier changes.

## Screenshots

These screenshots show the Windows app with sample readings. Open any image for a full-size view.

### Diagnose this PC

Review the highest-priority findings first. Each card explains what Windows reported and what to check next. **Find** takes you to a relevant tool. Repairs require a separate action.

![Local diagnostic results flag low free space and a pending restart, with a shortcut to Cleanup](./screenshots/diagnose-pc.png)

### Diagnose network

Compare a direct IP connection with DNS results, gateway replies and a live latency graph. The example shows a failed name lookup while the direct connection succeeds. The toolkit asks before starting live network, domain or share tests.

![Network diagnostics with latency graph, failed DNS lookup and successful direct connection](./screenshots/network.png)

### Troubleshoot by symptom

| Cannot print | Hardware |
| --- | --- |
| [![Stopped spooler, configured printer port and driver checks](./screenshots/printing.png)](./screenshots/printing.png) | [![RAM slots, SSD wear and Secure Boot readings](./screenshots/hardware.png)](./screenshots/hardware.png) |
| Check the spooler, queued jobs, ports and drivers before making a change. | Review memory, storage, firmware, power and connected devices where supported. |

### Cleanup and maintenance

| Cleanup and storage | Maintenance profiles |
| --- | --- |
| [![Cleanup categories with scan results and a file preview](./cleanup.png)](./cleanup.png) | [![Local maintenance profile editor](./profiles.png)](./profiles.png) |
| Scan first, choose categories, and review every file before confirming removal. Large file lists, folder analysis and duplicate comparisons are read-only. | Save a sequence of local tools, review each change and compare health readings before and after a run. |

## Help desk workflow

- Save HTML reports or JSON snapshots, compare results over time, or export a ZIP with a ticket draft.
- Preview and edit the Zoho Desk summary before copying it. No ticket is submitted automatically.
- Use department profiles to specify expected settings, service names and authorized TCP endpoints. Keep these profiles private.
- Generate an asset QR code locally or look up a Windows error code.

## Safety and privacy

**Preview mode** shows catalog commands before execution. Diagnostic checks and explicitly approved live tests remain available. Command history and automatic update checks are opt-in. Exported results may contain identifiers, addresses, share paths and event messages. Review them before sharing.

Unavailable readings are marked **Unknown**. Permissions, hardware support and Windows editions vary. Read the [guide](./GUIDE.md) for limitations, settings, tests and build commands.
