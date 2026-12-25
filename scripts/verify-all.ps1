<#
.SYNOPSIS
正时 WMS 全仓四端统一质量门禁（Windows PowerShell 5.1 兼容）

.DESCRIPTION
按顺序执行以下 5 项校验：
  1. Go 后端 (api/): go vet / go build / go test（传入 -MongoTestUri 时自动跑副本集事务集成测试）
  2. Web 管理后台 (web/): ESLint / Node 单测 / TypeScript 类型检查 / Vite 生产构建
  3. Windows 桌面端 (WindowsApp/): dotnet build / dotnet test (.NET 10 WPF)
  4. 移动端 App (App/): UTS 静态校验 / SFC 校验 / 路由集成校验 / Node 单测
  5. 跨端契约校检 (scripts/verify-contracts.mjs)

.PARAMETER SkipBuild
跳过耗时的生产打包步骤（仅做 vet/lint/typecheck/单测/契约校检），适合本地快速预检。

.PARAMETER MongoTestUri
可选：本地隔离 MongoDB 副本集连接串（严禁指向业务/生产库），设置后将运行后端事务并发集成测试。
#>
param(
    [switch]$SkipBuild,
    [string]$MongoTestUri = ""
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$totalStart = Get-Date

function Invoke-Step {
    param(
        [string]$Title,
        [string]$WorkDir,
        [scriptblock]$Action
    )
    Write-Host ""
    Write-Host "============================================================" -ForegroundColor Cyan
    Write-Host "  $Title" -ForegroundColor Cyan
    Write-Host "============================================================" -ForegroundColor Cyan
    $stepStart = Get-Date
    Push-Location $WorkDir
    try {
        & $Action
        if ($LASTEXITCODE -ne 0) {
            throw "$Title 失败 (exit code: $LASTEXITCODE)"
        }
    } finally {
        Pop-Location
    }
    $elapsed = [math]::Round(((Get-Date) - $stepStart).TotalSeconds, 2)
    Write-Host "[PASS] $Title (${elapsed}s)" -ForegroundColor Green
}

$prevMongoUri = $env:WMS_TEST_MONGO_URI
if ($MongoTestUri) {
    $env:WMS_TEST_MONGO_URI = $MongoTestUri
}

try {
    Invoke-Step -Title "[1/5] Go Backend (api/)" -WorkDir (Join-Path $repoRoot "api") -Action {
        go vet -composites=false ./...
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        go build ./...
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        go test -p 2 ./... -count=1
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }

    Invoke-Step -Title "[2/5] Web Admin (web/)" -WorkDir (Join-Path $repoRoot "web") -Action {
        pnpm run lint
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        pnpm test
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        if ($SkipBuild) {
            pnpm run typecheck
        } else {
            pnpm run build:prod
        }
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }

    Invoke-Step -Title "[3/5] Windows Client (WindowsApp/)" -WorkDir (Join-Path $repoRoot "WindowsApp") -Action {
        dotnet build ZhengshiWMS.sln -c Release --nologo
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        dotnet test ZhengshiWMS.sln -c Release --no-build --nologo --verbosity minimal
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }

    Invoke-Step -Title "[4/5] Mobile App (App/)" -WorkDir (Join-Path $repoRoot "App") -Action {
        pnpm run validate:uts
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        pnpm run validate:sfc
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        pnpm run validate:integration
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        pnpm test
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }

    Invoke-Step -Title "[5/5] Cross-End Contract Audit" -WorkDir $repoRoot -Action {
        node scripts/verify-contracts.mjs
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
} finally {
    $env:WMS_TEST_MONGO_URI = $prevMongoUri
}

$totalElapsed = [math]::Round(((Get-Date) - $totalStart).TotalSeconds, 2)
Write-Host ""
Write-Host "ALL 5 QUALITY GATES PASSED in ${totalElapsed}s!" -ForegroundColor Green
