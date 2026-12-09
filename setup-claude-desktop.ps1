# Adds the spotify-playlists MCP server to Claude Desktop's config.
# Usage:  powershell -ExecutionPolicy Bypass -File .\setup-claude-desktop.ps1
$ErrorActionPreference = 'Stop'

$exe = Join-Path $PSScriptRoot 'publish\SpotifyMcp.exe'
if (-not (Test-Path $exe)) { Write-Host "Build first: $exe not found. Run build-and-run.bat." -ForegroundColor Red; exit 1 }

# Claude Desktop keeps its config in one of these places (normal installer / Microsoft Store).
$candidates = @(Join-Path $env:APPDATA 'Claude')
$candidates += Get-ChildItem (Join-Path $env:LOCALAPPDATA 'Packages') -Directory -Filter 'Claude*' -ErrorAction SilentlyContinue |
    ForEach-Object { Join-Path $_.FullName 'LocalCache\Roaming\Claude' }
$candidates += Join-Path $env:LOCALAPPDATA 'Claude'

$dir = $candidates | Where-Object { Test-Path (Join-Path $_ 'claude_desktop_config.json') } | Select-Object -First 1
if (-not $dir) { $dir = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1 }
if (-not $dir) {
    Write-Host "Couldn't find Claude Desktop's settings folder. Checked:" -ForegroundColor Red
    $candidates | ForEach-Object { Write-Host "  $_" }
    Write-Host "Open Claude Desktop > Settings > Developer > Edit Config once (that creates the file), then run this again."
    exit 1
}

$cfg = Join-Path $dir 'claude_desktop_config.json'
Write-Host "Config: $cfg"

if (Test-Path $cfg) {
    Copy-Item $cfg "$cfg.bak" -Force
    $raw = Get-Content $cfg -Raw
    $json = if ([string]::IsNullOrWhiteSpace($raw)) { [pscustomobject]@{} } else { $raw | ConvertFrom-Json }
} else {
    $json = [pscustomobject]@{}
}

if (-not $json.PSObject.Properties['mcpServers']) {
    $json | Add-Member -NotePropertyName mcpServers -NotePropertyValue ([pscustomobject]@{})
}
$json.mcpServers | Add-Member -NotePropertyName 'spotify-playlists' -Force -NotePropertyValue ([pscustomobject]@{
    command = $exe
    args    = @()
})

[IO.File]::WriteAllText($cfg, ($json | ConvertTo-Json -Depth 20))   # UTF-8 without BOM
Write-Host ''
Get-Content $cfg
Write-Host ''
Write-Host 'Done. Quit Claude Desktop from the tray icon and start it again.' -ForegroundColor Green
