$ErrorActionPreference='Stop'
$source=Split-Path $PSScriptRoot
$dest=Join-Path ([IO.Path]::GetTempPath()) ("ToolkitTest-"+[Guid]::NewGuid())
New-Item -ItemType Directory $dest | Out-Null
Copy-Item "$source\*.*","$PSScriptRoot\*.cs" -Destination $dest -Exclude Run.ps1
Push-Location $dest
try {
    dotnet build -c Release -p:StartupObject=WindowsTroubleshootingToolkit.MainWindow -p:OutputType=Exe -p:PublishSingleFile=false
    if ($LASTEXITCODE) {throw "Build failed"}
    dotnet .\bin\Release\net8.0-windows\WindowsTroubleshootingToolkit.dll
    if ($LASTEXITCODE) {throw "Tests failed"}
    Write-Output "Test files and renderings in $dest"
} finally {Pop-Location}
