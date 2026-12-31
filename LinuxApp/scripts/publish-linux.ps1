param(
    [ValidateSet("linux-x64", "linux-arm64")]
    [string]$Rid = "linux-x64",
    [string]$Configuration = "Release",
    [string]$Version = "1.0.0"
)

$ErrorActionPreference = "Stop"
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$linuxAppDir = Split-Path -Parent $scriptDir
$appProj = Join-Path $linuxAppDir "src\ZhengshiWMS.Linux.App\ZhengshiWMS.Linux.App.csproj"
$outDir = Join-Path $linuxAppDir "dist\publish-$Rid"

if (Test-Path $outDir) {
    Remove-Item -Recurse -Force $outDir
}

Write-Host "Publishing ZhengshiWMS LinuxApp ($Rid, $Configuration, v$Version)..." -ForegroundColor Cyan
dotnet publish $appProj `
    -c $Configuration `
    -r $Rid `
    --self-contained true `
    -p:PublishSingleFile=false `
    -p:PublishTrimmed=false `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -p:Version=$Version `
    -o $outDir

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

$binPath = Join-Path $outDir "zhengshi-wms"
if (-not (Test-Path $binPath)) {
    throw "Published binary not found at $binPath"
}

$fileCount = (Get-ChildItem -Path $outDir -Recurse -File).Count
$totalMb = [math]::Round(((Get-ChildItem -Path $outDir -Recurse -File | Measure-Object -Property Length -Sum).Sum / 1MB), 2)
Write-Host "Published OK: $outDir ($fileCount files, $totalMb MB)" -ForegroundColor Green
