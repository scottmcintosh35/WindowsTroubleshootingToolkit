<p align="center"><img src="./toolkit-icon.png" width="88" alt="Windows Troubleshooting Toolkit icon"></p>

# Windows Troubleshooting Toolkit 4.0.1

Troubleshoot a Windows PC from one place. Start with a symptom, review the evidence, then open the right tool. The toolkit includes **162 tools across 18 categories**, five diagnostic plans and 14 symptom guides.

**[Download portable Windows x64](https://github.com/scottmcintosh35/WindowsTroubleshootingToolkit/releases/download/v4.0.1/WindowsTroubleshootingToolkit-4.0.1-Portable-x64.zip)** · [Smaller x64 EXE](https://github.com/scottmcintosh35/WindowsTroubleshootingToolkit/releases/download/v4.0.1/WindowsTroubleshootingToolkit-4.0.1-x64.exe) · [Release notes and checksums](https://github.com/scottmcintosh35/WindowsTroubleshootingToolkit/releases/tag/v4.0.1) · [User guide and build instructions](./GUIDE.md)

![Toolkit 4.0 Home with 162 tools, two diagnostic shortcuts and a resizable console](./home.png)

## Get started

1. Extract the portable ZIP into a new folder and run **WindowsTroubleshootingToolkit.exe**. It includes everything it needs, so keep its files together. The smaller EXE requires the x64 [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). Both downloads are unsigned.
2. If upgrading, back up your customized `tools.json` and place a trusted copy beside the new executable before its first launch.
3. Choose **Diagnose this PC** for a read-only local assessment or **Health check** for a quick six-item snapshot. Choose **Diagnostics** in the sidebar to focus on a symptom.

## What's new in 4.0.1

- Runs on .NET 10.
- Event log checks no longer miss disk, app crash or shutdown errors when newer unrelated events fill the log.
- Office and USB checks finish much faster, and a slow check no longer holds up the others.
- Idle mapped drives and pending file changes alone no longer raise a warning.
- Cleanup has an optional scan of all file types in your Temp folder and its subfolders. Files must be at least 7 days old.
- Guided repair continues to the next step when Windows reports success with a restart required.
- Clearing a print queue reports any jobs that remain.
- Built-in tools always load, and `tools.json` now applies your changes on top. Removing an entry from the file no longer hides that tool.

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
| [![Cleanup scan and file preview controls](./cleanup.png)](./cleanup.png) | [![Local maintenance profile editor](./profiles.png)](./profiles.png) |
| Preview eligible files before confirming removal. Folder analysis and duplicate comparisons are read-only. | Save a sequence of local tools, review each change and compare health readings before and after a run. |

## Help desk workflow

- Save HTML reports or JSON snapshots, compare results over time, or export a ZIP with a ticket draft.
- Preview and edit the Zoho Desk summary before copying it. No ticket is submitted automatically.
- Use department profiles to specify expected settings, service names and authorized TCP endpoints. Keep these profiles private.
- Generate an asset QR code locally or look up a Windows error code.

## Safety and privacy

**Preview mode** shows catalog commands before execution. Diagnostic checks and explicitly approved live tests remain available. Command history and automatic update checks are opt-in. Exported results may contain identifiers, addresses, share paths and event messages. Review them before sharing.

Unavailable readings are marked **Unknown**. Permissions, hardware support and Windows editions vary. Read the [guide](./GUIDE.md) for limitations, settings, tests and build commands.
