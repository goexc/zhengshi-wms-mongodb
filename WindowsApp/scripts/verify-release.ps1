param(
    [ValidateSet("amd64", "arm64")]
    [string]$Architecture = "amd64",
    [ValidatePattern("^\d+\.\d+\.\d+$")]
    [string]$Version = "3.6.2",
    [switch]$PackageInstaller
)

$ErrorActionPreference = "Stop"
$projectRoot = Split-Path -Parent $PSScriptRoot
$repoRoot = Split-Path -Parent $projectRoot
$sln = Join-Path $projectRoot "ZhengshiWMS.sln"

Write-Output "=== 1/4 dotnet build (Release) ==="
dotnet build $sln -c Release
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed" }

Write-Output "=== 2/4 dotnet test (Release) ==="
dotnet test $sln -c Release --no-build
if ($LASTEXITCODE -ne 0) { throw "dotnet test failed" }

Write-Output "=== 3/4 verify-contracts.mjs ==="
node (Join-Path $repoRoot "scripts\verify-contracts.mjs")
if ($LASTEXITCODE -ne 0) { throw "verify-contracts.mjs failed" }

Write-Output "=== 4/4 publish ($Architecture, v$Version) ==="
if ($PackageInstaller) {
    & (Join-Path $PSScriptRoot "package.ps1") -Architecture $Architecture -Version $Version
} else {
    & (Join-Path $PSScriptRoot "build.ps1") -Architecture $Architecture -Version $Version
}
Write-Output "=== WindowsApp v$Version verification PASSED ==="
