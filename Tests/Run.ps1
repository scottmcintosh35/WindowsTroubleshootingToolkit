$ErrorActionPreference='Stop'
$source=Split-Path $PSScriptRoot
& "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive -File "$PSScriptRoot\Probes.ps1"
if ($LASTEXITCODE) {throw "Probe tests failed"}
$dest=Join-Path ([IO.Path]::GetTempPath()) ("ToolkitTest-"+[Guid]::NewGuid())
New-Item -ItemType Directory $dest | Out-Null
Copy-Item "$source\*.*","$PSScriptRoot\*.cs" -Destination $dest -Exclude Run.ps1
Push-Location $dest
try {
    dotnet build -c Release -p:StartupObject=WindowsTroubleshootingToolkit.MainWindow -p:OutputType=Exe -p:PublishSingleFile=false
    if ($LASTEXITCODE) {throw "Build failed"}
    dotnet .\bin\Release\net10.0-windows\WindowsTroubleshootingToolkit.dll
    if ($LASTEXITCODE) {throw "Tests failed"}
    Write-Output "Test files and renderings in $dest"
} finally {Pop-Location}
