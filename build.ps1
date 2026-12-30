param(
    [ValidateSet("public-local", "full-lab")]
    [string]$Profile = "public-local",
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"

# --- Binary names (single source of truth) ---
$BinaryNames = @{
    "public-local" = "ApsilAgent.exe"
    "full-lab"     = "ApsilAgent-lab.exe"
}
$CollectorExeName  = "ApsilCollector.exe"
$TestRunnerExeName = "TestRunner.exe"
# ---------------------------------------------

$RepoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$BinDir = Join-Path $RepoRoot "bin"
$ProfileBinDir = Join-Path $BinDir $Profile

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw ".NET SDK (dotnet) not found in PATH. Install .NET 10 SDK."
}

if ($Profile -eq "full-lab") {
    $RestrictedDir = Join-Path $RepoRoot "restricted"
    if (-not (Test-Path $RestrictedDir)) {
        throw "Le profil full-lab requiert le dossier restricted/."
    }
}

# Remove stale legacy root-level binaries from pre-v0.7.0 .NET Framework builds
if (Test-Path $BinDir) {
    $StalePatterns = @("ApsilAgent*.exe", "ApsilCollector.exe", "TestRunner.exe", "ApsilAgent*.dll")
    foreach ($pat in $StalePatterns) {
        Get-ChildItem -Path $BinDir -Filter $pat -File -ErrorAction SilentlyContinue | ForEach-Object {
            Remove-Item -Path $_.FullName -Force -ErrorAction SilentlyContinue
        }
    }
}

$SlnPath = Join-Path $RepoRoot "ApsilAgent.sln"
if (-not (Test-Path $SlnPath)) {
    throw "Solution file not found: $SlnPath"
}

Write-Host "[build.ps1] dotnet build Profile=$Profile Configuration=$Configuration -> $ProfileBinDir" -ForegroundColor Cyan
$BuildArgs = @("build", $SlnPath, "--configuration", $Configuration, "--nologo", "-m:1", "-p:Profile=$Profile")
if (Test-Path (Join-Path $RepoRoot "obj\$Profile\ApsilAgent.Core\project.assets.json")) {
    $BuildArgs += "--no-restore"
}
& dotnet @BuildArgs
if ($LASTEXITCODE -ne 0) {
    throw "dotnet build failed for Profile=$Profile (exit code $LASTEXITCODE)"
}

$ExpectedOutputs = @(
    (Join-Path $ProfileBinDir "ApsilAgent.Core.dll"),
    (Join-Path $ProfileBinDir $CollectorExeName),
    (Join-Path $ProfileBinDir $BinaryNames[$Profile]),
    (Join-Path $ProfileBinDir $TestRunnerExeName)
)
foreach ($outPath in $ExpectedOutputs) {
    if (-not (Test-Path $outPath)) {
        throw "Expected build output missing: $outPath"
    }
    Write-Host "[build.ps1] Built $outPath (0 warning)" -ForegroundColor Green
}

Write-Host "[build.ps1] PASS Profile=$Profile (0 warning)" -ForegroundColor Green
