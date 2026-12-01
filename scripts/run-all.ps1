# Starts SQL Server (Docker), the API, the Agent and the Angular dev server, each in its own window.
# Usage (from the repository root):  powershell -ExecutionPolicy Bypass -File scripts\run-all.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent

Write-Host 'Starting SQL Server...'
docker compose -f "$root\docker-compose.yml" up -d --wait   # returns when SQL Server is healthy
if ($LASTEXITCODE -ne 0) { throw 'docker compose failed - is Docker running?' }

if (-not (Test-Path "$root\web\node_modules")) {
    Write-Host 'Installing web dependencies (first run)...'
    Push-Location "$root\web"; npm ci; Pop-Location
}

Start-Process powershell -ArgumentList '-NoExit', '-Command', "`$host.UI.RawUI.WindowTitle='FieldOps API'; dotnet run --project '$root\src\FieldOps.Api' --urls http://localhost:5199"
Start-Process powershell -ArgumentList '-NoExit', '-Command', "`$host.UI.RawUI.WindowTitle='FieldOps Agent'; dotnet run --project '$root\src\FieldOps.Agent'"
Start-Process powershell -ArgumentList '-NoExit', '-Command', "`$host.UI.RawUI.WindowTitle='FieldOps Web'; Set-Location '$root\web'; npx ng serve"

Write-Host ''
Write-Host 'Services are starting (the first start takes a minute):'
Write-Host '  Web UI : http://localhost:4200   (dispatcher1 / Disp@12345, tech1 / Tech@12345)'
Write-Host '  API    : http://localhost:5199/health'
Write-Host '  Agent  : http://localhost:5300/health'
Write-Host 'Send a test event with:  powershell -File scripts\send-event.ps1'
