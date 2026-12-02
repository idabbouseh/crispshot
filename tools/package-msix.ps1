<#
.SYNOPSIS
  Builds the Microsoft Store package (MSIX) of CrispShot from the built exe.

.DESCRIPTION
  Lays out CrispShot.exe, the logos in packaging/Assets and packaging/AppxManifest.xml (its
  $tokens$ filled from packaging/store-identity.json and Directory.Build.props), indexes the
  logos into resources.pri with MakePri, and packs the layout with MakeAppx. Runs on Windows
  with the Windows 10/11 SDK installed (GitHub's windows-latest runners have it).

  The package is not signed: Partner Center signs Store packages itself. To try the Store copy
  on your own PC first, use -Dev -Register (needs Developer Mode on).

.PARAMETER Exe
  The built exe. Default: .artifacts/bin/CrispShot/release/CrispShot.exe (what build.sh and CI build).

.PARAMETER OutDir
  Where the layout folder and the .msix go. Default: .artifacts/msix.

.PARAMETER Architecture
  x64 (default) or arm64. The exe is AnyCPU; this only labels the package.

.PARAMETER Dev
  Use a local test identity when packaging/store-identity.json is not filled in yet. The result
  is named *-dev.msix and is for testing only: Partner Center rejects it.

.PARAMETER Register
  After building, install the layout for the current user (Add-AppxPackage -Register), so the
  Store copy can be tried without signing. Needs Developer Mode. Remove it again from
  Settings > Apps like any other app.

.EXAMPLE
  pwsh tools/package-msix.ps1
  pwsh tools/package-msix.ps1 -Dev -Register
#>
[CmdletBinding()]
param(
  [string]$Exe = ".artifacts/bin/CrispShot/release/CrispShot.exe",
  [string]$OutDir = ".artifacts/msix",
  [ValidateSet("x64", "arm64")][string]$Architecture = "x64",
  [switch]$Dev,
  [switch]$Register
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

function Find-SdkTool([string]$name) {
  $kits = Join-Path ${env:ProgramFiles(x86)} "Windows Kits\10\bin"
  $hostArch = if ($env:PROCESSOR_ARCHITECTURE -eq "ARM64") { "arm64" } else { "x64" }
  $found = Get-ChildItem -Path $kits -Filter $name -Recurse -ErrorAction SilentlyContinue |
    Where-Object { $_.Directory.Name -eq $hostArch -and $_.Directory.Parent.Name -match '^10\.' } |
    Sort-Object { [version]$_.Directory.Parent.Name } -Descending |
    Select-Object -First 1
  if (-not $found) { throw "$name was not found under $kits. Install the Windows 10/11 SDK." }
  return $found.FullName
}

function Escape-Xml([string]$text) { [System.Security.SecurityElement]::Escape($text) }

# Version: Directory.Build.props <Version> (0.3.0) -> 0.3.0.0. The Store needs four parts and a
# revision of 0.
$version = @(Select-Xml -Path Directory.Build.props -XPath '//Version')[0].Node.InnerText.Trim()
if ($version -notmatch '^(\d+)\.(\d+)\.(\d+)$') { throw "Directory.Build.props <Version> must be major.minor.patch for the Store, got '$version'." }
$packageVersion = "$version.0"

# Identity: from Partner Center (Product management > Product identity).
$identity = Get-Content packaging/store-identity.json -Raw | ConvertFrom-Json
$filled = $identity.Name -notmatch 'TODO' -and $identity.Publisher -notmatch 'TODO'
if (-not $filled -and -not $Dev) {
  throw "packaging/store-identity.json still has the TODO placeholders. Copy Name and Publisher from Partner Center > Product identity, or pass -Dev for a local test package."
}
if ($filled) {
  $name = $identity.Name; $publisher = $identity.Publisher
} else {
  Write-Warning "Using the local test identity: this package cannot be uploaded to Partner Center."
  $name = "A4Labs.CrispShot.Dev"; $publisher = "CN=CrispShot Dev"
}
if ($publisher -notmatch '^CN=') { throw "Publisher must start with CN= (copy it exactly from Partner Center), got '$publisher'." }
$suffix = if ($filled) { "" } else { "-dev" }

if (-not (Test-Path $Exe)) { throw "No exe at $Exe. Build first: dotnet build src/CrispShot/CrispShot.csproj -c Release --artifacts-path .artifacts" }

# Layout: exactly what the package installs.
$layout = Join-Path $OutDir "layout"
if (Test-Path $layout) { Remove-Item -Recurse -Force $layout }
New-Item -ItemType Directory -Path (Join-Path $layout "Assets") -Force | Out-Null
Copy-Item $Exe (Join-Path $layout "CrispShot.exe")
Copy-Item packaging/Assets/*.png (Join-Path $layout "Assets")

$manifest = Get-Content packaging/AppxManifest.xml -Raw
$tokens = @{
  '$IdentityName$' = $name
  '$Publisher$' = $publisher
  '$PublisherDisplayName$' = $identity.PublisherDisplayName
  '$Version$' = $packageVersion
  '$Architecture$' = $Architecture
}
foreach ($t in $tokens.GetEnumerator()) { $manifest = $manifest.Replace($t.Key, (Escape-Xml $t.Value)) }
if ($manifest -match '\$[A-Za-z]+\$') { throw "Unfilled token in the manifest: $($Matches[0])" }
$null = [xml]$manifest   # fails here on malformed XML, before MakeAppx gives a vaguer error
[System.IO.File]::WriteAllText((Join-Path $layout "AppxManifest.xml"), $manifest, (New-Object System.Text.UTF8Encoding $false))

# resources.pri: lets Windows pick the right logo size (scale-N, targetsize-N, unplated).
$makepri = Find-SdkTool "makepri.exe"
$priConfig = Join-Path $OutDir "priconfig.xml"
& $makepri createconfig /cf $priConfig /dq en-US /pv 10.0.0 /o | Out-Host
if ($LASTEXITCODE -ne 0) { throw "MakePri createconfig failed ($LASTEXITCODE)." }
& $makepri new /pr $layout /cf $priConfig /mn (Join-Path $layout "AppxManifest.xml") /of (Join-Path $layout "resources.pri") /o | Out-Host
if ($LASTEXITCODE -ne 0) { throw "MakePri new failed ($LASTEXITCODE)." }

if ($Register) {
  Get-AppxPackage -Name $name | Remove-AppxPackage -ErrorAction SilentlyContinue
  Add-AppxPackage -Register (Resolve-Path (Join-Path $layout "AppxManifest.xml")).Path
  Write-Host "Registered $name $packageVersion for this user. Start CrispShot from the Start menu to try the Store copy."
}

$makeappx = Find-SdkTool "makeappx.exe"
$msix = Join-Path $OutDir "CrispShot_${packageVersion}_${Architecture}${suffix}.msix"
& $makeappx pack /d $layout /p $msix /o | Out-Host
if ($LASTEXITCODE -ne 0) { throw "MakeAppx pack failed ($LASTEXITCODE)." }

$hash = (Get-FileHash -Algorithm SHA256 $msix).Hash.ToLowerInvariant()
Write-Host "Package: $msix"
Write-Host "Identity: $name, $publisher, version $packageVersion, $Architecture"
Write-Host "SHA-256: $hash"
if ($env:GITHUB_OUTPUT) { "msix=$msix" | Add-Content $env:GITHUB_OUTPUT }
if ($env:GITHUB_STEP_SUMMARY) {
  "**MSIX:** ``$(Split-Path -Leaf $msix)`` ($name, version $packageVersion$(if (-not $filled) { ', local test identity: not for Partner Center' }))" | Add-Content $env:GITHUB_STEP_SUMMARY
}
