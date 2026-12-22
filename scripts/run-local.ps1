param([switch]$NoBrowser)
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
    if (-not $env:ASPNETCORE_ENVIRONMENT) { $env:ASPNETCORE_ENVIRONMENT = 'Development' }
    $appArgs = @()
    if ($NoBrowser) { $appArgs += '--no-browser' }
    & dotnet run --project src/Dispatch.Api/Dispatch.Api.csproj -c Release -p:DispatchEmbedUi=true -- @appArgs
    if ($LASTEXITCODE -ne 0) { throw 'DISPATCH exited unsuccessfully.' }
} finally { Pop-Location }
