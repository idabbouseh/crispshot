<#
.SYNOPSIS
  Builds the Microsoft Store package (MSIX) around CrispShot.exe (PLAN 11.3). Runs on Windows
  (the CI runner) with PowerShell 7, Python 3 and the Windows 10/11 SDK.

.DESCRIPTION
  1. Renders packaging/AppxManifest.template.xml with packaging/identity.json and the version in
     Directory.Build.props (as major.minor.build.0), through tools/AppxManifestRenderer.cs, the
     same code the unit tests check. -IdentityName, -Publisher and -PublisherDisplayName, when
     given (the workflow's manual-run inputs), replace the values from identity.json.
  2. Lays out the package folder: CrispShot.exe, AppxManifest.xml and Assets\ (the Store image
     set from tools/make-icon.py --store).
  3. Indexes the images with makepri (resources.pri, so Windows picks the scale and target-size
     variants) and packs the folder with makeappx.

  The package is NOT signed: the Store signs it after certification. CI signs a copy with a
  throwaway certificate only to install and test it.

.EXAMPLE
  pwsh tools/make-msix.ps1 -Exe .artifacts/bin/CrispShot/release/CrispShot.exe -OutDir msix

.EXAMPLE
  pwsh tools/make-msix.ps1 -Exe CrispShot.exe -IdentityName A4Labs.CrispShotPro -Publisher "CN=3928935A-..."
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Exe,
    [string] $OutDir = "msix",
    [string] $Identity = "",
    [string] $Version = "",
    [string] $IdentityName = "",
    [string] $Publisher = "",
    [string] $PublisherDisplayName = ""
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3

$root = Split-Path -Parent $PSScriptRoot
if (-not $Identity) { $Identity = Join-Path $root 'packaging/identity.json' }
if (-not $Version) {
    $Version = @(Select-Xml -Path (Join-Path $root 'Directory.Build.props') -XPath '//Version')[0].Node.InnerText.Trim()
}
$Exe = (Resolve-Path $Exe).Path

# --- Windows SDK tools -------------------------------------------------------------------------
function Find-SdkTool([string] $name) {
    $kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    $found = Get-ChildItem -Path $kits -Directory -Filter '10.*' -ErrorAction SilentlyContinue |
        Sort-Object { [version]$_.Name } -Descending |
        ForEach-Object { Join-Path $_.FullName "x64\$name" } |
        Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $found) { $found = Join-Path $kits "x64\$name" }
    if (-not (Test-Path $found)) { throw "$name was not found under $kits. Install the Windows 10/11 SDK." }
    return $found
}
$makeappx = Find-SdkTool 'makeappx.exe'
$makepri = Find-SdkTool 'makepri.exe'
Write-Host "makeappx: $makeappx"
Write-Host "makepri:  $makepri"

# --- Manifest ----------------------------------------------------------------------------------
Add-Type -Path (Join-Path $root 'tools/AppxManifestRenderer.cs') -IgnoreWarnings
$id = Get-Content -Raw $Identity | ConvertFrom-Json
$name = $id.name; $publisherDn = $id.publisher; $publisherDisplay = $id.publisherDisplayName
$displayName = if ($id.PSObject.Properties['displayName']) { $id.displayName } else { 'CrispShot' }
$overridden = @()
if ($IdentityName.Trim()) { $name = $IdentityName.Trim(); $overridden += 'name' }
if ($Publisher.Trim()) { $publisherDn = $Publisher.Trim(); $overridden += 'publisher' }
if ($PublisherDisplayName.Trim()) { $publisherDisplay = $PublisherDisplayName.Trim(); $overridden += 'publisherDisplayName' }
if ($name -cnotmatch '^[A-Za-z0-9.-]{3,50}$') { throw "Identity name '$name' is not valid: 3 to 50 letters, digits, '.' or '-'." }
if (-not $publisherDn.StartsWith('CN=', [System.StringComparison]::Ordinal)) { throw "Publisher '$publisherDn' is not valid: it must start with CN= (Partner Center > Product identity)." }
$problem = [CrispShot.Packaging.AppxManifestRenderer]::IdentityProblem($name, $publisherDn)
if ($problem) { throw $problem }
if ($overridden) { Write-Host "Identity from the workflow inputs: $($overridden -join ', ') (instead of identity.json)." }
Write-Host "Identity: Name=$name Publisher=$publisherDn PublisherDisplayName=$publisherDisplay DisplayName=$displayName"
$template = Get-Content -Raw (Join-Path $root 'packaging/AppxManifest.template.xml')
$manifest = [CrispShot.Packaging.AppxManifestRenderer]::Render($template, $name, $publisherDn, $publisherDisplay, $displayName, $Version)
$packageVersion = [CrispShot.Packaging.AppxManifestRenderer]::PackageVersion($Version)
$placeholder = [CrispShot.Packaging.AppxManifestRenderer]::IsPlaceholder($name, $publisherDn)
if ($placeholder) {
    $msg = "The Store identity still holds placeholder values. Paste the values from Partner Center (Product management > Product identity) into packaging/identity.json, or pass them as workflow inputs, before uploading to the Store."
    if ($env:GITHUB_ACTIONS) { Write-Host "::warning title=Store identity::$msg" } else { Write-Warning $msg }
}

# --- Layout ------------------------------------------------------------------------------------
New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path
$layout = Join-Path $OutDir 'layout'
$work = Join-Path $OutDir 'work'
foreach ($d in $layout, $work) { if (Test-Path $d) { Remove-Item -Recurse -Force $d } ; New-Item -ItemType Directory $d | Out-Null }
Copy-Item $Exe (Join-Path $layout 'CrispShot.exe')
[System.IO.File]::WriteAllText((Join-Path $layout 'AppxManifest.xml'), $manifest, [System.Text.UTF8Encoding]::new($false))

$python = if (Get-Command python -ErrorAction SilentlyContinue) { 'python' } else { 'python3' }
& $python (Join-Path $root 'tools/make-icon.py') --store (Join-Path $layout 'Assets')
if ($LASTEXITCODE -ne 0) { throw "make-icon.py --store failed ($LASTEXITCODE)." }

# --- resources.pri -----------------------------------------------------------------------------
$priconfig = Join-Path $work 'priconfig.xml'
& $makepri createconfig /cf $priconfig /dq en-US /pv 10.0.0 /o | Out-Host
if ($LASTEXITCODE -ne 0) { throw "makepri createconfig failed ($LASTEXITCODE)." }
$pri = Join-Path $work 'resources.pri'
& $makepri new /pr $layout /cf $priconfig /mn (Join-Path $layout 'AppxManifest.xml') /of $pri /o | Out-Host
if ($LASTEXITCODE -ne 0) { throw "makepri new failed ($LASTEXITCODE)." }
Copy-Item $pri (Join-Path $layout 'resources.pri')

# --- Pack --------------------------------------------------------------------------------------
$msix = Join-Path $OutDir "CrispShot-$Version.msix"
if (Test-Path $msix) { Remove-Item -Force $msix }
& $makeappx pack /d $layout /p $msix /o | Out-Host
if ($LASTEXITCODE -ne 0) { throw "makeappx pack failed ($LASTEXITCODE)." }

Get-ChildItem -Recurse $layout | Where-Object { -not $_.PSIsContainer } |
    Format-Table @{ n = 'File'; e = { $_.FullName.Substring($layout.Length + 1) } }, Length | Out-Host
$hash = (Get-FileHash -Algorithm SHA256 $msix).Hash.ToLowerInvariant()
Write-Host "Wrote $msix ($((Get-Item $msix).Length) bytes, SHA-256 $hash), package version $packageVersion."

[pscustomobject]@{
    Path           = $msix
    Version        = $Version
    PackageVersion = $packageVersion
    Name           = $name
    Publisher      = $publisherDn
    DisplayName    = $displayName
    IsPlaceholder  = $placeholder
    Sha256         = $hash
}
