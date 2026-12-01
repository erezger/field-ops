# Sends a test event to the Agent (as an external source would).
# Usage: powershell -File scripts\send-event.ps1 [-Title "..."] [-Priority High] [-Source manual-report]
param(
    [string]$Title = "Test event $(Get-Date -Format HH:mm:ss)",
    [string]$Description = 'Sent from scripts/send-event.ps1',
    [string]$Location = 'Haifa',
    [ValidateSet('Low', 'Normal', 'High', 'Critical')][string]$Priority = 'High',
    [string]$AgentUrl = 'http://localhost:5300',
    [string]$Source = 'manual-report',
    [string]$SourceKey = 'dev-source-key-manual'
)
$body = @{ title = $Title; description = $Description; location = $Location; priority = $Priority } | ConvertTo-Json
Invoke-RestMethod -Method Post -Uri "$AgentUrl/ingest/$Source" -Headers @{ 'X-Source-Key' = $SourceKey } `
    -ContentType 'application/json' -Body $body
