$ErrorActionPreference='Stop'
$source=Split-Path $PSScriptRoot
$modules=$env:PSModulePath
try {
    $env:PSModulePath=$null
    & "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive -File "$PSScriptRoot\Probes.ps1"
} finally {$env:PSModulePath=$modules}
if ($LASTEXITCODE) {throw "Probe tests failed"}
$dest=Join-Path ([IO.Path]::GetTempPath()) ("ToolkitTest-"+[Guid]::NewGuid())
New-Item -ItemType Directory $dest | Out-Null
Copy-Item "$source\*.*","$PSScriptRoot\*.cs" -Destination $dest -Exclude Run.ps1
Push-Location $dest
try {
    dotnet build -c Release -p:StartupObject=WindowsTroubleshootingToolkit.MainWindow -p:OutputType=Exe -p:PublishSingleFile=false
    if ($LASTEXITCODE) {throw "Build failed"}
    # Both sides of this junction are disposable test fixtures.
    $fixtures=New-Item -ItemType Directory -Path "$dest\fixtures"
    $target=New-Item -ItemType Directory -Path "$dest\target"
    Set-Content "$target\keep.bin" 'fixture'
    try {
        New-Item -ItemType Junction -Path "$fixtures\redirect" -Target $target.FullName -ErrorAction Stop | Out-Null
    } catch {
        if ($env:GITHUB_ACTIONS -or $_.Exception -isnot [UnauthorizedAccessException] -and $_.Exception.HResult -ne -2147024891 -and $_.Exception.NativeErrorCode -ne 5) {throw}
        Write-Warning "SKIP junction fixture. The local account cannot create a junction."
    }
    dotnet .\bin\Release\net10.0-windows\WindowsTroubleshootingToolkit.dll
    if ($LASTEXITCODE) {throw "Tests failed"}
    Write-Output "Test files and renderings in $dest"
} finally {Pop-Location}
