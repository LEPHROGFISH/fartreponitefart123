<# : 
@echo off
rem Installs or updates the cheat menu. This one file is all a friend needs.
set "SELF=%~f0"
powershell -NoProfile -ExecutionPolicy Bypass -Command "Invoke-Expression ([IO.File]::ReadAllText($env:SELF))"
pause
exit /b
#>
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$repo = 'LEPHROGFISH/fartreponitefart123'
$work = Join-Path $env:TEMP ('cheatmenu-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    Write-Host 'Downloading the newest version...'
    $root = $null
    try {
        Invoke-WebRequest "https://codeload.github.com/$repo/zip/refs/heads/main" -OutFile "$work\mod.zip" -UseBasicParsing
        Expand-Archive "$work\mod.zip" "$work\mod"
        $root = (Get-ChildItem "$work\mod" -Directory | Select-Object -First 1).FullName
    } catch {
        # A private repo can't be downloaded anonymously. Git can, after you sign in to GitHub.
        if (Get-Command git -ErrorAction SilentlyContinue) {
            Write-Host 'Signing in to GitHub to reach the private repo...'
            $ErrorActionPreference = 'Continue'
            git clone --quiet --depth 1 "https://github.com/$repo.git" "$work\clone"
            $ok = $LASTEXITCODE -eq 0
            $ErrorActionPreference = 'Stop'
            if ($ok) { $root = "$work\clone" }
        }
    }
    if (-not $root) {
        Write-Host 'Could not download. If the repo is private, ask its owner to add you to it, and install Git (git-scm.com).'
        return
    }
    & powershell -NoProfile -ExecutionPolicy Bypass -File "$root\Install.ps1"
    if ($LASTEXITCODE -eq 0) { Write-Host "Version: $(Get-Content "$root\VERSION.txt")" }
} finally {
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
