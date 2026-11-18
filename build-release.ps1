# Builds the release: one self-contained exe (no .NET needed) + a zip.
#   ./build-release.ps1 -Version 0.2.0-beta -UpdateRepo owner/name
# Signing (optional): -SignThumbprint <cert SHA1>, or $env:OCS_SIGN_THUMBPRINT. Needs signtool from the Windows SDK.
param(
    [string]$Version = "0.1.1-beta",
    [string]$UpdateRepo = $env:OCS_UPDATE_REPO,
    [string]$SignThumbprint = $env:OCS_SIGN_THUMBPRINT,
    [string]$TimestampUrl = "http://timestamp.digicert.com"
)
$ErrorActionPreference = "Stop"
$out = Join-Path $PSScriptRoot "release\OCS-$Version-win-x64"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
dotnet test (Join-Path $PSScriptRoot "Ocs.slnx") -nologo
if ($LASTEXITCODE -ne 0) { throw "tests failed" }
dotnet publish (Join-Path $PSScriptRoot "src\Ocs.Launcher") -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -p:Version=$Version -p:OcsUpdateRepo=$UpdateRepo -o $out -nologo
if ($LASTEXITCODE -ne 0) { throw "publish failed" }
Rename-Item (Join-Path $out "Ocs.Launcher.exe") "OCS.exe"
$exe = Join-Path $out "OCS.exe"

if ($SignThumbprint) {
    $signtool = (Get-Command signtool.exe -ErrorAction SilentlyContinue).Source
    if (-not $signtool) {
        $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
            Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
    }
    if (-not $signtool) { throw "signtool.exe not found (install the Windows SDK)" }
    & $signtool sign /sha1 $SignThumbprint /fd SHA256 /tr $TimestampUrl /td SHA256 /d "OCS - Offline Company Simulation" $exe
    if ($LASTEXITCODE -ne 0) { throw "signing failed" }
    & $signtool verify /pa $exe
} else {
    Write-Host "Not signed (no -SignThumbprint): Windows SmartScreen will warn on first start."
}

foreach ($f in "README.md", "LICENSE", "NOTICE.md") { Copy-Item (Join-Path $PSScriptRoot $f) $out }
$zip = "$out.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path "$out\*" -DestinationPath $zip
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
Set-Content -Path "$zip.sha256" -Value "$hash  $(Split-Path $zip -Leaf)" -Encoding ascii
Get-Item $zip | Select-Object Name, @{n="MB"; e={[math]::Round($_.Length / 1MB, 1)}}
Write-Host "SHA-256 $hash"
if (-not $UpdateRepo) { Write-Host "No -UpdateRepo: this build cannot update itself." }
