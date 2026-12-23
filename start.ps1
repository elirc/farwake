# Builds everything if needed and starts Farwake. Extra arguments go to the server, e.g. .\start.ps1 --Urls=http://0.0.0.0:5280
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
Push-Location client
if (-not (Test-Path node_modules)) { npm.cmd ci --no-audit --no-fund; if ($LASTEXITCODE) { exit $LASTEXITCODE } }
npm.cmd run build; if ($LASTEXITCODE) { exit $LASTEXITCODE }
Pop-Location
dotnet run --project src/Farwake.Server -c Release -- @args
exit $LASTEXITCODE
