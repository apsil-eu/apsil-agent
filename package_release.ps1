param(
    [switch]$SkipBuild
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"

$RepoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$PropsPath = Join-Path $RepoRoot "Directory.Build.props"
if (-not (Test-Path $PropsPath)) {
    throw "Missing Directory.Build.props at $PropsPath"
}
[xml]$PropsXml = Get-Content -Path $PropsPath -Raw -Encoding UTF8
$RawVer = ($PropsXml.Project.PropertyGroup.Version | Select-Object -First 1).Trim()
if ($RawVer -notmatch '^\d+\.\d+\.\d+(\.\d+)?$') {
    throw "Invalid numeric version in Directory.Build.props: '$RawVer'"
}
$Version = "v$RawVer"
$StageName = "ApsilAgent_$Version"
$DistDir = Join-Path $RepoRoot "dist"
$StageDir = Join-Path $DistDir $StageName
$ZipPath = Join-Path $DistDir "$StageName.zip"

$RequiredFiles = @(
    "README.md",
    "README_START.txt",
    "QUICKSTART.md",
    "LICENSE",
    "CONTRIBUTING.md",
    "NOTICE.md",
    "SECURITY.md",
    "THIRD_PARTY_LICENSES.md",
    "config\client.example.json",
    "config\USER.cfg.example",
    "config\ocr_patterns.json",
    "models\ocr_mini_cnn_v4.bin",
    "models\ocr_mini_cnn_v1.bin"
)

foreach ($rel in $RequiredFiles) {
    $full = Join-Path $RepoRoot $rel
    if (-not (Test-Path $full)) {
        throw "Missing required release file: $full"
    }
}

if (Test-Path $StageDir) { Remove-Item -Path $StageDir -Recurse -Force }
if (Test-Path $ZipPath) { Remove-Item -Path $ZipPath -Force }
New-Item -ItemType Directory -Path $StageDir -Force | Out-Null

$PublishArgs = @(
    "publish",
    (Join-Path $RepoRoot "ApsilAgent.App.csproj"),
    "-c", "Release",
    "-r", "win-x64",
    "--self-contained", "false",
    "-p:Profile=public-local",
    "-o", $StageDir,
    "--nologo",
    "-m:1"
)
if (Test-Path (Join-Path $RepoRoot "obj\public-local\ApsilAgent.App\project.assets.json")) {
    $PublishArgs += "--no-restore"
}
if ($SkipBuild) {
    $PublishArgs += "--no-build"
}

Write-Host "[Package] Publishing public-local $Version (.NET 10 framework-dependent) to $StageDir..."
& dotnet @PublishArgs
if ($LASTEXITCODE -ne 0) {
    Remove-Item -Path $StageDir -Recurse -Force -ErrorAction SilentlyContinue
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

# Remove debug symbols to keep release archive lean
Get-ChildItem -Path $StageDir -Recurse -Filter "*.pdb" -File | Remove-Item -Force

foreach ($rel in $RequiredFiles) {
    $src = Join-Path $RepoRoot $rel
    $dst = Join-Path $StageDir $rel
    $dstParent = Split-Path -Parent $dst
    if (-not (Test-Path $dstParent)) { New-Item -ItemType Directory -Path $dstParent -Force | Out-Null }
    Copy-Item -Path $src -Destination $dst -Force
}

$FontsDir = Join-Path $RepoRoot "fonts"
if (Test-Path $FontsDir) {
    $DstFonts = Join-Path $StageDir "fonts"
    New-Item -ItemType Directory -Path $DstFonts -Force | Out-Null
    Copy-Item -Path (Join-Path $FontsDir "*") -Destination $DstFonts -Recurse -Force
}

# Explicit staging audit: zero secrets, captures, CLI collector, restricted modules, or derived ShipDB
$AllStaged = Get-ChildItem -Path $StageDir -Recurse -File
foreach ($f in $AllStaged) {
    $nameLower = $f.Name.ToLowerInvariant()
    $relLower = $f.FullName.Substring($StageDir.Length).ToLowerInvariant()
    if ($nameLower.EndsWith(".local.json") -or
        $nameLower -eq ".env" -or
        $nameLower.StartsWith(".env.") -or
        $nameLower.EndsWith(".env") -or
        $nameLower.EndsWith(".key") -or
        $nameLower.EndsWith(".pem") -or
        $nameLower.EndsWith(".age") -or
        $nameLower.EndsWith(".secret") -or
        $nameLower.EndsWith(".p4k") -or
        $nameLower.EndsWith(".onnx") -or
        $nameLower.EndsWith(".pt") -or
        $nameLower.EndsWith(".pth") -or
        $nameLower.EndsWith(".glyphatlas") -or
        $nameLower.EndsWith(".jsonl") -or
        $nameLower.EndsWith(".apreplay") -or
        $nameLower.EndsWith(".aplive") -or
        $nameLower.EndsWith(".apdebrief") -or
        $nameLower.EndsWith(".pdb") -or
        $relLower.Contains("apsilcollector") -or
        $relLower.Contains("apsilagent-lab") -or
        $relLower.Contains("apsilagent-hybrid") -or
        $relLower.Contains("\captures\") -or
        $relLower.Contains("\reference\") -or
        $relLower.Contains("\restricted\") -or
        $relLower.Contains("\shipdb\") -or
        $relLower.Contains("\shipmodels\") -or
        $relLower.Contains("\glyph_atlas\") -or
        $relLower.Contains("\tools\")) {
        Remove-Item -Path $StageDir -Recurse -Force
        throw "Forbidden file detected in release staging: $($f.FullName)"
    }
}

# Strict binary scan (ASCII + UTF-16LE even/odd alignments) against Lab symbols and developer paths
$LabSymbolPattern = "FullLabExtension|ApsilFullLab|ExtensionBootstrap|LiveRelaySink|DebugProbeRecorder|LabAccessGate|LiveTacticalConsoleForm|FEATURE_LIVE_RELAY|FEATURE_UPLOAD_30HZ|FEATURE_DEBRIEF_SHARE|(?<!Enable)(?:Upload30Hz|DebriefShare)|\.apdebrief"
$DevPathPattern = "(?i)(?:[a-z]:[\\/]Users[\\/]|/home/[^/\s]+/|/Users/[^/\s]+/)"
foreach ($binName in @("ApsilAgent.exe", "ApsilAgent.dll", "ApsilAgent.Core.dll")) {
    $binPath = Join-Path $StageDir $binName
    if (-not (Test-Path $binPath)) {
        Remove-Item -Path $StageDir -Recurse -Force
        throw "Expected published binary missing from release staging: $binPath"
    }
    $bytes = [System.IO.File]::ReadAllBytes($binPath)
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
        if ($v.Text -cmatch $LabSymbolPattern) {
            $hit = $Matches[0]
            Remove-Item -Path $StageDir -Recurse -Force
            throw "BINARY LEAK FAIL: Lab symbol '$hit' ($($v.Name)) found in $binPath"
        }
        if ($v.Text -match $DevPathPattern) {
            $hit = $Matches[0]
            Remove-Item -Path $StageDir -Recurse -Force
            throw "BINARY PATH LEAK FAIL: developer path '$hit' ($($v.Name)) found in $binPath"
        }
    }
}

Compress-Archive -Path $StageDir -DestinationPath $ZipPath -CompressionLevel Optimal -Force
$ZipInfo = Get-Item -Path $ZipPath
$Sha256 = (Get-FileHash -Path $ZipPath -Algorithm SHA256).Hash.ToUpperInvariant()
$ShaPath = "$ZipPath.sha256"
[System.IO.File]::WriteAllText($ShaPath, "$Sha256  $([System.IO.Path]::GetFileName($ZipPath))`n", (New-Object System.Text.UTF8Encoding($false)))
Write-Host "[Package] Created $ZipPath ($([Math]::Round($ZipInfo.Length / 1MB, 2)) MB / $([Math]::Round($ZipInfo.Length / 1KB, 1)) KB, $($AllStaged.Count) files, 0 secrets/captures/lab)."
Write-Host "[Package] SHA-256: $Sha256 -> $ShaPath"
