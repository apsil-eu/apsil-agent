param(
    [ValidateSet("public-local", "full-lab")]
    [string]$Profile = "public-local",
    [switch]$LiveSmoke,
    [string]$Filter = "",
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"

$RepoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$ProfileBinDir = Join-Path (Join-Path $RepoRoot "bin") $Profile
$OutExe = Join-Path $ProfileBinDir "TestRunner.exe"

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw ".NET SDK (dotnet) not found in PATH. Install .NET 10 SDK."
}

if ($Profile -eq "full-lab") {
    $RestrictedDir = Join-Path $RepoRoot "restricted"
    if (-not (Test-Path $RestrictedDir)) {
        throw "Le profil full-lab requiert le dossier restricted/."
    }
}

$TestProj = Join-Path $RepoRoot "ApsilAgent.Tests.csproj"
if (-not (Test-Path $TestProj)) {
    throw "Test project not found: $TestProj"
}

Write-Host "[Build] dotnet build ApsilAgent.Tests.csproj (Profile=$Profile Configuration=$Configuration)..."
$BuildArgs = @("build", $TestProj, "--configuration", $Configuration, "--nologo", "-m:1", "-p:Profile=$Profile")
if (Test-Path (Join-Path $RepoRoot "obj\$Profile\ApsilAgent.Tests\project.assets.json")) {
    $BuildArgs += "--no-restore"
}
& dotnet @BuildArgs
if ($LASTEXITCODE -ne 0) {
    throw "dotnet build failed with exit code $LASTEXITCODE"
}

if (-not (Test-Path $OutExe)) {
    throw "Test runner binary not found: $OutExe"
}

$SessionLog = Join-Path (Join-Path $RepoRoot "captures") "session.log"
if (Test-Path $SessionLog) {
    $ForbiddenRpc = ("Trigger" + "Game" + "Action")
    $LogContent = [System.IO.File]::ReadAllText($SessionLog, [System.Text.Encoding]::UTF8)
    if ($LogContent.IndexOf($ForbiddenRpc, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
        throw "Safety audit failed: captures\session.log contains forbidden RPC reference."
    }
    if ($LogContent.IndexOf("Bearer ", [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
        throw "Safety audit failed: captures\session.log leaked Bearer authorization token."
    }
    if ($LogContent.IndexOf("Passphrase=", [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
        throw "Safety audit failed: captures\session.log leaked Passphrase= value."
    }
    Write-Host "[Audit] captures\session.log passed static check."
}

Write-Host "[Run] Executing $OutExe (Profile=$Profile)..."
$RunnerArgs = @("--repo-root", $RepoRoot)
if ($LiveSmoke) {
    $RunnerArgs += "--live-smoke"
}
if (-not [string]::IsNullOrWhiteSpace($Filter)) {
    $RunnerArgs += "--filter"
    $RunnerArgs += $Filter
}

& $OutExe @RunnerArgs
$TestExit = $LASTEXITCODE
if ($TestExit -ne 0) {
    throw "TestRunner.exe failed with exit code $TestExit"
}
Write-Host "[Done] All automated tests passed (Profile=$Profile)."
