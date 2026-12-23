<p align="center"><img src="./toolkit-icon.png" width="96" alt="Windows Troubleshooting Toolkit"></p>

# Windows Troubleshooting Toolkit 3.0.0

162 tools across 18 categories for Windows x64. Built with .NET 8 and WPF.

[Download portable x64](https://github.com/scottmcintosh35/WindowsTroubleshootingToolkit/releases/download/v3.0.0/WindowsTroubleshootingToolkit-3.0.0-Portable-x64.zip) · [Download x64 EXE](https://github.com/scottmcintosh35/WindowsTroubleshootingToolkit/releases/download/v3.0.0/WindowsTroubleshootingToolkit-3.0.0-x64.exe) · [Releases](https://github.com/scottmcintosh35/WindowsTroubleshootingToolkit/releases) · [User guide and build instructions](./GUIDE.md)

![Toolkit home with sidebar, preview mode and resizable console](./home.png)

## Get started

Extract the portable ZIP to a new folder and launch WindowsTroubleshootingToolkit.exe. The standalone EXE requires the x64 .NET 8 Desktop Runtime. Back up your customized tools.json and place a copy next to the executable before starting. Only use catalogs from a trusted source.

Start with **Health check** for a read-only local snapshot. Use **Preview mode** to inspect catalog commands before running them. Choose **Standard** to simplify the view. Windows still controls permissions.

## Cleanup and storage

Scan eligible temporary files, cached thumbnails and crash dumps. Review the list before confirming permanent removal. Folder analysis and duplicate matching are read-only.

![Cleanup and storage controls](./cleanup.png)

## Maintenance profiles

Save selected local steps in order. Review each change and compare health readings before and after the run. The sequence stops on cancellation or a nonzero exit code.

![Profile editor](./profiles.png)

## Privacy

Command history and automatic GitHub update checks are opt-in. Reports and console output can contain identifiers. Review details before sharing. See the [guide](./GUIDE.md) for settings, supported tools and limitations.
