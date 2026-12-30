param(
    [ValidateSet("public-local", "full-lab")]
    [string]$Profile = "public-local",
    [switch]$Rebuild
)

$ErrorActionPreference = "Stop"

$RepoRoot = $PSScriptRoot
$ExeName = if ($Profile -eq "full-lab") { "ApsilAgent-lab.exe" } else { "ApsilAgent.exe" }
$AppExe = Join-Path $RepoRoot ("bin\" + $Profile + "\" + $ExeName)
$BuildScript = Join-Path $RepoRoot "build.ps1"

if ($Rebuild -or -not (Test-Path $AppExe)) {
    Write-Host "Building $ExeName ($Profile)..." -ForegroundColor Cyan
    & $BuildScript -Profile $Profile
}

if (-not (Test-Path $AppExe)) {
    throw "Expected executable not found after build: $AppExe"
}

Write-Host "Launching $ExeName ($Profile, standard user mode, zero admin)..." -ForegroundColor Green
Start-Process -FilePath $AppExe -WorkingDirectory $RepoRoot
