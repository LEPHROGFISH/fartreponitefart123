param([string]$Game, [switch]$Remove)
$ErrorActionPreference = 'Stop'
$exe = 'Build and Fight.exe'
$files = Join-Path $PSScriptRoot 'files'

function Test-Game($dir) { $dir -and (Test-Path -LiteralPath (Join-Path $dir $exe)) }

function Find-Game {
    $running = Get-Process -Name 'Build and Fight' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($running -and $running.Path) { return Split-Path $running.Path }
    $roots = "$env:USERPROFILE\Downloads", "$env:USERPROFILE\Desktop", "$env:USERPROFILE\Documents", $env:LOCALAPPDATA, 'C:\Games', 'D:\Games'
    foreach ($root in $roots | Where-Object { Test-Path -LiteralPath $_ }) {
        $hit = Get-ChildItem -LiteralPath $root -Filter $exe -Recurse -Depth 4 -File -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($hit) { return $hit.DirectoryName }
    }
}

if (-not $Game) { $Game = Find-Game }
if (-not (Test-Game $Game)) {
    Add-Type -AssemblyName System.Windows.Forms
    $pick = New-Object System.Windows.Forms.FolderBrowserDialog
    $pick.Description = "Pick the folder that has '$exe' in it"
    if ($pick.ShowDialog() -ne 'OK') { Write-Host 'Cancelled.'; exit 1 }
    $Game = $pick.SelectedPath
}
if (-not (Test-Game $Game)) { Write-Host "'$exe' is not in $Game"; exit 1 }
if (Get-Process -Name 'Build and Fight' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq (Join-Path $Game $exe) }) { Write-Host 'Close the game first, then run this again.'; exit 1 }

if ($Remove) {
    foreach ($f in 'winhttp.dll', 'BepInEx\plugins\CheatMenu.dll') {
        $p = Join-Path $Game $f
        if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p }
    }
    Write-Host "Cheat menu removed from $Game"
} else {
    Get-ChildItem -LiteralPath $files -Force | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $Game -Recurse -Force }
    Get-ChildItem -LiteralPath $Game -Recurse -File | Unblock-File
    Write-Host "Installed to $Game"
    Write-Host 'Start the game, and press F1.'
}
