param(
    [string]$Version = "",
    [string]$ZipPath = "",
    [switch]$ValidateOnly,
    [string]$RepoSlug = "apsil-eu/apsil-agent"
)

$ErrorActionPreference = "Stop"

$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$RepoRoot = Split-Path -Parent (Split-Path -Parent $ScriptDir)

if ([string]::IsNullOrWhiteSpace($Version)) {
    $PropsPath = Join-Path $RepoRoot "Directory.Build.props"
    if (-not (Test-Path $PropsPath)) {
        throw "Directory.Build.props not found at $PropsPath and -Version not supplied."
    }
    [xml]$PropsXml = Get-Content -Path $PropsPath -Raw -Encoding UTF8
    $Version = ($PropsXml.Project.PropertyGroup.Version | Select-Object -First 1).Trim()
}

$CleanVer = $Version.Trim().TrimStart('v', 'V')
if ($CleanVer -notmatch '^\d+\.\d+\.\d+(\.\d+)?$') {
    throw "Invalid numeric version (expected a.b.c or a.b.c.d): '$Version'"
}

$ManifestDir = Join-Path $ScriptDir "Apsil.ApsilAgent"
$VerFile = Join-Path $ManifestDir "Apsil.ApsilAgent.yaml"
$InstFile = Join-Path $ManifestDir "Apsil.ApsilAgent.installer.yaml"
$EnFile = Join-Path $ManifestDir "Apsil.ApsilAgent.locale.en-US.yaml"
$FrFile = Join-Path $ManifestDir "Apsil.ApsilAgent.locale.fr-FR.yaml"

$Utf8NoBom = New-Object System.Text.UTF8Encoding($false)

if (-not $ValidateOnly) {
    $Sha256 = "0000000000000000000000000000000000000000000000000000000000000000"
    if (-not [string]::IsNullOrWhiteSpace($ZipPath)) {
        if (-not (Test-Path $ZipPath)) {
            throw "Release ZIP not found: $ZipPath"
        }
        $Sha256 = (Get-FileHash -Path $ZipPath -Algorithm SHA256).Hash.ToUpperInvariant()
    }
    elseif (Test-Path $InstFile) {
        $existingInst = [System.IO.File]::ReadAllText($InstFile, $Utf8NoBom)
        if ($existingInst -match 'InstallerSha256:\s*([A-Fa-f0-9]{64})') {
            $Sha256 = $Matches[1].ToUpperInvariant()
        }
    }

    if (-not (Test-Path $ManifestDir)) {
        New-Item -ItemType Directory -Path $ManifestDir -Force | Out-Null
    }

    $tag = "v$CleanVer"
    $verYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.version.1.6.0.schema.json
PackageIdentifier: Apsil.ApsilAgent
PackageVersion: $CleanVer
DefaultLocale: en-US
ManifestType: version
ManifestVersion: 1.6.0
"@
    $instYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.installer.1.6.0.schema.json
PackageIdentifier: Apsil.ApsilAgent
PackageVersion: $CleanVer
MinimumOSVersion: 10.0.19041.0
InstallerType: zip
NestedInstallerType: portable
NestedInstallerFiles:
  - RelativeFilePath: ApsilAgent_$tag\ApsilAgent.exe
    PortableCommandAlias: apsil-agent
Dependencies:
  PackageDependencies:
    - PackageIdentifier: Microsoft.DotNet.DesktopRuntime.10
Installers:
  - Architecture: x64
    InstallerUrl: https://github.com/$RepoSlug/releases/download/$tag/ApsilAgent_$tag.zip
    InstallerSha256: $Sha256
ManifestType: installer
ManifestVersion: 1.6.0
"@
    $enYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.defaultLocale.1.6.0.schema.json
PackageIdentifier: Apsil.ApsilAgent
PackageVersion: $CleanVer
PackageLocale: en-US
Publisher: Apsil Community
PublisherUrl: https://apsil.eu
PublisherSupportUrl: https://apsil.eu
PackageName: Apsil Agent
PackageUrl: https://apsil.eu
License: AGPL-3.0
LicenseUrl: https://github.com/$RepoSlug/blob/$tag/LICENSE
ShortDescription: Read-only, zero-admin local telemetry capture and offline replay agent for Star Citizen.
Description: >-
  Independent open-source Windows agent capturing r_DisplayInfo OCR and read-only local gRPC telemetry
  into compact .apreplay files for offline 3D/2D replay. Zero memory reading, zero DLL injection, zero admin rights.
  Not affiliated with or endorsed by Roberts Space Industries or Cloud Imperium Games.
Tags:
  - star-citizen
  - telemetry
  - replay
  - ocr
  - open-source
ManifestType: defaultLocale
ManifestVersion: 1.6.0
"@
    $frYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.locale.1.6.0.schema.json
PackageIdentifier: Apsil.ApsilAgent
PackageVersion: $CleanVer
PackageLocale: fr-FR
Publisher: Apsil Community
PublisherUrl: https://apsil.eu
PublisherSupportUrl: https://apsil.eu
PackageName: Apsil Agent
PackageUrl: https://apsil.eu
License: AGPL-3.0
LicenseUrl: https://github.com/$RepoSlug/blob/$tag/LICENSE
ShortDescription: Agent local lecture seule et sans droits admin de capture et replay hors-ligne pour Star Citizen.
Description: >-
  Outil communautaire independant capturant localement r_DisplayInfo (OCR) et la telemetrie gRPC en lecture seule
  au format .apreplay pour replay 3D/2D hors-ligne. Zero lecture memoire, zero injection DLL, zero UAC.
  Ni affilie, ni approuve, ni supporte par Roberts Space Industries ou Cloud Imperium Games.
ManifestType: locale
ManifestVersion: 1.6.0
"@

    [System.IO.File]::WriteAllText($VerFile, ($verYaml -replace "`r?`n", "`n") + "`n", $Utf8NoBom)
    [System.IO.File]::WriteAllText($InstFile, ($instYaml -replace "`r?`n", "`n") + "`n", $Utf8NoBom)
    [System.IO.File]::WriteAllText($EnFile, ($enYaml -replace "`r?`n", "`n") + "`n", $Utf8NoBom)
    [System.IO.File]::WriteAllText($FrFile, ($frYaml -replace "`r?`n", "`n") + "`n", $Utf8NoBom)
    Write-Host "[Winget] Generated manifests for Apsil.ApsilAgent v$CleanVer (SHA256=$Sha256, Repo=$RepoSlug)"
}

# Validate all 4 Winget 1.6.0 manifests
$EscSlug = [regex]::Escape($RepoSlug)
$RequiredChecks = @(
    @{ Path = $VerFile;  Patterns = @("PackageIdentifier:\s*Apsil\.ApsilAgent", "PackageVersion:\s*$([regex]::Escape($CleanVer))", "DefaultLocale:\s*en-US", "ManifestType:\s*version", "ManifestVersion:\s*1\.6\.0") },
    @{ Path = $InstFile; Patterns = @("PackageIdentifier:\s*Apsil\.ApsilAgent", "PackageVersion:\s*$([regex]::Escape($CleanVer))", "InstallerType:\s*zip", "NestedInstallerType:\s*portable", "PortableCommandAlias:\s*apsil-agent", "Microsoft\.DotNet\.DesktopRuntime\.10", "Architecture:\s*x64", "InstallerUrl:\s*https://github\.com/$EscSlug/releases/download/v$([regex]::Escape($CleanVer))/ApsilAgent_v$([regex]::Escape($CleanVer))\.zip", "InstallerSha256:\s*[A-Fa-f0-9]{64}", "ManifestType:\s*installer", "ManifestVersion:\s*1\.6\.0") },
    @{ Path = $EnFile;   Patterns = @("PackageIdentifier:\s*Apsil\.ApsilAgent", "PackageVersion:\s*$([regex]::Escape($CleanVer))", "PackageLocale:\s*en-US", "License:\s*AGPL-3\.0", "LicenseUrl:\s*https://github\.com/$EscSlug/blob/v$([regex]::Escape($CleanVer))/LICENSE", "ManifestType:\s*defaultLocale", "ManifestVersion:\s*1\.6\.0") },
    @{ Path = $FrFile;   Patterns = @("PackageIdentifier:\s*Apsil\.ApsilAgent", "PackageVersion:\s*$([regex]::Escape($CleanVer))", "PackageLocale:\s*fr-FR", "License:\s*AGPL-3\.0", "LicenseUrl:\s*https://github\.com/$EscSlug/blob/v$([regex]::Escape($CleanVer))/LICENSE", "ManifestType:\s*locale", "ManifestVersion:\s*1\.6\.0") }
)

foreach ($chk in $RequiredChecks) {
    if (-not (Test-Path $chk.Path)) {
        throw "Winget manifest missing: $($chk.Path)"
    }
    $raw = [System.IO.File]::ReadAllText($chk.Path, $Utf8NoBom)
    foreach ($pat in $chk.Patterns) {
        if ($raw -notmatch $pat) {
            throw "Winget validation failed in $($chk.Path): missing pattern '$pat'"
        }
    }
}
Write-Host "[Winget] PASS — All 4 manifests valid for Apsil.ApsilAgent v$CleanVer (ManifestVersion 1.6.0, AGPL-3.0, $RepoSlug)."
