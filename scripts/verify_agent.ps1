<#
.SYNOPSIS
    Gate de vérification automatisée Apsil Agent (.NET 10 LTS).
    Vérifie : isolation src/ vs restricted/, invariants sécurité, zéro unsafe, build 0 warning
    (public-local & full-lab), tests + SafetyAudit, scan binaire public-local, --print-capabilities, budget LOC.
#>
param(
    [ValidateSet("both", "public-local", "full-lab")]
    [string]$Profile = "public-local",
    [switch]$Package,
    [switch]$SkipLocCheck,
    [int]$MaxFileLoc = 650
)

$ErrorActionPreference = "Stop"

$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$RepoRoot = if (Test-Path (Join-Path $ScriptDir "src")) { $ScriptDir } else { Split-Path -Parent $ScriptDir }
if (-not (Test-Path (Join-Path $RepoRoot "src"))) {
    throw "Impossible de localiser la racine du dépôt (dossier src/ introuvable depuis $ScriptDir)."
}

$PropsPath = Join-Path $RepoRoot "Directory.Build.props"
$AgentVersion = "0.0.0"
if (Test-Path $PropsPath) {
    [xml]$PropsXml = Get-Content -Path $PropsPath -Raw -Encoding UTF8
    $AgentVersion = ($PropsXml.Project.PropertyGroup.Version | Select-Object -First 1).Trim()
}

Write-Host "==================================================================" -ForegroundColor Cyan
Write-Host " Apsil Agent v$AgentVersion — Automated Verification Gate" -ForegroundColor Cyan
Write-Host " RepoRoot : $RepoRoot" -ForegroundColor Cyan
Write-Host " Profile  : $Profile | Package=$Package" -ForegroundColor Cyan
Write-Host "==================================================================" -ForegroundColor Cyan

# 1. Static Source Isolation & Security Scan
Write-Host "`n[1/6] Audit statique isolation & sécurité (src/)..." -ForegroundColor Yellow

$ForbiddenIsolation = @(
    "restricted",
    "FEATURE_LIVE_RELAY",
    "FEATURE_UPLOAD_30HZ",
    "FEATURE_DEBRIEF_SHARE",
    "LiveRelaySink",
    "ExtensionBootstrap",
    "FullLabExtension",
    "ApsilFullLab",
    "DebugProbeRecorder",
    "LabAccessGate",
    "LiveTacticalConsoleForm",
    ".apdebrief"
)

$ForbiddenSecurity = @(
    ("Trigger" + "Game" + "Action"),
    ("Open" + "Process"),
    ("ReadProcess" + "Memory"),
    ("WriteProcess" + "Memory"),
    ("VirtualAlloc" + "Ex"),
    ("CreateRemote" + "Thread"),
    ("SetWindows" + "HookEx"),
    ("NtReadVirtual" + "Memory"),
    ("Registry." + "CurrentUser"),
    ("Registry." + "LocalMachine"),
    ("Registry." + "SetValue"),
    ("require" + "Administrator")
)

$SrcCsFiles = Get-ChildItem -Path (Join-Path $RepoRoot "src") -Recurse -Filter "*.cs" -File
foreach ($f in $SrcCsFiles) {
    $txt = [System.IO.File]::ReadAllText($f.FullName, [System.Text.Encoding]::UTF8)
    foreach ($tok in $ForbiddenIsolation) {
        if ($txt.IndexOf($tok, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
            throw "ISOLATION FAIL: token interdit '$tok' trouvé dans $($f.FullName)"
        }
    }
    if ($txt -cmatch "(?<!Enable)DebriefShare") {
        throw "ISOLATION FAIL: token interdit 'DebriefShare' trouvé dans $($f.FullName)"
    }
    foreach ($sec in $ForbiddenSecurity) {
        if ($txt.IndexOf($sec, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
            throw "SECURITY FAIL: symbole interdit '$sec' trouvé dans $($f.FullName)"
        }
    }
}

$BuildFiles = Get-ChildItem -Path $RepoRoot -Recurse -Include "*.csproj","Directory.Build.props" -File -ErrorAction SilentlyContinue
foreach ($bf in $BuildFiles) {
    $btxt = [System.IO.File]::ReadAllText($bf.FullName, [System.Text.Encoding]::UTF8)
    if ($btxt -match "<AllowUnsafeBlocks>\s*true\s*</AllowUnsafeBlocks>") {
        throw "SAFETY FAIL: AllowUnsafeBlocks=true détecté dans $($bf.FullName) (interdit)"
    }
}
Write-Host "  [PASS] Isolation src/ et invariants sécurité OK ($($SrcCsFiles.Count) fichiers scannés)." -ForegroundColor Green

# 2. Check .NET SDK availability if SDK-style csproj exists
$HasCsproj = ($BuildFiles | Where-Object { $_.Extension -eq ".csproj" }).Count -gt 0
if ($HasCsproj) {
    $dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if (-not $dotnetCmd) {
        throw "dotnet CLI introuvable. Installez le SDK .NET 10 (x64)."
    }
    $sdks = & dotnet --list-sdks
    Write-Host "  [Info] .NET SDKs détectés : $($sdks -join ', ')" -ForegroundColor DarkGray
}

$ProfilesToRun = if ($Profile -eq "both") { @("public-local", "full-lab") } else { @($Profile) }

# 3. Build + Tests for each requested profile
$StepIdx = 2
foreach ($prof in $ProfilesToRun) {
    Write-Host "`n[$StepIdx/6] Build & Tests (Profile=$prof)..." -ForegroundColor Yellow
    & powershell -ExecutionPolicy Bypass -File (Join-Path $RepoRoot "build.ps1") -Profile $prof
    if ($LASTEXITCODE -ne 0) { throw "build.ps1 failed for $prof" }

    & powershell -ExecutionPolicy Bypass -File (Join-Path $RepoRoot "run_tests.ps1") -Profile $prof
    if ($LASTEXITCODE -ne 0) { throw "run_tests.ps1 failed for $prof" }
    Write-Host "  [PASS] Build (0 warning) + Tests PASS pour $prof." -ForegroundColor Green
    $StepIdx++
}

function Invoke-AgentCapabilities {
    param([string]$ExePath)
    $tmpOut = [IO.Path]::GetTempFileName()
    try {
        $proc = Start-Process -FilePath $ExePath -ArgumentList "--print-capabilities" -NoNewWindow -Wait -PassThru -RedirectStandardOutput $tmpOut
        if ($proc.ExitCode -ne 0) {
            return "EXIT_$($proc.ExitCode)"
        }
        return ([IO.File]::ReadAllText($tmpOut, [Text.Encoding]::UTF8) -replace "\r?\n", " ").Trim()
    }
    finally {
        if (Test-Path $tmpOut) { Remove-Item -Path $tmpOut -Force -ErrorAction SilentlyContinue }
    }
}

# 4. Binary symbol isolation & --print-capabilities check
Write-Host "`n[4/6] Vérification binaire & --print-capabilities..." -ForegroundColor Yellow
$BinDir = Join-Path $RepoRoot "bin"

if ($ProfilesToRun -contains "public-local") {
    $PubBinDir = Join-Path $BinDir "public-local"
    $PubExe = Join-Path $PubBinDir "ApsilAgent.exe"
    $PubDll = Join-Path $PubBinDir "ApsilAgent.dll"
    $CoreDll = Join-Path $PubBinDir "ApsilAgent.Core.dll"
    if (-not (Test-Path $PubExe)) { throw "ApsilAgent.exe introuvable à $PubExe" }
    if (-not (Test-Path $PubDll)) { throw "ApsilAgent.dll introuvable à $PubDll" }
    if (-not (Test-Path $CoreDll)) { throw "ApsilAgent.Core.dll introuvable à $CoreDll" }

    $BinPattern = "FullLabExtension|ApsilFullLab|ExtensionBootstrap|LiveRelaySink|DebugProbeRecorder|LabAccessGate|LiveTacticalConsoleForm|FEATURE_LIVE_RELAY|FEATURE_UPLOAD_30HZ|FEATURE_DEBRIEF_SHARE|(?<!Enable)(?:Upload30Hz|DebriefShare)|\.apdebrief"
    $DevPathPattern = "(?i)(?:[a-z]:[\\/]Users[\\/]|/home/[^/\s]+/|/Users/[^/\s]+/)"
    foreach ($target in @($PubExe, $PubDll, $CoreDll)) {
        $bytes = [System.IO.File]::ReadAllBytes($target)
        $views = @(
            @{ Name = "ASCII"; Text = [System.Text.Encoding]::ASCII.GetString($bytes) },
            @{ Name = "UTF16LE-even"; Text = [System.Text.Encoding]::Unicode.GetString($bytes, 0, $bytes.Length - ($bytes.Length % 2)) }
        )
        if ($bytes.Length -gt 2) {
            $oddLen = $bytes.Length - 1
            $oddLen = $oddLen - ($oddLen % 2)
            $views += @{ Name = "UTF16LE-odd"; Text = [System.Text.Encoding]::Unicode.GetString($bytes, 1, $oddLen) }
        }
        foreach ($v in $views) {
            if ($v.Text -cmatch $BinPattern) {
                throw "BINARY LEAK FAIL: symbole Lab trouvé dans $target ($($Matches[0]), $($v.Name))"
            }
            if ($v.Text -match $DevPathPattern) {
                throw "BINARY PATH LEAK FAIL: chemin développeur trouvé dans $target ($($Matches[0]), $($v.Name))"
            }
        }
    }
    $capOut = Invoke-AgentCapabilities -ExePath $PubExe
    Write-Host "  [Capabilities public-local] $capOut" -ForegroundColor Cyan
    if ($capOut -notmatch "profile=public-local" -or $capOut -notmatch "liveRelay=False") {
        throw "Capabilities public-local invalides: $capOut"
    }
}

if ($ProfilesToRun -contains "full-lab") {
    $LabExe = Join-Path (Join-Path $BinDir "full-lab") "ApsilAgent-lab.exe"
    if (-not (Test-Path $LabExe)) { throw "ApsilAgent-lab.exe introuvable à $LabExe" }
    $capLab = Invoke-AgentCapabilities -ExePath $LabExe
    Write-Host "  [Capabilities full-lab]     $capLab" -ForegroundColor Cyan
    if ($capLab -notmatch "profile=full-lab" -or $capLab -notmatch "liveRelay=True") {
        throw "Capabilities full-lab invalides: $capLab"
    }
}
Write-Host "  [PASS] Binaires propres et capabilities conformes." -ForegroundColor Green

# 5. LOC Budget Hygiene Check
Write-Host "`n[5/6] Contrôle hygiène taille fichiers (seuil $MaxFileLoc LOC)..." -ForegroundColor Yellow
if (-not $SkipLocCheck) {
    $LegacyExempt = @(
        "BinaryDeltaReplaySink.cs",
        "ProtoWireDecoder.cs",
        "LiveProtoCodec.cs",
        "ProtoModels.cs",
        "DisplayInfoParser.cs",
        "WinRtDisplayInfoOcrEngine.cs",
        "LiveRelaySink.cs",
        "DebugProbeRecorder.cs",
        "MiniCnnModel.cs"
    )
    $AllProdCs = @()
    $AllProdCs += Get-ChildItem -Path (Join-Path $RepoRoot "src") -Recurse -Filter "*.cs" -File
    if (Test-Path (Join-Path $RepoRoot "restricted")) {
        $AllProdCs += Get-ChildItem -Path (Join-Path $RepoRoot "restricted") -Recurse -Filter "*.cs" -File
    }
    $Oversized = @()
    foreach ($f in $AllProdCs) {
        $loc = (Get-Content -Path $f.FullName).Count
        if ($loc -gt $MaxFileLoc) {
            $isExempt = $LegacyExempt -contains $f.Name
            $tag = if ($isExempt) { "[LEGACY-EXEMPT]" } else { "[WARN-OVERSIZE]" }
            $rel = $f.FullName.Substring($RepoRoot.Length + 1)
            Write-Host ("  {0} {1,5} LOC | {2}" -f $tag, $loc, $rel) -ForegroundColor $(if ($isExempt) { "DarkGray" } else { "Yellow" })
            if (-not $isExempt) { $Oversized += $rel }
        }
    }
    if ($Oversized.Count -eq 0) {
        Write-Host "  [PASS] Aucun fichier non-exempté > $MaxFileLoc LOC." -ForegroundColor Green
    } else {
        Write-Host "  [INFO] $($Oversized.Count) fichier(s) non-exempté(s) > $MaxFileLoc LOC (seuil indicatif non bloquant) : $($Oversized -join ', ')" -ForegroundColor Yellow
    }
}

# 6. Optional Release & Tester Packaging
if ($Package) {
    Write-Host "`n[6/6] Packaging release & testeur..." -ForegroundColor Yellow
    if ($ProfilesToRun -contains "public-local") {
        & powershell -ExecutionPolicy Bypass -File (Join-Path $RepoRoot "package_release.ps1")
        if ($LASTEXITCODE -ne 0) { throw "package_release.ps1 failed" }
    }
    if ($ProfilesToRun -contains "full-lab") {
        & powershell -ExecutionPolicy Bypass -File (Join-Path $RepoRoot "package_tester.ps1") -Profile full-lab
        if ($LASTEXITCODE -ne 0) { throw "package_tester.ps1 failed" }
    }
    Write-Host "  [PASS] Archives dist/ générées et auditées." -ForegroundColor Green
} else {
    Write-Host "`n[6/6] Packaging ignoré (ajoutez -Package pour générer les ZIPs dist/)." -ForegroundColor DarkGray
}

Write-Host "`n==================================================================" -ForegroundColor Green
Write-Host " VERIFY_AGENT PASS (v$AgentVersion) — Zéro warning, Zéro leak, Tests 100% verts" -ForegroundColor Green
Write-Host "==================================================================" -ForegroundColor Green
