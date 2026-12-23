<p align="center"><img src="./toolkit-icon.png" width="88" alt="Windows Troubleshooting Toolkit icon"></p>

# Windows Troubleshooting Toolkit 4.3.0

Troubleshoot a Windows PC from one place. Start with a symptom, review the evidence, then open the right tool. The toolkit includes **167 tools across 18 categories**, five diagnostic plans and 14 symptom guides.

**[Download portable Windows x64](https://github.com/scottmcintosh35/WindowsTroubleshootingToolkit/releases/download/v4.3.0/WindowsTroubleshootingToolkit-4.3.0-Portable-x64.zip)** · [Smaller x64 EXE](https://github.com/scottmcintosh35/WindowsTroubleshootingToolkit/releases/download/v4.3.0/WindowsTroubleshootingToolkit-4.3.0-x64.exe) · [Release notes and checksums](https://github.com/scottmcintosh35/WindowsTroubleshootingToolkit/releases/tag/v4.3.0) · [User guide and build instructions](./GUIDE.md)

![Toolkit Home with 167 tools, two diagnostic shortcuts and a resizable console](./home.png)

## Get started

1. Extract the portable ZIP into a new folder and run **WindowsTroubleshootingToolkit.exe**. It includes everything it needs, so keep its files together. The smaller EXE requires the x64 [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). Both downloads are unsigned.
2. If upgrading, back up your customized `tools.json` and place a trusted copy beside the new executable before its first launch.
3. Choose **Diagnose this PC** for a read-only local assessment or **Health check** for a quick six-item snapshot. Choose **Diagnostics** in the sidebar to focus on a symptom.

## What's new in 4.3.0

- **What changed** lists recent Windows updates, drivers, programs, new services, restarts and crashes on this PC by day. Use it when something worked last week and does not work now.
- Look back 7, 14, 30 or 90 days, filter by type, search, and export the list. Routine items such as virus definitions start hidden.
- It only reads, and it does not need administrator rights. Open it from the sidebar, or use the card under Help Desk.

See the [guide](./GUIDE.md) for details and limits, and the [4.2.0 notes](https://github.com/scottmcintosh35/WindowsTroubleshootingToolkit/releases/tag/v4.2.0) for the remote health check.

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

### See what changed

Find the day a problem began, then look at the items just before it.

![What changed window for a sample PC, showing a display driver update the evening before an app began crashing](./screenshots/what-changed.png)

### Check another PC

Enter a PC name to read its health without interrupting the user. Items to review are listed first.

![Remote health check of a sample PC, with low drive space, a pending restart and a stopped print spooler to review](./screenshots/remote-health.png)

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
