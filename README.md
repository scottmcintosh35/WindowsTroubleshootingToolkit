<p align="center">
  <img src="./toolkit-icon.png" width="100" alt="Blue toolbox with a diagnostic pulse">
</p>

<h1 align="center">Windows Troubleshooting Toolkit</h1>

<p align="center">105 tools &nbsp; · &nbsp; 13 categories &nbsp; · &nbsp; Windows x64 &nbsp; · &nbsp; .NET 8 WPF</p>

<p align="center">
  <strong><a href="https://github.com/scottmcintosh35/WindowsTroubleshootingToolkit/releases/download/v1.5.0/WindowsTroubleshootingToolkit-1.5.exe">Download EXE v1.5.0</a></strong> (requires .NET 8 Desktop Runtime x64)<br>
  <strong><a href="https://github.com/scottmcintosh35/WindowsTroubleshootingToolkit/releases/download/v1.5.0/WindowsTroubleshootingToolkit-1.5-Portable-x64.zip">Download portable v1.5.0 for Windows x64</a></strong>
  &nbsp; · &nbsp; <a href="https://github.com/scottmcintosh35/WindowsTroubleshootingToolkit/releases/tag/v1.5.0">Release notes &amp; checksums</a>
  &nbsp; · &nbsp; <a href="./GUIDE.md">User guide</a>
</p>

Find a Windows troubleshooting tool by name, description or command. Select a card to run it, open a Windows console or fill in just the fields it needs. Follow the output as it arrives and copy it into a support ticket.

![Tool search, category navigation and the resizable output console](./main.png)

## Run the portable edition

1. Download the **portable x64 ZIP** above. It includes the .NET runtime.
2. Right-click the ZIP, select **Extract All**, and choose a new folder. Keep the extracted files together.
3. Open **WindowsTroubleshootingToolkit.exe**. Start with standard access. Use **Restart as Admin** when a trusted tool marked **ADMIN** requires it.

Try **Ping a device** with the default loopback address, or press **Ctrl+D** for local system information. Drag the divider above the console to resize it. Double-click the divider to reset it.

## System dashboard

Watch processor use, memory, disk activity and uptime while a command runs. Search the hardware, network and software lists, copy individual values, or export a complete HTML or CSV report. Press **F5** to refresh the inventory.

![System dashboard showing usage charts and sample PC inventory](./dash.png)

*The screenshot uses sample data. Available readings depend on Windows permissions and hardware support.*

## Support tools

| Printer troubleshooting | Remote support |
| --- | --- |
| [![Printer diagnostics and queue tools](./printers.png)](./printers.png) | [![Remote support tools for a selected PC](./remote.png)](./remote.png) |
| Check connectivity, print a test page, manage the queue or open classic Devices and Printers. | Open Remote Desktop or Quick Assist and inspect a selected PC with Windows management consoles. |

The catalog also covers networking, storage, power, Windows repair, certificates, Group Policy and domain diagnostics. Some consoles require optional Windows features or RSAT.

## Before running repairs

- Use remote tools only on computers you are authorized to manage. Check the target and command before confirming a change. **Stop Process** cannot undo completed actions.
- The app reads [tools.json](./tools.json) beside the executable. Treat it like executable code. Only elevate a trusted copy in a protected folder.
- Review reports before sharing. They can include account names, service tags, network addresses and installed software.

## Build from source

Install the [Windows x64 .NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). From the repository root in PowerShell, run

```powershell
dotnet build -c Release
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o .\bin\portable-x64
```

See the [user and deployment guide](./GUIDE.md) for catalog customization, command validation, upgrade behavior and deployment options.
