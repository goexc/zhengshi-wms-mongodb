param(
    [ValidateSet("amd64", "arm64")]
    [string]$Architecture = "amd64",
    [ValidatePattern("^\d+\.\d+\.\d+$")]
    [string]$Version = "3.6.2",
    [string]$CertificateThumbprint = "",
    [string]$TimestampServer = "http://timestamp.digicert.com",
    [switch]$RequireSignature
)

$ErrorActionPreference = "Stop"
$projectRoot = Split-Path -Parent $PSScriptRoot
$rid = if ($Architecture -eq "arm64") { "win-arm64" } else { "win-x64" }
$publishDir = Join-Path $projectRoot "dist\publish-$Architecture"
$appProject = Join-Path $projectRoot "src\ZhengshiWMS.App\ZhengshiWMS.App.csproj"

if (Test-Path -LiteralPath $publishDir) {
    Remove-Item -LiteralPath $publishDir -Recurse -Force
}
New-Item -ItemType Directory -Path $publishDir -Force | Out-Null

Write-Output "Publishing ZhengshiWMS v$Version ($rid, self-contained)..."
dotnet publish $appProject `
    -c Release `
    -r $rid `
    --self-contained true `
    -p:Version=$Version `
    -p:AssemblyVersion="$Version.0" `
    -p:FileVersion="$Version.0" `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -o $publishDir
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

$exePath = Join-Path $publishDir "ZhengshiWMS.exe"
if (-not (Test-Path -LiteralPath $exePath -PathType Leaf)) {
    throw "Expected executable not found: $exePath"
}

if (-not [string]::IsNullOrWhiteSpace($CertificateThumbprint)) {
    & (Join-Path $PSScriptRoot "sign.ps1") -Path $exePath -CertificateThumbprint $CertificateThumbprint -TimestampServer $TimestampServer
}

$signature = Get-AuthenticodeSignature -LiteralPath $exePath
if ($RequireSignature -and $signature.Status -ne "Valid") {
    throw "Executable signature is not valid: $($signature.Status)"
}

$hash = Get-FileHash -LiteralPath $exePath -Algorithm SHA256
$checksumFile = Join-Path $projectRoot "dist\SHA256SUMS-$Architecture.txt"
[System.IO.File]::WriteAllText($checksumFile, "$($hash.Hash) *ZhengshiWMS.exe`r`n", [System.Text.UTF8Encoding]::new($false))
Write-Output "Published: $exePath"
Write-Output "Signature: $($signature.Status)"
$hash
