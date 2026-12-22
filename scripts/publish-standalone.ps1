param([ValidateSet('win-x64', 'linux-x64', 'osx-arm64', 'osx-x64')][string]$Runtime = 'win-x64')
$ErrorActionPreference = 'Stop'
$repoDir = Split-Path -Parent $PSScriptRoot
Push-Location $repoDir
try {
    & python scripts/prepare-frame.py
    if ($LASTEXITCODE -ne 0) { throw 'FRAME package build failed.' }
    & npm --prefix src/Dispatch.Web ci --no-audit --no-fund
    if ($LASTEXITCODE -ne 0) { throw 'npm ci failed.' }
    & npm --prefix src/Dispatch.Web run build
    if ($LASTEXITCODE -ne 0) { throw 'Frontend build failed.' }
    & dotnet publish src/Dispatch.Api/Dispatch.Api.csproj -c Release -r $Runtime -p:DispatchStandalone=true -o "artifacts/$Runtime"
    if ($LASTEXITCODE -ne 0) { throw 'Standalone publish failed.' }
    Write-Host "DISPATCH is ready in artifacts/$Runtime. Start DispatchDesktop.exe (or Dispatch) to open the app."
} finally { Pop-Location }
