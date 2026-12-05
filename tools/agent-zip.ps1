# Hallow NAS - the agent's own release zip: HallowNAS-agent-<version>.zip next to this repo's README, with the agent folder's files
# (server.js, lib, Dockerfile, docker-compose.yml, .env.example, package.json, README) - never its tests, data, config (the admin
# token) or node_modules. The version comes from agent\package.json. Forward slashes inside, so it unzips the same on the NAS.
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\agent-zip.ps1
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$agent = Join-Path $repo 'agent'
$ver = ((Get-Content (Join-Path $agent 'package.json') -Raw) | ConvertFrom-Json).version -replace '\.0$', ''
$out = Join-Path $repo "HallowNAS-agent-$ver.zip"
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
if (Test-Path $out) { Remove-Item $out -Force }
$skip = @('test', 'data', 'config', 'node_modules', 'smart')
$files = Get-ChildItem $agent -Recurse -File -Force | Where-Object {
    $rel = $_.FullName.Substring($agent.Length + 1)
    $top = $rel.Split([char[]]@('\', '/'))[0]
    -not ($skip -contains $top) -and $_.Name -ne '.env' -and $_.Name -notlike '*.log'
}
$zip = [System.IO.Compression.ZipFile]::Open($out, 'Create')
try {
    foreach ($f in $files) {
        $rel = $f.FullName.Substring($agent.Length + 1).Replace('\', '/')
        [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $f.FullName, "hallow-nas-agent/$rel", 'Optimal')
    }
} finally { $zip.Dispose() }
$names = $files | ForEach-Object { $_.FullName.Substring($agent.Length + 1).Replace('\', '/') }
Write-Host "Made $out ($($files.Count) files): $($names -join ', ')"
