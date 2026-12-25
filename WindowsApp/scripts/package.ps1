param(
    [ValidateSet("amd64", "arm64")]
    [string]$Architecture = "amd64",
    [ValidatePattern("^\d+\.\d+\.\d+$")]
    [string]$Version = "3.6.0",
    [string]$CertificateThumbprint = "",
    [string]$TimestampServer = "http://timestamp.digicert.com",
    [switch]$RequireSignature,
    [switch]$SkipBuild
)

$ErrorActionPreference = "Stop"
$projectRoot = Split-Path -Parent $PSScriptRoot
$expectedBinary = Join-Path $projectRoot "dist\publish-$Architecture\ZhengshiWMS.exe"

if ($SkipBuild) {
    if (-not (Test-Path -LiteralPath $expectedBinary -PathType Leaf)) {
        throw "SkipBuild was specified but target binary does not exist: $expectedBinary"
    }
    Write-Output "SkipBuild enabled: packaging existing publish output $expectedBinary"
} else {
    $buildArgs = @{
        Architecture = $Architecture
        Version = $Version
        TimestampServer = $TimestampServer
    }
    if (-not [string]::IsNullOrWhiteSpace($CertificateThumbprint)) {
        $buildArgs["CertificateThumbprint"] = $CertificateThumbprint
    }
    if ($RequireSignature) {
        $buildArgs["RequireSignature"] = $true
    }
    & (Join-Path $PSScriptRoot "build.ps1") @buildArgs
}

$compiler = Get-Command "ISCC.exe" -ErrorAction SilentlyContinue
if (-not $compiler) {
    $candidates = @(
        (Join-Path $env:ProgramFiles "Inno Setup 6\ISCC.exe"),
        (Join-Path ${env:ProgramFiles(x86)} "Inno Setup 6\ISCC.exe")
    )
    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path -LiteralPath $candidate -PathType Leaf)) {
            $compiler = Get-Item -LiteralPath $candidate
            break
        }
    }
}
if (-not $compiler) {
    throw "ISCC.exe was not found; install Inno Setup 6 to create the installer"
}

$compilerPath = if ($compiler.PSObject.Properties["Source"] -and -not [string]::IsNullOrWhiteSpace($compiler.Source)) {
    $compiler.Source
} else {
    $compiler.FullName
}
$installerScript = Join-Path $projectRoot "build\installer.iss"
& $compilerPath "/DMyAppVersion=$Version" "/DMyAppArch=$Architecture" $installerScript
if ($LASTEXITCODE -ne 0) {
    throw "Installer compilation failed with exit code $LASTEXITCODE"
}

$installer = Join-Path $projectRoot "dist\ZhengshiWMS-Setup-$Architecture-$Version.exe"
if (-not (Test-Path -LiteralPath $installer -PathType Leaf)) {
    throw "Installer output was not created: $installer"
}
if (-not [string]::IsNullOrWhiteSpace($CertificateThumbprint)) {
    & (Join-Path $PSScriptRoot "sign.ps1") -Path $installer -CertificateThumbprint $CertificateThumbprint -TimestampServer $TimestampServer
}
$signature = Get-AuthenticodeSignature -LiteralPath $installer
if ($RequireSignature -and $signature.Status -ne "Valid") {
    throw "Installer signature is not valid: $($signature.Status)"
}
$hash = Get-FileHash -LiteralPath $installer -Algorithm SHA256
$checksumFile = Join-Path $projectRoot "dist\SHA256SUMS-Setup-$Architecture.txt"
[System.IO.File]::WriteAllText($checksumFile, "$($hash.Hash) *$([System.IO.Path]::GetFileName($installer))`r`n", [System.Text.UTF8Encoding]::new($false))
Write-Output "Installer: $installer"
Write-Output "Installer signature: $($signature.Status)"
$hash
