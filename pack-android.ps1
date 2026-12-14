# 双喜 WMS (uni-app x) Android 纯本地离线编译打包脚本（无头转译 + Gradle 离线编 APK）
# 融合 Build-Android.ps1 严格安全门禁与 CY-MES 移动端打包向导最佳实践：
#   - 零 HBuilderX IDE / cli.exe 依赖：直接通过无头 node + uni.js build -p app-android 转译 Kotlin 与静态资源
#   - 证书安全治理：Git 忽略强校验（git check-ignore）、Windows DPAPI 当前用户加密持久化（signing-cert.json）、
#     旧版明文密码文件无缝自动导入、外部证书导入、原子化 RSA 3072 PKCS12 密钥库生成（24位强随机密码）
#   - 非侵入式目标环境切换：支持 prod / test 与自定义 API 地址（Vite 构建期注入，不改源码，切环境自动清缓存并断言 index.kt 嵌入结果）
#   - 分步交互向导 + 完整非交互 CLI 参数；默认前置静态校验（UTS / SFC / Integration）
#   - 完整同步 UTS 原生插件（src / libs / assets / res）+ 缺失快速失败 + 未签名 APK zipalign/apksigner 兜底签名
#   - 全链路门禁：ZIP/DEX 结构校验 + apksigner.jar DER SHA-256 精确比对 + aapt2.exe badging 校验 + 原子发布 + 自动打开资源管理器
# 兼容 Windows PowerShell 5.1 与 PowerShell 7+，由根目录 pack-android.bat 调用。

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.IO.Compression.FileSystem

$script:Utf8NoBom = New-Object System.Text.UTF8Encoding($false)
try {
    [Console]::InputEncoding = $script:Utf8NoBom
    [Console]::OutputEncoding = $script:Utf8NoBom
} catch {}
$OutputEncoding = $script:Utf8NoBom

# ============================================================================
# 1. 基础输出、文本清洗、交互向导与子进程封装
# ============================================================================

function Write-Info { param([string]$Message) Write-Host "[INFO] $Message" }
function Write-Step { param([string]$Message) Write-Host ''; Write-Host "[STEP] $Message" -ForegroundColor Cyan }
function Write-Ok   { param([string]$Message) Write-Host "[OK] $Message" -ForegroundColor Green }
function Write-Warn { param([string]$Message) Write-Host "[WARN] $Message" -ForegroundColor Yellow }
function Write-Err  { param([string]$Message) Write-Host "[ERROR] $Message" -ForegroundColor Red }

function Remove-AnsiAndZeroWidth {
    param([string]$Text)
    if ([string]::IsNullOrEmpty($Text)) { return '' }
    $clean = $Text -replace '\x1B\[[0-9;?]*[ -/]*[@-~]', ''
    $clean = $clean -replace '[\uFEFF\u200B]', ''
    return $clean
}

function Test-InteractiveConsole {
    param([bool]$NoPause)
    if ($NoPause) { return $false }
    try { return (-not [Console]::IsInputRedirected) } catch { return $false }
}

function Read-MenuChoice {
    param(
        [Parameter(Mandatory = $true)][string]$PromptText,
        [Parameter(Mandatory = $true)][string[]]$AllowedValues,
        [AllowEmptyString()][string]$DefaultValue = ''
    )
    while ($true) {
        $raw = Read-Host -Prompt $PromptText
        $trimmed = if ($null -eq $raw) { '' } else { $raw.Trim() }
        if ([string]::IsNullOrWhiteSpace($trimmed) -and -not [string]::IsNullOrWhiteSpace($DefaultValue)) {
            return $DefaultValue.ToUpperInvariant()
        }
        foreach ($allowed in $AllowedValues) {
            if ($trimmed.Equals($allowed, [StringComparison]::OrdinalIgnoreCase)) {
                return $allowed.ToUpperInvariant()
            }
        }
        Write-Warn "无效选项：$trimmed，请重新输入（允许值：$($AllowedValues -join '/')）。"
    }
}

function Read-BuildValue {
    param(
        [Parameter(Mandatory = $true)][string]$Prompt,
        [string]$Default = '',
        [switch]$Secret,
        [switch]$AllowEmpty
    )
    $label = if ($Default -and -not $Secret) { "$Prompt [$Default]" } else { $Prompt }
    $value = ''
    if ($Secret) {
        try {
            $secure = Read-Host -Prompt $label -AsSecureString
            if ($null -ne $secure -and $secure.Length -gt 0) {
                $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
                try { $value = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr) }
                finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
            }
        } catch {
            $plain = Read-Host -Prompt $label
            if ($null -ne $plain) { $value = [string]$plain }
        }
    } else {
        $raw = Read-Host -Prompt $label
        if ($null -ne $raw) { $value = [string]$raw }
    }
    $value = $value.Trim()
    if ([string]::IsNullOrEmpty($value)) {
        if (-not [string]::IsNullOrEmpty($Default)) { return $Default }
        if ($AllowEmpty) { return '' }
        throw "未提供必填输入：$Prompt"
    }
    return $value
}

function Select-BuildItem {
    param(
        [Parameter(Mandatory = $true)][string]$Title,
        [Parameter(Mandatory = $true)][string[]]$Labels,
        [Parameter(Mandatory = $true)][string[]]$Values,
        [int]$DefaultIndex = 1
    )
    Write-Host ''
    Write-Host $Title -ForegroundColor Green
    $allowed = New-Object Collections.Generic.List[string]
    for ($i = 0; $i -lt $Labels.Count; $i++) {
        $num = [string]($i + 1)
        $allowed.Add($num)
        Write-Host ("  [{0}] {1}" -f $num, $Labels[$i])
    }
    Write-Host '  [Q] 退出'
    $allowed.Add('Q')
    $allowed.Add('0')

    $pick = Read-MenuChoice -PromptText ("请选择 [1-$($Labels.Count)/Q，回车默认 $DefaultIndex]") `
        -AllowedValues @($allowed) -DefaultValue ([string]$DefaultIndex)
    if ($pick -eq 'Q' -or $pick -eq '0') { return $null }
    return $Values[[int]$pick - 1]
}

function Invoke-NativeCapture {
    param(
        [Parameter(Mandatory = $true)][string]$FilePath,
        [string[]]$Arguments = @(),
        [hashtable]$ExtraEnv = @{},
        [string]$WorkingDirectory = ''
    )
    $savedEnv = @{}
    foreach ($k in $ExtraEnv.Keys) {
        $savedEnv[$k] = [Environment]::GetEnvironmentVariable($k, 'Process')
        [Environment]::SetEnvironmentVariable($k, $ExtraEnv[$k], 'Process')
    }
    $pushed = $false
    $prevEap = $ErrorActionPreference
    $prevOutEnc = $null
    $ErrorActionPreference = 'Continue'
    try {
        try { $prevOutEnc = [Console]::OutputEncoding; [Console]::OutputEncoding = $script:Utf8NoBom } catch {}
        if ($WorkingDirectory) { Push-Location -LiteralPath $WorkingDirectory; $pushed = $true }
        $lines = @(& $FilePath @Arguments 2>&1 | ForEach-Object { Remove-AnsiAndZeroWidth ([string]$_) })
        $code = $LASTEXITCODE
    } finally {
        if ($pushed) { Pop-Location }
        if ($prevOutEnc) { try { [Console]::OutputEncoding = $prevOutEnc } catch {} }
        $ErrorActionPreference = $prevEap
        foreach ($k in $ExtraEnv.Keys) {
            [Environment]::SetEnvironmentVariable($k, $savedEnv[$k], 'Process')
        }
    }
    return [pscustomobject]@{ ExitCode = $code; Lines = $lines }
}

function Invoke-NativeStream {
    param(
        [Parameter(Mandatory = $true)][string]$FilePath,
        [string[]]$Arguments = @(),
        [string]$LogFile = '',
        [string[]]$MaskSecrets = @(),
        [hashtable]$ExtraEnv = @{},
        [string]$WorkingDirectory = ''
    )
    $savedEnv = @{}
    foreach ($k in $ExtraEnv.Keys) {
        $savedEnv[$k] = [Environment]::GetEnvironmentVariable($k, 'Process')
        [Environment]::SetEnvironmentVariable($k, $ExtraEnv[$k], 'Process')
    }
    $pushed = $false
    $prevEap = $ErrorActionPreference
    $prevOutEnc = $null
    $writer = $null
    $ErrorActionPreference = 'Continue'
    try {
        try { $prevOutEnc = [Console]::OutputEncoding; [Console]::OutputEncoding = $script:Utf8NoBom } catch {}
        if ($LogFile) {
            $logParent = [IO.Path]::GetDirectoryName($LogFile)
            if ($logParent) { [void][IO.Directory]::CreateDirectory($logParent) }
            $writer = New-Object System.IO.StreamWriter($LogFile, $true, $script:Utf8NoBom)
        }
        if ($WorkingDirectory) { Push-Location -LiteralPath $WorkingDirectory; $pushed = $true }
        & $FilePath @Arguments 2>&1 | ForEach-Object {
            $line = Remove-AnsiAndZeroWidth ([string]$_)
            foreach ($secret in $MaskSecrets) {
                if (-not [string]::IsNullOrEmpty($secret)) { $line = $line.Replace($secret, '******') }
            }
            Write-Host $line
            if ($null -ne $writer) {
                $writer.WriteLine($line)
                $writer.Flush()
            }
        }
        $code = $LASTEXITCODE
    } finally {
        if ($null -ne $writer) { $writer.Dispose() }
        if ($pushed) { Pop-Location }
        if ($prevOutEnc) { try { [Console]::OutputEncoding = $prevOutEnc } catch {} }
        $ErrorActionPreference = $prevEap
        foreach ($k in $ExtraEnv.Keys) {
            [Environment]::SetEnvironmentVariable($k, $savedEnv[$k], 'Process')
        }
    }
    return $code
}

function New-CryptoAlphanumericPassword {
    param([int]$Length = 24)
    if ($Length -lt 6) { throw '随机密码长度不能少于 6 位。' }
    $upper  = 'ABCDEFGHJKLMNPQRSTUVWXYZ'
    $lower  = 'abcdefghijkmnopqrstuvwxyz'
    $digits = '23456789'
    $all    = $upper + $lower + $digits
    $bytes  = New-Object byte[] ($Length * 4)
    $rng    = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { if ($rng -is [IDisposable]) { $rng.Dispose() } }

    $chars = New-Object char[] $Length
    $chars[0] = $upper[[BitConverter]::ToUInt16($bytes, 0) % $upper.Length]
    $chars[1] = $lower[[BitConverter]::ToUInt16($bytes, 2) % $lower.Length]
    $chars[2] = $digits[[BitConverter]::ToUInt16($bytes, 4) % $digits.Length]
    for ($i = 3; $i -lt $Length; $i++) {
        $chars[$i] = $all[[BitConverter]::ToUInt16($bytes, $i * 2) % $all.Length]
    }
    for ($i = $Length - 1; $i -gt 0; $i--) {
        $swapIdx = [BitConverter]::ToUInt16($bytes, ($Length + $i) * 2) % ($i + 1)
        $tmp = $chars[$i]
        $chars[$i] = $chars[$swapIdx]
        $chars[$swapIdx] = $tmp
    }
    return (-join $chars)
}

function Protect-LocalSecret {
    param([string]$PlainText)
    if ([string]::IsNullOrEmpty($PlainText)) { return '' }
    $sec = ConvertTo-SecureString -String $PlainText -AsPlainText -Force
    return (ConvertFrom-SecureString -SecureString $sec)
}

function Unprotect-LocalSecret {
    param([string]$CipherText)
    if ([string]::IsNullOrWhiteSpace($CipherText)) { return '' }
    $sec = ConvertTo-SecureString -String $CipherText.Trim()
    $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($sec)
    try { return [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
}

function Read-TrimmedUtf8File {
    param([Parameter(Mandatory = $true)][string]$Path)
    $lines = @([IO.File]::ReadAllLines($Path, [Text.Encoding]::UTF8) | ForEach-Object {
        $_.TrimStart([char]0xFEFF).Trim()
    } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    if ($lines.Count -eq 0) { return '' }
    return $lines[0]
}

function Write-Utf8NoBom {
    param([Parameter(Mandatory = $true)][string]$Path, [AllowEmptyString()][string]$Content = '')
    $dir = [IO.Path]::GetDirectoryName($Path)
    if ($dir) { [void][IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Content, $script:Utf8NoBom)
}

function Resolve-NormalizedPath {
    param([Parameter(Mandatory = $true)][string]$Path, [Parameter(Mandatory = $true)][string]$BaseDir)
    $cleaned = $Path.Trim().Trim('"').Trim("'")
    if ([string]::IsNullOrWhiteSpace($cleaned)) { return '' }
    if ([IO.Path]::IsPathRooted($cleaned)) { return [IO.Path]::GetFullPath($cleaned) }
    return [IO.Path]::GetFullPath((Join-Path $BaseDir $cleaned))
}

function Assert-CertPathGitSafe {
    param(
        [Parameter(Mandatory = $true)][string]$TargetPath,
        [Parameter(Mandatory = $true)][string]$RepoRoot,
        [switch]$IsFile
    )
    $fullTarget = [IO.Path]::GetFullPath($TargetPath)
    $fullRepo   = [IO.Path]::GetFullPath($RepoRoot).TrimEnd('\')
    if ($fullTarget.TrimEnd('\').Equals($fullRepo, [StringComparison]::OrdinalIgnoreCase)) {
        throw "拒绝将仓库根目录本身作为签名证书目录：$fullTarget"
    }
    $repoPrefix = $fullRepo + '\'
    if (-not $fullTarget.StartsWith($repoPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        return
    }
    if (-not (Test-Path -LiteralPath (Join-Path $fullRepo '.git'))) {
        return
    }
    $gitCmd = Get-Command 'git.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $gitCmd) { return }

    $probePath = if ($IsFile) { $fullTarget } else { Join-Path $fullTarget '_git_ignore_probe.keystore' }
    $gitCheck = Invoke-NativeCapture -FilePath $gitCmd.Source -Arguments @('-C', $fullRepo, 'check-ignore', '-q', '--', $probePath)
    if ($gitCheck.ExitCode -ne 0) {
        throw "安全拦截：拒绝在未被 .gitignore 忽略的仓库路径存放或读取签名密钥文件：$fullTarget（请将其放入 certs/ 等已忽略目录）。"
    }
}

# ============================================================================
# 2. 参数解析与帮助
# ============================================================================

function Show-Help {
    @"

用法:
  pack-android.bat [选项]

说明:
  双喜 WMS (uni-app x) Android 纯本地离线编译打包脚本（无头转译 + Gradle 编 APK）：
    - 交互向导：直接双击或无参运行时进入分步向导（目标环境 -> 构建类型 -> 证书管理）
    - 证书治理：Git 忽略强校验 + Windows DPAPI 加密凭据持久化（certs\App\signing-cert.json），
                支持无缝复用/自动导入已有本地证书、导入外部证书文件、或原子化自动生成 RSA 3072 PKCS12 证书
    - 环境切换：支持 prod（默认生产地址）与 test（自定义测试 API 地址），构建期无侵入注入，不改动源码
    - 无头转译：直接调用 node + uni.js build -p app-android（不启动 HBuilderX IDE / cli.exe）
    - 严格门禁：ZIP/DEX 结构校验 + keytool -exportcert / apksigner.jar DER SHA-256 精确比对 +
                aapt2.exe badging 校验 + 原子发布 APK 与发布清单 .json + 自动打开文件资源管理器定位 APK

常用选项:
  --target-env ENV         目标后端环境：prod（正式环境，默认）或 test（测试环境）
  --api-base-url URL       覆盖打包写入的后端 API 地址（如 http://192.168.1.50:50000 或 https://...）
  --env MODE               构建类型：release（正式签名包，默认）或 debug（本地调试包）
  --wizard                 强制进入交互式分步向导
  --cert-mode MODE         证书模式：local（使用本地证书）、import（导入外部证书）或 auto（自动生成本地证书）
  --use-cert               等同于 --cert-mode local
  --gen-cert               等同于 --cert-mode auto
  --import-cert PATH       导入外部签名证书文件（.keystore/.jks/.p12）到证书目录并加密缓存凭据
  --cert-only              仅生成/导入/校验本地证书并输出指纹，不执行导出或编译
  --cert-dir DIR           指定本地证书管理目录（默认 certs\App）
  --cert-file PATH         指定证书文件路径（local 自动读取 signing-cert.json 或发现 *.keystore/*.jks/*.p12）
  --cert-alias ALIAS       指定证书别名（local 省略时自动识别；auto 默认 shuangxi-wms）
  --cert-password-file F   指定证书密码文件（legacy 读取或显式导出路径；默认使用 DPAPI 加密缓存）
  --cert-dname DNAME       auto 模式生成证书的主题名（默认 CN=Shuangxi WMS, OU=IT, O=Shuangxi, C=CN）
  --dcloud-appkey KEY      可选：传入离线打包 dcloud_appkey（也支持写入 signing-cert.json）
  --force-gen-cert         auto 模式允许覆盖已有证书（覆盖前自动备份旧证书）

离线编译与门禁选项:
  --native-dir DIR         指定本地 Android 原生工程目录（默认自动检测 android\uniappxnativepackage）
  --module NAME            Gradle 模块名（默认 app）
  --task TASK              覆盖 Gradle 任务（默认 :<module>:assembleRelease 或 assembleDebug）
  --out-dir DIR            APK 与发布清单输出目录（默认 App\unpackage\release\apk）
  --log-dir DIR            验证与构建日志目录（默认 App\unpackage\verification）
  --require-abis LIST      release 模式下 APK 必须包含的 ABI（逗号分隔，默认 arm64-v8a；none 跳过）
  --export-only            仅执行无头转译并导出本地离线资源，不执行原生 Gradle 编译
  --skip-export            跳过前端无头转译，直接使用现有离线资源进行同步与 Gradle 编译
  --clean                  转译前先清空 App\unpackage\cache、dist 与 resources 目录
  --skip-validate          跳过默认的前置静态校验（validate:uts / validate:sfc / validate:integration）
  --validate               除前置静态校验外，额外执行 App 单元测试（node --test）
  --use-daemon             允许使用 Gradle daemon（默认 --no-daemon 防止残留 Java 锁文件）
  --packagename PKG        覆盖预期 Android 包名（默认 uni.app.UNIF188260）
  --compiler-dir DIR       指定 uni-app x 编译器插件根目录（兼容 --hx，默认自动探测）
  --hx DIR                 等同于 --compiler-dir
  --no-open                编译完成后不自动打开文件资源管理器（默认自动打开并选中 APK）
  --no-pause               非交互静默模式，结束不暂停
  -h, --help               显示本帮助

环境变量覆盖:
  WMS_ANDROID_TARGET_ENV / WMS_ANDROID_API_BASE_URL / WMS_ANDROID_ENV / WMS_NO_OPEN /
  WMS_ANDROID_CERT_DIR / WMS_ANDROID_DCLOUD_APPKEY / WMS_ANDROID_LOG_DIR /
  ANDROID_CERT_MODE / ANDROID_CERT_FILE / ANDROID_CERT_ALIAS / ANDROID_CERT_PASSWORD_FILE /
  ANDROID_CERT_PASSWORD / ANDROID_STORE_PASSWORD / ANDROID_NATIVE_PROJECT_DIR /
  ANDROID_PACKAGE_NAME / UNI_COMPILER_HOME / HBUILDERX_HOME / JAVA_HOME / ANDROID_HOME

"@ | Write-Host
}

function Parse-CliArgs {
    param([string[]]$RawArgs)
    $opts = [ordered]@{
        ShowHelp           = $false
        ForceWizard        = $false
        TargetEnv          = if ($env:WMS_ANDROID_TARGET_ENV) { $env:WMS_ANDROID_TARGET_ENV.Trim().ToLower() } else { 'prod' }
        TargetEnvExplicit  = [bool](-not [string]::IsNullOrWhiteSpace($env:WMS_ANDROID_TARGET_ENV))
        ApiBaseUrl         = if ($env:WMS_ANDROID_API_BASE_URL) { $env:WMS_ANDROID_API_BASE_URL.Trim() } else { '' }
        Environment        = if ($env:WMS_ANDROID_ENV) { $env:WMS_ANDROID_ENV.Trim().ToLower() } else { 'release' }
        EnvironmentExplicit = [bool](-not [string]::IsNullOrWhiteSpace($env:WMS_ANDROID_ENV))
        CertMode           = if ($env:ANDROID_CERT_MODE) { $env:ANDROID_CERT_MODE.Trim().ToLower() } else { '' }
        CertOnly           = $false
        ForceGenCert       = $false
        CertDir            = if ($env:WMS_ANDROID_CERT_DIR) { $env:WMS_ANDROID_CERT_DIR.Trim() } else { '' }
        CertFile           = if ($env:ANDROID_CERT_FILE) { $env:ANDROID_CERT_FILE.Trim() } else { '' }
        CertAlias          = if ($env:ANDROID_CERT_ALIAS) { $env:ANDROID_CERT_ALIAS.Trim() } else { '' }
        CertPasswordFile   = if ($env:ANDROID_CERT_PASSWORD_FILE) { $env:ANDROID_CERT_PASSWORD_FILE.Trim() } else { '' }
        CertDname          = if ($env:ANDROID_CERT_DNAME) { $env:ANDROID_CERT_DNAME.Trim() } else { 'CN=Shuangxi WMS, OU=IT, O=Shuangxi, L=China, ST=China, C=CN' }
        DCloudAppKey       = if ($env:WMS_ANDROID_DCLOUD_APPKEY) { $env:WMS_ANDROID_DCLOUD_APPKEY.Trim() } else { '' }
        PackageName        = if ($env:ANDROID_PACKAGE_NAME) { $env:ANDROID_PACKAGE_NAME.Trim() } else { 'uni.app.UNIF188260' }
        NativeDir          = if ($env:ANDROID_NATIVE_PROJECT_DIR) { $env:ANDROID_NATIVE_PROJECT_DIR.Trim() } else { '' }
        NativeDirExplicit  = [bool](-not [string]::IsNullOrWhiteSpace($env:ANDROID_NATIVE_PROJECT_DIR))
        ModuleName         = 'app'
        GradleTask         = ''
        OutputDir          = ''
        LogDir             = if ($env:WMS_ANDROID_LOG_DIR) { $env:WMS_ANDROID_LOG_DIR.Trim() } else { '' }
        RequireAbis        = @('arm64-v8a')
        ExportOnly         = $false
        SkipExport         = $false
        DoClean            = $false
        SkipValidate       = $false
        RunUnitTests       = $false
        UseGradleDaemon    = $false
        CompilerHome       = if ($env:UNI_COMPILER_HOME) { $env:UNI_COMPILER_HOME.Trim() } elseif ($env:HBUILDERX_HOME) { $env:HBUILDERX_HOME.Trim() } else { '' }
        NoOpen             = ($env:WMS_NO_OPEN -eq '1')
        NoPause            = $false
        HasExplicitBuildAction = $false
    }

    for ($i = 0; $i -lt $RawArgs.Count; $i++) {
        $arg = $RawArgs[$i]
        switch ($arg.ToLower()) {
            '-h'               { $opts.ShowHelp = $true }
            '--help'           { $opts.ShowHelp = $true }
            '/?'               { $opts.ShowHelp = $true }
            '--wizard'         { $opts.ForceWizard = $true }
            '--gen-cert'       { $opts.CertMode = 'auto';   $opts.HasExplicitBuildAction = $true }
            '--use-cert'       { $opts.CertMode = 'local';  $opts.HasExplicitBuildAction = $true }
            '--cert-only'      { $opts.CertOnly = $true;    $opts.HasExplicitBuildAction = $true }
            '--force-gen-cert' { $opts.ForceGenCert = $true }
            '--export-only'    { $opts.ExportOnly = $true;  $opts.HasExplicitBuildAction = $true }
            '--skip-export'    { $opts.SkipExport = $true;  $opts.HasExplicitBuildAction = $true }
            '--clean'          { $opts.DoClean = $true }
            '--skip-validate'  { $opts.SkipValidate = $true }
            '--validate'       { $opts.RunUnitTests = $true; $opts.SkipValidate = $false }
            '--use-daemon'     { $opts.UseGradleDaemon = $true }
            '--no-open'        { $opts.NoOpen = $true }
            '--no-pause'       { $opts.NoPause = $true }
            '-nopause'         { $opts.NoPause = $true }
            '--target-env' {
                $i++; if ($i -ge $RawArgs.Count) { throw '--target-env 缺少参数值（prod 或 test）。' }
                $opts.TargetEnv = $RawArgs[$i].Trim().ToLower()
                $opts.TargetEnvExplicit = $true
                $opts.HasExplicitBuildAction = $true
            }
            '--api-base-url' {
                $i++; if ($i -ge $RawArgs.Count) { throw '--api-base-url 缺少 URL 参数。' }
                $opts.ApiBaseUrl = $RawArgs[$i].Trim().TrimEnd('/')
                $opts.HasExplicitBuildAction = $true
            }
            '--env' {
                $i++; if ($i -ge $RawArgs.Count) { throw '--env 缺少参数值（release 或 debug）。' }
                $opts.Environment = $RawArgs[$i].Trim().ToLower()
                $opts.EnvironmentExplicit = $true
                $opts.HasExplicitBuildAction = $true
            }
            '--cert-mode' {
                $i++; if ($i -ge $RawArgs.Count) { throw '--cert-mode 缺少参数值（local、import 或 auto）。' }
                $opts.CertMode = $RawArgs[$i].Trim().ToLower()
                $opts.HasExplicitBuildAction = $true
            }
            '--import-cert' {
                $i++; if ($i -ge $RawArgs.Count) { throw '--import-cert 缺少证书文件路径参数。' }
                $opts.CertMode = 'import'
                $opts.CertFile = $RawArgs[$i].Trim()
                $opts.HasExplicitBuildAction = $true
            }
            '--cert-dir'           { $i++; if ($i -ge $RawArgs.Count) { throw '--cert-dir 缺少目录参数。' };           $opts.CertDir = $RawArgs[$i].Trim() }
            '--cert-file'          { $i++; if ($i -ge $RawArgs.Count) { throw '--cert-file 缺少路径参数。' };          $opts.CertFile = $RawArgs[$i].Trim(); $opts.HasExplicitBuildAction = $true }
            '--cert-alias'         { $i++; if ($i -ge $RawArgs.Count) { throw '--cert-alias 缺少别名参数。' };         $opts.CertAlias = $RawArgs[$i].Trim() }
            '--cert-password-file' { $i++; if ($i -ge $RawArgs.Count) { throw '--cert-password-file 缺少路径参数。' }; $opts.CertPasswordFile = $RawArgs[$i].Trim() }
            '--cert-dname'         { $i++; if ($i -ge $RawArgs.Count) { throw '--cert-dname 缺少 DN 参数。' };         $opts.CertDname = $RawArgs[$i].Trim() }
            '--dcloud-appkey'      { $i++; if ($i -ge $RawArgs.Count) { throw '--dcloud-appkey 缺少 AppKey 参数。' };  $opts.DCloudAppKey = $RawArgs[$i].Trim() }
            '--native-dir'         { $i++; if ($i -ge $RawArgs.Count) { throw '--native-dir 缺少目录参数。' };         $opts.NativeDir = $RawArgs[$i].Trim(); $opts.NativeDirExplicit = $true }
            '--module'             { $i++; if ($i -ge $RawArgs.Count) { throw '--module 缺少模块名。' };               $opts.ModuleName = $RawArgs[$i].Trim() }
            '--task'               { $i++; if ($i -ge $RawArgs.Count) { throw '--task 缺少 Gradle 任务名。' };         $opts.GradleTask = $RawArgs[$i].Trim() }
            '--out-dir'            { $i++; if ($i -ge $RawArgs.Count) { throw '--out-dir 缺少输出目录。' };            $opts.OutputDir = $RawArgs[$i].Trim() }
            '--log-dir'            { $i++; if ($i -ge $RawArgs.Count) { throw '--log-dir 缺少日志目录。' };            $opts.LogDir = $RawArgs[$i].Trim() }
            '--packagename'        { $i++; if ($i -ge $RawArgs.Count) { throw '--packagename 缺少包名。' };            $opts.PackageName = $RawArgs[$i].Trim() }
            '--compiler-dir'       { $i++; if ($i -ge $RawArgs.Count) { throw '--compiler-dir 缺少编译器目录。' };     $opts.CompilerHome = $RawArgs[$i].Trim() }
            '--hx'                 { $i++; if ($i -ge $RawArgs.Count) { throw '--hx 缺少编译器根目录。' };             $opts.CompilerHome = $RawArgs[$i].Trim() }
            '--require-abis' {
                $i++; if ($i -ge $RawArgs.Count) { throw '--require-abis 缺少 ABI 列表。' }
                $rawAbis = $RawArgs[$i].Trim()
                if ($rawAbis -ieq 'none' -or [string]::IsNullOrWhiteSpace($rawAbis)) {
                    $opts.RequireAbis = @()
                } else {
                    $opts.RequireAbis = @($rawAbis.Split(',') | ForEach-Object { $_.Trim() } | Where-Object { $_ })
                }
            }
            default { throw "未知参数：$arg（使用 --help 查看全部选项）" }
        }
    }

    if ($opts.TargetEnv -notin @('prod', 'test')) { throw "无效 --target-env：$($opts.TargetEnv)（仅支持 prod 或 test）。" }
    if ($opts.Environment -notin @('release', 'debug')) { throw "无效 --env：$($opts.Environment)（仅支持 release 或 debug）。" }
    if ($opts.CertMode -and ($opts.CertMode -notin @('local', 'auto', 'import'))) { throw "无效 --cert-mode：$($opts.CertMode)（仅支持 local、import 或 auto）。" }
    if ($opts.ExportOnly -and $opts.SkipExport) { throw '--export-only 与 --skip-export 不能同时使用。' }
    if ($opts.ApiBaseUrl -and ($opts.ApiBaseUrl -notmatch '^https?://[^\s/$.?#].[^\s]*$')) {
        throw "无效 --api-base-url：$($opts.ApiBaseUrl)（必须以 http:// 或 https:// 开头）。"
    }
    return [pscustomobject]$opts
}

# ============================================================================
# 3. 清单读取、默认后端地址读取与本地工具链探测
# ============================================================================

function Read-AppManifest {
    param([Parameter(Mandatory = $true)][string]$AppDir)
    $path = Join-Path $AppDir 'manifest.json'
    if (-not [IO.File]::Exists($path)) { throw "未找到 manifest.json：$path" }
    $m = Get-Content -LiteralPath $path -Raw -Encoding UTF8 | ConvertFrom-Json
    $codeNum = 0
    if (-not [int]::TryParse([string]$m.versionCode, [ref]$codeNum) -or $codeNum -lt 1) {
        throw "manifest.json 中的 versionCode 必须为正整数：$($m.versionCode)"
    }
    if ([string]::IsNullOrWhiteSpace([string]$m.appid) -or [string]::IsNullOrWhiteSpace([string]$m.versionName) -or ([string]$m.versionName -match '[\x00-\x1f\x7f]')) {
        throw 'manifest.json 中的 appid 或 versionName 无效。'
    }

    # App/config/index.ts 中的 appId、config.version、fallbackVersionCode 均以 manifest.json 为唯一真源，
    # 在编译期由 App/vite.config.ts 自动注入，并在转译完成后断言 Kotlin 产物。

    $prodApiUrl = 'https://wmsx.api.goexc.cn:1443'
    $endpointsPath = Join-Path $AppDir 'config\endpoints.ts'
    if ([IO.File]::Exists($endpointsPath)) {
        $epText = [IO.File]::ReadAllText($endpointsPath, [Text.Encoding]::UTF8)
        if ($epText -match 'export\s+const\s+apiBaseUrl\s*=\s*["'']([^"'']+)["'']') {
            $prodApiUrl = $Matches[1].Trim().TrimEnd('/')
        }
    }

    return [pscustomobject]@{
        Path        = $path
        Name        = [string]$m.name
        AppId       = [string]$m.appid
        VersionName = [string]$m.versionName
        VersionCode = $codeNum
        ProdApiUrl  = $prodApiUrl
    }
}

function Find-UniCompilerToolchain {
    param([string]$PreferredHome)
    $candidates = New-Object Collections.Generic.List[string]
    if ($PreferredHome) { $candidates.Add($PreferredHome) }
    foreach ($p in @('D:\Program Files (x86)\HBuilderX', 'D:\Program Files\HBuilderX', 'C:\Program Files (x86)\HBuilderX', 'C:\Program Files\HBuilderX')) {
        $candidates.Add($p)
    }
    foreach ($root in @('D:\Program Files', 'D:\Program Files (x86)', 'C:\Program Files', 'C:\Program Files (x86)')) {
        if (Test-Path -LiteralPath $root -PathType Container) {
            Get-ChildItem -LiteralPath $root -Directory -Filter 'HBuilderX*' -ErrorAction SilentlyContinue |
                Sort-Object Name -Descending | ForEach-Object { $candidates.Add($_.FullName) }
        }
    }
    foreach ($dir in $candidates) {
        if ([string]::IsNullOrWhiteSpace($dir)) { continue }
        $fullDir = [IO.Path]::GetFullPath($dir)
        $pluginsRoot = Join-Path $fullDir 'plugins'
        $nodeExe = Join-Path $pluginsRoot 'node\node.exe'
        $nodeModules = Join-Path $pluginsRoot 'uniapp-cli-vite\node_modules'
        $uniJs = Join-Path $nodeModules '@dcloudio\vite-plugin-uni\bin\uni.js'
        if ([IO.File]::Exists($nodeExe) -and [IO.File]::Exists($uniJs)) {
            return [pscustomobject]@{
                RootDir     = $fullDir
                PluginsRoot = $pluginsRoot
                NodeExe     = $nodeExe
                NodeModules = $nodeModules
                UniCliJs    = $uniJs
            }
        }
    }
    return $null
}

function Test-ValidAndroidHostProject {
    param([string]$CandidatePath)
    if ([string]::IsNullOrWhiteSpace($CandidatePath) -or -not (Test-Path -LiteralPath $CandidatePath -PathType Container)) {
        return $false
    }
    $hasSettings = [IO.File]::Exists((Join-Path $CandidatePath 'settings.gradle')) -or
                   [IO.File]::Exists((Join-Path $CandidatePath 'settings.gradle.kts'))
    return $hasSettings
}

function Save-OfflineHostConfig {
    param([string]$JsonPath, [string]$HostPath, [string]$DCloudAppKey = '')
    $obj = [ordered]@{
        android_project_dir = $HostPath
        updated_at          = (Get-Date).ToString('o')
    }
    if (-not [string]::IsNullOrWhiteSpace($DCloudAppKey)) {
        $obj['dcloud_appkey'] = $DCloudAppKey.Trim()
    }
    Write-Utf8NoBom -Path $JsonPath -Content ($obj | ConvertTo-Json -Depth 4)
}

function Resolve-NativeProjectDir {
    param(
        [string]$ConfiguredDir,
        [bool]$IsExplicit,
        [string]$AppDir,
        [string]$RepoRoot,
        [string]$CertsDir
    )
    $hostJsonPath = Join-Path $CertsDir 'offline-host.json'
    $savedAppKey = ''
    $savedHostDir = ''
    $hadStaleSaved = $false

    if ([IO.File]::Exists($hostJsonPath)) {
        try {
            $cfg = Get-Content -LiteralPath $hostJsonPath -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($null -ne $cfg.PSObject.Properties['dcloud_appkey']) {
                $savedAppKey = ([string]$cfg.dcloud_appkey).Trim()
            }
            if ($null -ne $cfg.PSObject.Properties['android_project_dir']) {
                $candSaved = ([string]$cfg.android_project_dir).Trim()
                if (-not [string]::IsNullOrWhiteSpace($candSaved)) {
                    if (Test-ValidAndroidHostProject -CandidatePath $candSaved) {
                        $savedHostDir = [IO.Path]::GetFullPath($candSaved)
                    } else {
                        $hadStaleSaved = $true
                    }
                }
            }
        } catch {
            $savedHostDir = ''
        }
    }

    if ($ConfiguredDir) {
        $resolved = Resolve-NormalizedPath -Path $ConfiguredDir -BaseDir $RepoRoot
        if (-not (Test-Path -LiteralPath $resolved -PathType Container)) {
            throw "指定的 Android 原生工程目录不存在：$resolved"
        }
        if (-not (Test-ValidAndroidHostProject -CandidatePath $resolved)) {
            $nested = Join-Path $resolved 'uniappxnativepackage'
            if (Test-ValidAndroidHostProject -CandidatePath $nested) {
                $resolved = $nested
            } else {
                throw "指定目录缺少 settings.gradle / settings.gradle.kts，不是有效的 Android Gradle 工程：$resolved"
            }
        }
        return [pscustomobject]@{ NativeDir = $resolved; SavedAppKey = $savedAppKey }
    }
    if ($IsExplicit) {
        return [pscustomobject]@{ NativeDir = ''; SavedAppKey = $savedAppKey }
    }

    $defaultHost = ''
    foreach ($cand in @(
        (Join-Path $AppDir 'native-android'),
        (Join-Path $RepoRoot 'android'),
        (Join-Path $RepoRoot 'android\uniappxnativepackage')
    )) {
        if (Test-ValidAndroidHostProject -CandidatePath $cand) {
            $defaultHost = [IO.Path]::GetFullPath($cand)
            break
        }
    }

    if ($savedHostDir) {
        return [pscustomobject]@{ NativeDir = $savedHostDir; SavedAppKey = $savedAppKey }
    }
    if ($defaultHost) {
        if ($hadStaleSaved) {
            try {
                Assert-CertPathGitSafe -TargetPath $CertsDir -RepoRoot $RepoRoot
                Save-OfflineHostConfig -JsonPath $hostJsonPath -HostPath $defaultHost -DCloudAppKey $savedAppKey
                Write-Warn "已自动修复失效的 offline-host.json，回退至项目内置离线工程：$defaultHost"
            } catch {}
        }
        return [pscustomobject]@{ NativeDir = $defaultHost; SavedAppKey = $savedAppKey }
    }
    return [pscustomobject]@{ NativeDir = ''; SavedAppKey = $savedAppKey }
}

function Resolve-LocalToolchain {
    param([string]$HxDir, [string]$NativeDir)

    # 1. Java / Keytool：JAVA_HOME -> Android Studio JBR -> PATH -> HBuilderX 内置 Corretto
    $javaHome = if ($env:JAVA_HOME) { $env:JAVA_HOME.Trim().Trim('"') } else { '' }
    if (-not $javaHome -and [IO.File]::Exists("$env:ProgramFiles\Android\Android Studio\jbr\bin\java.exe")) {
        $javaHome = "$env:ProgramFiles\Android\Android Studio\jbr"
    }
    $javaExe = if ($javaHome -and [IO.File]::Exists((Join-Path $javaHome 'bin\java.exe'))) {
        Join-Path $javaHome 'bin\java.exe'
    } else { '' }

    if (-not $javaExe) {
        $jCmd = Get-Command 'java.exe' -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($jCmd) { $javaExe = $jCmd.Source; $javaHome = Split-Path -Parent (Split-Path -Parent $javaExe) }
    }
    if (-not $javaExe -and $HxDir -and [IO.File]::Exists((Join-Path $HxDir 'plugins\amazon-corretto\bin\java.exe'))) {
        $javaHome = Join-Path $HxDir 'plugins\amazon-corretto'
        $javaExe = Join-Path $javaHome 'bin\java.exe'
    }
    $keytoolExe = if ($javaExe -and [IO.File]::Exists((Join-Path (Split-Path -Parent $javaExe) 'keytool.exe'))) {
        Join-Path (Split-Path -Parent $javaExe) 'keytool.exe'
    } else { '' }

    # 2. Android SDK：local.properties sdk.dir -> ANDROID_HOME -> ANDROID_SDK_ROOT -> %LOCALAPPDATA%\Android\Sdk
    $sdk = if ($env:ANDROID_HOME) { $env:ANDROID_HOME.Trim().Trim('"') } elseif ($env:ANDROID_SDK_ROOT) { $env:ANDROID_SDK_ROOT.Trim().Trim('"') } else { '' }
    if ($NativeDir) {
        $localProps = Join-Path $NativeDir 'local.properties'
        if ([IO.File]::Exists($localProps)) {
            $sdkLine = Get-Content -LiteralPath $localProps | Where-Object { $_ -match '^\s*sdk\.dir\s*=' } | Select-Object -Last 1
            if ($sdkLine) { $sdk = ($sdkLine -split '=', 2)[1].Trim() -replace '\\([:\\ ])', '$1' }
        }
    }
    if (-not $sdk -and $env:LOCALAPPDATA) {
        $defaultSdk = Join-Path $env:LOCALAPPDATA 'Android\Sdk'
        if (Test-Path -LiteralPath $defaultSdk -PathType Container) { $sdk = $defaultSdk }
    }

    # 3. Build Tools（自动取最高版本，定位 aapt2.exe、zipalign.exe 与 lib\apksigner.jar）
    $buildToolsDir = ''
    $aapt2Exe      = ''
    $zipAlignExe   = ''
    $apkSignerJar  = ''
    if ($sdk) {
        $btRoot = Join-Path $sdk 'build-tools'
        if (Test-Path -LiteralPath $btRoot -PathType Container) {
            $btCandidates = @(Get-ChildItem -LiteralPath $btRoot -Directory -ErrorAction SilentlyContinue | Sort-Object {
                $ver = $null
                if ([Version]::TryParse(($_.Name -replace '[^0-9.]', ''), [ref]$ver)) { $ver } else { [Version]'0.0.0' }
            } -Descending)
            foreach ($bt in $btCandidates) {
                $candAapt   = Join-Path $bt.FullName 'aapt2.exe'
                $candSigner = Join-Path $bt.FullName 'lib\apksigner.jar'
                if ([IO.File]::Exists($candAapt) -and [IO.File]::Exists($candSigner)) {
                    $buildToolsDir = $bt.FullName
                    $aapt2Exe      = $candAapt
                    $apkSignerJar  = $candSigner
                    $candZipAlign  = Join-Path $bt.FullName 'zipalign.exe'
                    if ([IO.File]::Exists($candZipAlign)) { $zipAlignExe = $candZipAlign }
                    break
                }
            }
        }
    }

    # 4. 兜底 Gradle 与 Node（前置校验使用）
    $gradleExe = ''
    $gCmd = Get-Command 'gradle.bat' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($gCmd) { $gradleExe = $gCmd.Source }
    elseif ([IO.File]::Exists('D:\gradle-8.14.5\bin\gradle.bat')) { $gradleExe = 'D:\gradle-8.14.5\bin\gradle.bat' }

    $systemNodeExe = ''
    $nCmd = Get-Command 'node.exe' -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($nCmd) { $systemNodeExe = $nCmd.Source }

    return [pscustomobject]@{
        JavaHome      = $javaHome
        JavaExe       = $javaExe
        KeytoolExe    = $keytoolExe
        AndroidHome   = $sdk
        BuildToolsDir = $buildToolsDir
        Aapt2Exe      = $aapt2Exe
        ZipAlignExe   = $zipAlignExe
        ApkSignerJar  = $apkSignerJar
        GradleExe     = $gradleExe
        SystemNodeExe = $systemNodeExe
    }
}

# ============================================================================
# 4. 本地签名证书管理（Git 安全拦截 + DPAPI 加密持久化 + 外部导入 + 原子生成）
# ============================================================================

function Get-LocalKeystoreCandidates {
    param([Parameter(Mandatory = $true)][string]$CertsDir)
    if (-not (Test-Path -LiteralPath $CertsDir -PathType Container)) { return @() }
    return @(
        Get-ChildItem -LiteralPath $CertsDir -File -ErrorAction SilentlyContinue |
            Where-Object {
                ($_.Extension -ieq '.keystore' -or $_.Extension -ieq '.jks' -or $_.Extension -ieq '.p12') -and
                ($_.Name -notmatch '\.bak-')
            } |
            Sort-Object LastWriteTime -Descending
    )
}

function New-AndroidSigningStore {
    param(
        [Parameter(Mandatory = $true)][string]$KeytoolExe,
        [Parameter(Mandatory = $true)][string]$StorePath,
        [Parameter(Mandatory = $true)][string]$Alias,
        [Parameter(Mandatory = $true)][string]$StorePassword,
        [Parameter(Mandatory = $true)][string]$KeyPassword,
        [Parameter(Mandatory = $true)][string]$Dname
    )
    if ($StorePassword.Length -lt 6 -or $KeyPassword.Length -lt 6) {
        throw '生成 Android 签名密钥库时，密钥库密码和私钥密码均需至少 6 个字符。'
    }
    $directory = [IO.Path]::GetDirectoryName($StorePath)
    [void][IO.Directory]::CreateDirectory($directory)

    $stage = Join-Path $directory ('.android-' + [Guid]::NewGuid().ToString('N') + '.keystore')
    try {
        $res = Invoke-NativeCapture -FilePath $KeytoolExe -Arguments @(
            '-genkeypair', '-noprompt',
            '-storetype', 'PKCS12',
            '-keystore', $stage,
            '-alias', $Alias,
            '-storepass:env', 'WMS_KT_SP',
            '-keypass:env', 'WMS_KT_KP',
            '-keyalg', 'RSA', '-keysize', '3072', '-sigalg', 'SHA256withRSA',
            '-validity', '36500',
            '-dname', $Dname,
            '-J-Duser.language=en', '-J-Duser.country=US'
        ) -ExtraEnv @{ WMS_KT_SP = $StorePassword; WMS_KT_KP = $KeyPassword }

        if ($res.ExitCode -ne 0) {
            throw "keytool 生成 Android 签名密钥库失败：$($res.Lines -join [Environment]::NewLine)"
        }
        try {
            [IO.File]::Move($stage, $StorePath)
            Write-Ok "已原子创建 Android 本地正式签名密钥库：$StorePath（别名 $Alias）。"
        } catch [IO.IOException] {
            if (-not [IO.File]::Exists($StorePath)) { throw }
            Write-Warn "目标路径已存在密钥库 $StorePath，已保留原文件未覆盖。"
        }
    } finally {
        if ([IO.File]::Exists($stage)) { [IO.File]::Delete($stage) }
    }
}

function Export-KeystoreSignerDetails {
    param(
        [Parameter(Mandatory = $true)][string]$KeytoolExe,
        [Parameter(Mandatory = $true)][string]$StorePath,
        [Parameter(Mandatory = $true)][string]$Alias,
        [Parameter(Mandatory = $true)][string]$StorePassword,
        [Parameter(Mandatory = $true)][string]$StageDir
    )
    [void][IO.Directory]::CreateDirectory($StageDir)
    $cerStage = Join-Path $StageDir ('.signer-' + [Guid]::NewGuid().ToString('N') + '.cer')
    try {
        $expRes = Invoke-NativeCapture -FilePath $KeytoolExe -Arguments @(
            '-J-Duser.language=en', '-exportcert',
            '-keystore', $StorePath, '-alias', $Alias,
            '-storepass:env', 'WMS_KT_SP', '-file', $cerStage
        ) -ExtraEnv @{ WMS_KT_SP = $StorePassword }
        if ($expRes.ExitCode -ne 0 -or -not [IO.File]::Exists($cerStage)) {
            throw "未能从指定的密钥库和别名读取签名证书（文件：$StorePath，别名：$Alias）。"
        }
        $cerBytes = [IO.File]::ReadAllBytes($cerStage)
        $sha256Alg = [Security.Cryptography.SHA256]::Create()
        $sha1Alg = [Security.Cryptography.SHA1]::Create()
        try {
            $sha256Raw   = [BitConverter]::ToString($sha256Alg.ComputeHash($cerBytes)).Replace('-', '').ToLowerInvariant()
            $sha1Colon   = [BitConverter]::ToString($sha1Alg.ComputeHash($cerBytes)).Replace('-', ':')
            $sha256Colon = [BitConverter]::ToString($sha256Alg.ComputeHash($cerBytes)).Replace('-', ':')
        } finally {
            $sha256Alg.Dispose()
            $sha1Alg.Dispose()
        }
    } finally {
        if ([IO.File]::Exists($cerStage)) { [IO.File]::Delete($cerStage) }
    }

    $valid = ''
    $listRes = Invoke-NativeCapture -FilePath $KeytoolExe -Arguments @(
        '-J-Duser.language=en', '-J-Duser.country=US', '-J-Dstdout.encoding=UTF-8', '-J-Dsun.stdout.encoding=UTF-8',
        '-list', '-v', '-keystore', $StorePath, '-alias', $Alias, '-storepass:env', 'WMS_KT_SP'
    ) -ExtraEnv @{ WMS_KT_SP = $StorePassword }
    if ($listRes.ExitCode -eq 0) {
        foreach ($line in $listRes.Lines) {
            if ($line -match '^\s*Valid from:\s*(.+)$') { $valid = $Matches[1].Trim(); break }
        }
    }

    return [pscustomobject]@{
        SignerSha256Raw   = $sha256Raw
        SignerSha256Colon = $sha256Colon
        SignerSha1Colon   = $sha1Colon
        Valid             = $valid
    }
}

function Get-KeystorePrivateKeyAliases {
    param([string]$KeytoolExe, [string]$StorePath, [string]$StorePassword)
    $res = Invoke-NativeCapture -FilePath $KeytoolExe -Arguments @(
        '-J-Duser.language=en', '-J-Duser.country=US', '-J-Dstdout.encoding=UTF-8', '-J-Dsun.stdout.encoding=UTF-8',
        '-list', '-v', '-keystore', $StorePath, '-storepass:env', 'WMS_KT_SP'
    ) -ExtraEnv @{ WMS_KT_SP = $StorePassword }
    if ($res.ExitCode -ne 0) { throw "读取 Android 签名密钥库失败，请检查密钥库路径与密码：$StorePath" }

    $aliases = New-Object Collections.Generic.List[string]
    $currentAlias = ''
    foreach ($line in $res.Lines) {
        if ($line -cmatch '^Alias name:\s*(.+)$') { $currentAlias = $Matches[1].Trim() }
        elseif ($line -ceq 'Entry type: PrivateKeyEntry' -and $currentAlias) {
            if (-not $aliases.Contains($currentAlias)) { $aliases.Add($currentAlias) }
            $currentAlias = ''
        }
    }
    return @($aliases)
}

function Save-SigningCertRecord {
    param(
        [Parameter(Mandatory = $true)][string]$JsonPath,
        [Parameter(Mandatory = $true)][string]$RepoRoot,
        [Parameter(Mandatory = $true)][string]$Source,
        [Parameter(Mandatory = $true)][string]$StorePath,
        [Parameter(Mandatory = $true)][string]$Alias,
        [Parameter(Mandatory = $true)][string]$StorePassword,
        [Parameter(Mandatory = $true)][string]$KeyPassword,
        [Parameter(Mandatory = $true)][string]$Sha1Colon,
        [Parameter(Mandatory = $true)][string]$Sha256Colon,
        [string]$DCloudAppKey = ''
    )
    Assert-CertPathGitSafe -TargetPath ([IO.Path]::GetDirectoryName($JsonPath)) -RepoRoot $RepoRoot
    $record = [ordered]@{
        source               = $Source
        keystore_file        = [IO.Path]::GetFullPath($StorePath)
        key_alias            = $Alias
        secret_protection    = 'dpapi-current-user'
        store_password_dpapi = (Protect-LocalSecret -PlainText $StorePassword)
        key_password_dpapi   = (Protect-LocalSecret -PlainText $KeyPassword)
        sha1                 = $Sha1Colon
        sha256               = $Sha256Colon
        saved_at             = (Get-Date).ToString('o')
    }
    if (-not [string]::IsNullOrWhiteSpace($DCloudAppKey)) {
        $record['dcloud_appkey'] = $DCloudAppKey.Trim()
    }
    Write-Utf8NoBom -Path $JsonPath -Content ($record | ConvertTo-Json -Depth 4)
}

function Load-SigningCertRecord {
    param(
        [Parameter(Mandatory = $true)][string]$JsonPath,
        [Parameter(Mandatory = $true)][string]$RepoRoot,
        [Parameter(Mandatory = $true)][string]$KeytoolExe,
        [Parameter(Mandatory = $true)][string]$StageDir
    )
    if (-not [IO.File]::Exists($JsonPath)) { return $null }
    try {
        $data = Get-Content -LiteralPath $JsonPath -Raw -Encoding UTF8 | ConvertFrom-Json
        $ksFile = if ($null -ne $data.PSObject.Properties['keystore_file']) { ([string]$data.keystore_file).Trim() } else { '' }
        $alias  = if ($null -ne $data.PSObject.Properties['key_alias'])     { ([string]$data.key_alias).Trim() } else { '' }
        if (-not $ksFile -or -not $alias -or -not [IO.File]::Exists($ksFile)) { return $null }

        $migratedLegacy = $false
        $storePass = ''
        $keyPass   = ''
        if ($null -ne $data.PSObject.Properties['store_password_dpapi'] -and -not [string]::IsNullOrWhiteSpace([string]$data.store_password_dpapi)) {
            try { $storePass = Unprotect-LocalSecret -CipherText ([string]$data.store_password_dpapi) }
            catch {
                Write-Warn "已缓存的凭据文件 $JsonPath 无法在当前 Windows 账户下解密（可能来自其他电脑或账户），将回退至环境变量/密码文件/手动输入。"
                return $null
            }
        } elseif ($null -ne $data.PSObject.Properties['store_password'] -and -not [string]::IsNullOrWhiteSpace([string]$data.store_password)) {
            $storePass = [string]$data.store_password
            $migratedLegacy = $true
        }

        if ($null -ne $data.PSObject.Properties['key_password_dpapi'] -and -not [string]::IsNullOrWhiteSpace([string]$data.key_password_dpapi)) {
            try { $keyPass = Unprotect-LocalSecret -CipherText ([string]$data.key_password_dpapi) }
            catch { return $null }
        } elseif ($null -ne $data.PSObject.Properties['key_password'] -and -not [string]::IsNullOrWhiteSpace([string]$data.key_password)) {
            $keyPass = [string]$data.key_password
            $migratedLegacy = $true
        }
        if ([string]::IsNullOrWhiteSpace($storePass)) { return $null }
        if ([string]::IsNullOrWhiteSpace($keyPass))   { $keyPass = $storePass }

        $details = Export-KeystoreSignerDetails -KeytoolExe $KeytoolExe -StorePath $ksFile -Alias $alias -StorePassword $storePass -StageDir $StageDir
        $sourceVal = if ($null -ne $data.PSObject.Properties['source'] -and -not [string]::IsNullOrWhiteSpace([string]$data.source)) { [string]$data.source } else { 'local' }
        $appKey    = if ($null -ne $data.PSObject.Properties['dcloud_appkey']) { ([string]$data.dcloud_appkey).Trim() } else { '' }

        if ($migratedLegacy) {
            try {
                Save-SigningCertRecord -JsonPath $JsonPath -RepoRoot $RepoRoot -Source $sourceVal -StorePath $ksFile -Alias $alias `
                    -StorePassword $storePass -KeyPassword $keyPass -Sha1Colon $details.SignerSha1Colon -Sha256Colon $details.SignerSha256Colon -DCloudAppKey $appKey
                Write-Info "已自动将旧版明文证书记录升级为 Windows DPAPI 加密：$JsonPath"
            } catch {}
        }

        return [pscustomobject]@{
            ConfigPath        = $JsonPath
            SourceMode        = "local (已缓存 DPAPI 凭据: $sourceVal)"
            StorePath         = [IO.Path]::GetFullPath($ksFile)
            Alias             = $alias
            PasswordFile      = ''
            StorePassword     = $storePass
            KeyPassword       = $keyPass
            SignerSha256Raw   = $details.SignerSha256Raw
            SignerSha256Colon = $details.SignerSha256Colon
            SignerSha1Colon   = $details.SignerSha1Colon
            Valid             = $details.Valid
            DCloudAppKey      = $appKey
        }
    } catch {
        return $null
    }
}

function Try-AutoImportLegacyCert {
    param(
        [Parameter(Mandatory = $true)][string]$CertsDir,
        [Parameter(Mandatory = $true)][string]$JsonPath,
        [Parameter(Mandatory = $true)][string]$RepoRoot,
        [Parameter(Mandatory = $true)][string]$KeytoolExe,
        [Parameter(Mandatory = $true)][string]$StageDir
    )
    $candidates = @(Get-LocalKeystoreCandidates -CertsDir $CertsDir)
    if ($candidates.Count -ne 1) { return $null }
    $ksFile = $candidates[0].FullName

    $foundPass = ''
    $foundPassFile = ''
    foreach ($pfName in @('证书密码.txt', 'password.txt', 'dcloud-password.txt')) {
        $pf = Join-Path $CertsDir $pfName
        if ([IO.File]::Exists($pf)) {
            $val = Read-TrimmedUtf8File -Path $pf
            if (-not [string]::IsNullOrWhiteSpace($val)) {
                $foundPass = $val
                $foundPassFile = $pf
                break
            }
        }
    }
    if ([string]::IsNullOrWhiteSpace($foundPass)) { return $null }

    try {
        $aliases = @(Get-KeystorePrivateKeyAliases -KeytoolExe $KeytoolExe -StorePath $ksFile -StorePassword $foundPass)
        if ($aliases.Count -ne 1) { return $null }
        $alias = $aliases[0]
        $details = Export-KeystoreSignerDetails -KeytoolExe $KeytoolExe -StorePath $ksFile -Alias $alias -StorePassword $foundPass -StageDir $StageDir

        Save-SigningCertRecord -JsonPath $JsonPath -RepoRoot $RepoRoot -Source 'auto-imported-legacy' -StorePath $ksFile -Alias $alias `
            -StorePassword $foundPass -KeyPassword $foundPass -Sha1Colon $details.SignerSha1Colon -Sha256Colon $details.SignerSha256Colon
        Write-Ok "已自动发现本地证书并加密缓存凭据至 $JsonPath（DPAPI 当前用户加密；原密码文件已保留未删除）。"

        return [pscustomobject]@{
            ConfigPath        = $JsonPath
            SourceMode        = 'local (自动导入本地证书并加密缓存)'
            StorePath         = [IO.Path]::GetFullPath($ksFile)
            Alias             = $alias
            PasswordFile      = $foundPassFile
            StorePassword     = $foundPass
            KeyPassword       = $foundPass
            SignerSha256Raw   = $details.SignerSha256Raw
            SignerSha256Colon = $details.SignerSha256Colon
            SignerSha1Colon   = $details.SignerSha1Colon
            Valid             = $details.Valid
            DCloudAppKey      = ''
        }
    } catch {
        return $null
    }
}

function Import-ExternalSigningCert {
    param(
        [Parameter(Mandatory = $true)][pscustomobject]$Opts,
        [Parameter(Mandatory = $true)][string]$CertsDir,
        [Parameter(Mandatory = $true)][string]$JsonPath,
        [Parameter(Mandatory = $true)][string]$RepoRoot,
        [Parameter(Mandatory = $true)][string]$StageDir,
        [Parameter(Mandatory = $true)][string]$KeytoolExe,
        [Parameter(Mandatory = $true)][bool]$Interactive,
        [string]$PreservedAppKey = ''
    )
    Assert-CertPathGitSafe -TargetPath $CertsDir -RepoRoot $RepoRoot

    $inputPath = $Opts.CertFile
    if ([string]::IsNullOrWhiteSpace($inputPath)) {
        if (-not $Interactive) { throw '非交互模式下导入外部证书必须通过 --import-cert / --cert-file 指定证书文件路径。' }
        $inputPath = Read-BuildValue -Prompt '请输入外部签名证书文件路径（.keystore/.jks/.p12，支持直接拖入）'
    }
    $fullInput = Resolve-NormalizedPath -Path $inputPath -BaseDir $RepoRoot
    if (-not [IO.File]::Exists($fullInput)) {
        throw "要导入的签名证书文件不存在：$fullInput"
    }
    Assert-CertPathGitSafe -TargetPath $fullInput -RepoRoot $RepoRoot -IsFile

    $storePassword = if ($env:ANDROID_STORE_PASSWORD) { $env:ANDROID_STORE_PASSWORD.Trim() }
                     elseif ($env:ANDROID_CERT_PASSWORD) { $env:ANDROID_CERT_PASSWORD.Trim() } else { '' }
    $keyPassword   = if ($env:ANDROID_CERT_PASSWORD) { $env:ANDROID_CERT_PASSWORD.Trim() } else { '' }

    if (-not $storePassword -and $Opts.CertPasswordFile) {
        $pf = Resolve-NormalizedPath -Path $Opts.CertPasswordFile -BaseDir $RepoRoot
        if ([IO.File]::Exists($pf)) { $storePassword = Read-TrimmedUtf8File -Path $pf }
    }
    if (-not $storePassword) {
        if (-not $Interactive) { throw '导入外部证书需要提供密码（设置 ANDROID_CERT_PASSWORD / ANDROID_STORE_PASSWORD 或 --cert-password-file）。' }
        $storePassword = Read-BuildValue -Prompt "请输入证书 $fullInput 的密钥库密码" -Secret
    }
    if (-not $keyPassword) {
        if ($Interactive) {
            $optKeyPass = Read-BuildValue -Prompt '私钥密码（回车默认与密钥库密码相同）' -Secret -AllowEmpty
            $keyPassword = if ([string]::IsNullOrWhiteSpace($optKeyPass)) { $storePassword } else { $optKeyPass }
        } else {
            $keyPassword = $storePassword
        }
    }

    $alias = $Opts.CertAlias
    if ([string]::IsNullOrWhiteSpace($alias)) {
        $aliases = @(Get-KeystorePrivateKeyAliases -KeytoolExe $KeytoolExe -StorePath $fullInput -StorePassword $storePassword)
        if ($aliases.Count -eq 0) { throw "导入的密钥库中不含可用私钥（PrivateKeyEntry）：$fullInput" }
        if ($aliases.Count -eq 1) {
            $alias = $aliases[0]
            Write-Info "自动识别签名别名：$alias"
        } elseif ($Interactive) {
            $alias = Select-BuildItem -Title '证书包含多个签名别名，请选择：' -Labels $aliases -Values $aliases -DefaultIndex 1
            if (-not $alias) { return $null }
        } else {
            throw "证书包含多个签名别名（$($aliases -join '、')），请通过 --cert-alias 指定。"
        }
    }

    $details = Export-KeystoreSignerDetails -KeytoolExe $KeytoolExe -StorePath $fullInput -Alias $alias -StorePassword $storePassword -StageDir $StageDir

    [void][IO.Directory]::CreateDirectory($CertsDir)
    $fullCertsDir = [IO.Path]::GetFullPath($CertsDir).TrimEnd('\')
    $srcDir = [IO.Path]::GetDirectoryName($fullInput).TrimEnd('\')
    $managedPath = $fullInput
    if (-not $srcDir.Equals($fullCertsDir, [StringComparison]::OrdinalIgnoreCase)) {
        $leafName = [IO.Path]::GetFileName($fullInput)
        $managedPath = Join-Path $fullCertsDir $leafName
        if ([IO.File]::Exists($managedPath)) {
            $bakPath = "$managedPath.bak-$(Get-Date -Format 'yyyyMMdd-HHmmss')"
            [IO.File]::Move($managedPath, $bakPath)
            Write-Warn "证书目录已有同名文件，已自动备份至：$bakPath"
        }
        Copy-Item -LiteralPath $fullInput -Destination $managedPath -Force
        Write-Ok "已复制外部证书至受管目录：$managedPath"
    }

    $effectiveAppKey = if ($Opts.DCloudAppKey) { $Opts.DCloudAppKey } else { $PreservedAppKey }
    Save-SigningCertRecord -JsonPath $JsonPath -RepoRoot $RepoRoot -Source 'imported-keystore' -StorePath $managedPath -Alias $alias `
        -StorePassword $storePassword -KeyPassword $keyPassword -Sha1Colon $details.SignerSha1Colon -Sha256Colon $details.SignerSha256Colon -DCloudAppKey $effectiveAppKey

    Write-Ok "已验证外部证书并加密保存凭据至：$JsonPath（DPAPI 当前用户加密）"
    return [pscustomobject]@{
        ConfigPath        = $JsonPath
        SourceMode        = 'import (已导入外部证书并加密缓存)'
        StorePath         = [IO.Path]::GetFullPath($managedPath)
        Alias             = $alias
        PasswordFile      = ''
        StorePassword     = $storePassword
        KeyPassword       = $keyPassword
        SignerSha256Raw   = $details.SignerSha256Raw
        SignerSha256Colon = $details.SignerSha256Colon
        SignerSha1Colon   = $details.SignerSha1Colon
        Valid             = $details.Valid
        DCloudAppKey      = $effectiveAppKey
    }
}

function Resolve-AndroidSigning {
    param(
        [Parameter(Mandatory = $true)][pscustomobject]$Opts,
        [Parameter(Mandatory = $true)][string]$CertsDir,
        [Parameter(Mandatory = $true)][string]$RepoRoot,
        [Parameter(Mandatory = $true)][string]$StageDir,
        [AllowEmptyString()][string]$KeytoolExe = '',
        [Parameter(Mandatory = $true)][bool]$Interactive,
        [bool]$StepPromptEnabled = $false
    )
    if (-not $KeytoolExe) { throw '未找到 keytool.exe，请检查 JAVA_HOME 或安装 JDK 17。' }
    Assert-CertPathGitSafe -TargetPath $CertsDir -RepoRoot $RepoRoot

    $defaultStore = Join-Path $CertsDir 'shuangxi-wms.keystore'
    $jsonPath     = Join-Path $CertsDir 'signing-cert.json'

    $savedCert = Load-SigningCertRecord -JsonPath $jsonPath -RepoRoot $RepoRoot -KeytoolExe $KeytoolExe -StageDir $StageDir
    if ($null -eq $savedCert) {
        $savedCert = Try-AutoImportLegacyCert -CertsDir $CertsDir -JsonPath $jsonPath -RepoRoot $RepoRoot -KeytoolExe $KeytoolExe -StageDir $StageDir
    }
    $existingList = @(Get-LocalKeystoreCandidates -CertsDir $CertsDir)
    $preservedAppKey = if ($null -ne $savedCert -and $savedCert.DCloudAppKey) { $savedCert.DCloudAppKey } else { '' }

    # 1. 交互选择证书来源（向导模式或未显式指定证书模式时）
    if (-not $Opts.CertMode) {
        if ($Interactive) {
            Write-Host ''
            if ($StepPromptEnabled) {
                Write-Host '[第 3 步] 请选择 Android 正式签名证书：' -ForegroundColor Green
            } else {
                Write-Host '请选择 Android 正式签名证书：' -ForegroundColor Green
            }
            if ($null -ne $savedCert) {
                Write-Host "  当前已就绪本地证书：$($savedCert.StorePath)" -ForegroundColor Cyan
                Write-Host "  别名：$($savedCert.Alias) | SHA1：$($savedCert.SignerSha1Colon)" -ForegroundColor Yellow
                $choice = Select-BuildItem -Title '已发布的应用需保持签名一致，才能直接覆盖升级：' `
                    -Labels @(
                        '复用当前本地证书（推荐，直接离线编译）',
                        '导入外部签名证书文件（如 DCloud 下载的 .keystore/.jks/.p12）',
                        '自动生成新的本地签名证书（将自动备份旧证书）',
                        '仅校验当前证书并查看 SHA1/SHA256 指纹（不编译）'
                    ) `
                    -Values @('reuse-saved', 'import', 'auto', 'inspect-saved') -DefaultIndex 1
                if (-not $choice) { return $null }
                switch ($choice) {
                    'reuse-saved' { return $savedCert }
                    'inspect-saved' { $Opts.CertOnly = $true; return $savedCert }
                    'import' { $Opts.CertMode = 'import' }
                    'auto'   { $Opts.CertMode = 'auto' }
                }
            } elseif ($existingList.Count -gt 0) {
                Write-Host "  在证书目录发现未配置凭据的密钥库：$($existingList[0].FullName)" -ForegroundColor Cyan
                $choice = Select-BuildItem -Title '请选择证书处理方式：' `
                    -Labels @(
                        '使用并加密保存该本地已有证书（推荐）',
                        '导入其他路径的外部签名证书文件',
                        '自动生成新的本地签名证书',
                        '仅校验已有证书并查看指纹（不编译）'
                    ) `
                    -Values @('local', 'import', 'auto', 'local-only') -DefaultIndex 1
                if (-not $choice) { return $null }
                if ($choice -eq 'local-only') { $Opts.CertMode = 'local'; $Opts.CertOnly = $true }
                else { $Opts.CertMode = $choice }
            } else {
                Write-Host "  证书目录 ($CertsDir) 暂无本地签名证书。" -ForegroundColor Yellow
                $choice = Select-BuildItem -Title '首次本地打包可自动生成永久签名证书，或导入已有证书：' `
                    -Labels @(
                        '自动生成新的本地签名证书（PKCS12 / RSA 3072 / 100年有效期）',
                        '导入已有签名证书文件（支持直接拖入路径）',
                        '仅自动生成本地签名证书并查看指纹（不编译）'
                    ) `
                    -Values @('auto', 'import', 'auto-only') -DefaultIndex 1
                if (-not $choice) { return $null }
                if ($choice -eq 'auto-only') { $Opts.CertMode = 'auto'; $Opts.CertOnly = $true }
                else { $Opts.CertMode = $choice }
            }
        } else {
            $Opts.CertMode = 'local'
        }
    }

    # 2. 外部导入分支
    if ($Opts.CertMode -eq 'import') {
        return (Import-ExternalSigningCert -Opts $Opts -CertsDir $CertsDir -JsonPath $jsonPath -RepoRoot $RepoRoot `
            -StageDir $StageDir -KeytoolExe $KeytoolExe -Interactive $Interactive -PreservedAppKey $preservedAppKey)
    }

    # 3. local 模式优先直接命中已验证的 DPAPI 缓存（未显式覆盖证书文件/别名/密码文件时）
    if ($Opts.CertMode -eq 'local' -and $null -ne $savedCert -and
        [string]::IsNullOrWhiteSpace($Opts.CertFile) -and
        [string]::IsNullOrWhiteSpace($Opts.CertPasswordFile) -and
        ([string]::IsNullOrWhiteSpace($Opts.CertAlias) -or $Opts.CertAlias.Equals($savedCert.Alias, [StringComparison]::OrdinalIgnoreCase))) {
        Write-Info "复用已加密缓存的本地签名证书：$($savedCert.StorePath)（别名：$($savedCert.Alias)）"
        return $savedCert
    }

    $create = ($Opts.CertMode -eq 'auto')
    $storePath = ''
    if ($Opts.CertFile) {
        $storePath = Resolve-NormalizedPath -Path $Opts.CertFile -BaseDir $RepoRoot
        Assert-CertPathGitSafe -TargetPath $storePath -RepoRoot $RepoRoot -IsFile
    } elseif ($create) {
        $storePath = $defaultStore
    } elseif ($existingList.Count -eq 1) {
        $storePath = $existingList[0].FullName
        Write-Info "自动发现本地密钥库：$storePath"
    } elseif ($existingList.Count -gt 1) {
        if ($Interactive) {
            $labels = @($existingList | ForEach-Object { "$($_.Name) ($($_.LastWriteTime.ToString('yyyy-MM-dd HH:mm')))" }) + @('手动输入其他密钥库路径')
            $values = @($existingList | ForEach-Object { $_.FullName }) + @('__manual__')
            $picked = Select-BuildItem -Title "在 $CertsDir 中发现多个本地密钥库，请选择：" -Labels $labels -Values $values -DefaultIndex 1
            if (-not $picked) { return $null }
            $storePath = if ($picked -eq '__manual__') {
                Resolve-NormalizedPath -Path (Read-BuildValue -Prompt '已有 Android 正式签名密钥库文件路径（.keystore/.jks/.p12）') -BaseDir $RepoRoot
            } else { $picked }
            Assert-CertPathGitSafe -TargetPath $storePath -RepoRoot $RepoRoot -IsFile
        } else {
            throw "$CertsDir 中存在多个密钥库（$(($existingList | ForEach-Object { $_.Name }) -join ', ')），请通过 --cert-file 明确指定。"
        }
    } else {
        if ($Interactive) {
            $storePath = Resolve-NormalizedPath -Path (Read-BuildValue -Prompt '已有 Android 正式签名密钥库文件路径（支持直接拖入）') -BaseDir $RepoRoot
            Assert-CertPathGitSafe -TargetPath $storePath -RepoRoot $RepoRoot -IsFile
        } else {
            throw "未找到本地 Android 签名密钥库（默认 $defaultStore）。首次发布请使用 --gen-cert 自动生成，或用 --import-cert / --cert-file 指定已有密钥库。"
        }
    }

    $explicitPassFile = if ($Opts.CertPasswordFile) {
        $pfRes = Resolve-NormalizedPath -Path $Opts.CertPasswordFile -BaseDir $RepoRoot
        Assert-CertPathGitSafe -TargetPath $pfRes -RepoRoot $RepoRoot -IsFile
        $pfRes
    } else { '' }

    $inManagedCertsDir = [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($storePath)).TrimEnd('\').Equals([IO.Path]::GetFullPath($CertsDir).TrimEnd('\'), [StringComparison]::OrdinalIgnoreCase)

    # 4. 防误覆盖保护（已有发布版本必须沿用同一签名）
    if ($create -and [IO.File]::Exists($storePath)) {
        if (-not $Opts.ForceGenCert) {
            if ($Interactive) {
                Write-Warn "目标密钥库已存在：$storePath"
                Write-Warn 'Android 覆盖升级必须保持签名一致；重新生成新密钥库将无法直接覆盖旧版安装。'
                $act = Select-BuildItem -Title '请选择处理方式：' `
                    -Labels @('改用该已有密钥库（推荐）', '备份旧密钥库并重新生成新密钥库') `
                    -Values @('reuse', 'replace') -DefaultIndex 1
                if (-not $act) { return $null }
                if ($act -eq 'reuse') { $create = $false }
            } else {
                throw "密钥库已存在，为避免破坏覆盖升级签名一致性已中止：$storePath（如需备份并重生成请加 --force-gen-cert，复用请用 --use-cert）。"
            }
        }
        if ($create) {
            $bakStamp = Get-Date -Format 'yyyyMMdd-HHmmss'
            $storeBak = "$storePath.bak-$bakStamp"
            [IO.File]::Move($storePath, $storeBak)
            Write-Warn "已备份原密钥库至：$storeBak"
            if ($inManagedCertsDir -and [IO.File]::Exists($jsonPath)) {
                $jsonBak = "$jsonPath.bak-$bakStamp"
                Copy-Item -LiteralPath $jsonPath -Destination $jsonBak -Force
                Write-Warn "已备份原签名配置至：$jsonBak"
            }
            if ($explicitPassFile -and [IO.File]::Exists($explicitPassFile)) {
                $passBak = "$explicitPassFile.bak-$bakStamp"
                Copy-Item -LiteralPath $explicitPassFile -Destination $passBak -Force
                Write-Warn "已备份原密码文件至：$passBak"
            }
        }
    } elseif (-not $create -and -not [IO.File]::Exists($storePath)) {
        throw "找不到 Android 签名密钥库文件：$storePath"
    }

    # 5. 读取或生成密码（优先环境变量 -> 密码文件 -> 交互输入/自动生成 24 位强随机密码）
    $storePassword = if ($env:ANDROID_STORE_PASSWORD) { $env:ANDROID_STORE_PASSWORD.Trim() }
                     elseif ($env:ANDROID_CERT_PASSWORD) { $env:ANDROID_CERT_PASSWORD.Trim() } else { '' }
    $keyPassword   = if ($env:ANDROID_CERT_PASSWORD) { $env:ANDROID_CERT_PASSWORD.Trim() } else { '' }
    $usedPassFile  = ''

    if (-not $storePassword) {
        if ($create) {
            if ($Interactive) {
                $entered = Read-BuildValue -Prompt '设置新密钥库密码（至少 6 位，直接回车自动生成 24 位强随机密码）' -Secret -AllowEmpty
                if ([string]::IsNullOrEmpty($entered)) {
                    $storePassword = New-CryptoAlphanumericPassword -Length 24
                    Write-Info '已自动生成 24 位强随机密码（含大小写字母与数字）。'
                } else {
                    if ($entered.Length -lt 6) { throw 'Android 签名密钥库密码不能少于 6 位。' }
                    $confirm = Read-BuildValue -Prompt '请再次输入密码确认' -Secret
                    if ($entered -ne $confirm) { throw '两次输入的密码不一致。' }
                    $storePassword = $entered
                }
            } else {
                $storePassword = New-CryptoAlphanumericPassword -Length 24
                Write-Info '已自动生成 24 位强随机密码（含大小写字母与数字）。'
            }
            $keyPassword = $storePassword
        } else {
            $passCandidates = New-Object Collections.Generic.List[string]
            if ($explicitPassFile) { $passCandidates.Add($explicitPassFile) }
            $storeParent = [IO.Path]::GetDirectoryName($storePath)
            foreach ($pfName in @('证书密码.txt', 'password.txt', 'dcloud-password.txt')) {
                $candPf = Join-Path $storeParent $pfName
                if (-not $passCandidates.Contains($candPf)) { $passCandidates.Add($candPf) }
                $candDefault = Join-Path $CertsDir $pfName
                if (-not $passCandidates.Contains($candDefault)) { $passCandidates.Add($candDefault) }
            }
            foreach ($pf in $passCandidates) {
                if ([IO.File]::Exists($pf)) {
                    $val = Read-TrimmedUtf8File -Path $pf
                    if ($val) { $storePassword = $val; $usedPassFile = $pf; break }
                }
            }
            if (-not $storePassword) {
                if ($Interactive) {
                    $storePassword = Read-BuildValue -Prompt "请输入已有密钥库 $storePath 的密码" -Secret
                } else {
                    throw "未找到密钥库密码，请设置 ANDROID_CERT_PASSWORD / ANDROID_STORE_PASSWORD，或通过 --cert-password-file 指定。"
                }
            }
            if (-not $keyPassword) {
                $keyPassword = if ($usedPassFile -or -not $Interactive) { $storePassword } else {
                    $optKp = Read-BuildValue -Prompt 'Android 私钥密码（回车沿用密钥库密码）' -Secret -AllowEmpty
                    if ([string]::IsNullOrWhiteSpace($optKp)) { $storePassword } else { $optKp }
                }
            }
        }
    } elseif (-not $keyPassword) {
        $keyPassword = $storePassword
    }

    # 6. 生成或解析别名
    $alias = $Opts.CertAlias
    if ($create) {
        if (-not $alias) { $alias = 'shuangxi-wms' }
        Write-Step '正在原子生成本地 Android 签名密钥库（PKCS12 / RSA 3072 / 100年有效期）...'
        New-AndroidSigningStore -KeytoolExe $KeytoolExe -StorePath $storePath -Alias $alias `
            -StorePassword $storePassword -KeyPassword $keyPassword -Dname $Opts.CertDname
        if ($explicitPassFile) {
            Write-Utf8NoBom -Path $explicitPassFile -Content $storePassword
            $usedPassFile = $explicitPassFile
            Write-Ok "已按 --cert-password-file 导出密码至：$explicitPassFile（控制台与日志不回显明文）"
        }
    } elseif (-not $alias) {
        $aliases = @(Get-KeystorePrivateKeyAliases -KeytoolExe $KeytoolExe -StorePath $storePath -StorePassword $storePassword)
        if ($aliases.Count -eq 0) { throw "Android 密钥库中没有可用的签名私钥（PrivateKeyEntry）：$storePath" }
        if ($aliases.Count -eq 1) {
            $alias = $aliases[0]
            Write-Info "自动识别签名别名：$alias"
        } elseif ($Interactive) {
            $alias = Select-BuildItem -Title '密钥库包含多个签名私钥别名，请选择：' -Labels $aliases -Values $aliases -DefaultIndex 1
            if (-not $alias) { return $null }
        } else {
            throw "密钥库包含多个签名私钥别名（$($aliases -join '、')），请通过 --cert-alias 明确指定。"
        }
    }

    # 7. 导出 DER 证书计算精确 SHA-256 / SHA-1 摘要，并加密缓存到 signing-cert.json
    $details = Export-KeystoreSignerDetails -KeytoolExe $KeytoolExe -StorePath $storePath -Alias $alias -StorePassword $storePassword -StageDir $StageDir
    $effectiveAppKey = if ($Opts.DCloudAppKey) { $Opts.DCloudAppKey } else { $preservedAppKey }

    $savedConfigPath = ''
    if ($inManagedCertsDir) {
        $srcTag = if ($create) { 'local-self-signed' } else { 'local-existing' }
        Save-SigningCertRecord -JsonPath $jsonPath -RepoRoot $RepoRoot -Source $srcTag -StorePath $storePath -Alias $alias `
            -StorePassword $storePassword -KeyPassword $keyPassword -Sha1Colon $details.SignerSha1Colon -Sha256Colon $details.SignerSha256Colon -DCloudAppKey $effectiveAppKey
        $savedConfigPath = $jsonPath
        if ($create) {
            Write-Ok "签名凭据已通过 Windows DPAPI（当前用户范围）加密保存至：$jsonPath"
            Write-Warn '请妥善离线备份 certs\App\ 目录（已被 .gitignore 排除）；若需跨电脑迁移，请另行保管自定义密码或使用 --cert-password-file 导出备份。'
        }
    }

    return [pscustomobject]@{
        ConfigPath        = $savedConfigPath
        SourceMode        = if ($create) { 'auto (本次原子新生成 + DPAPI 加密缓存)' } else { 'local (使用本地已有证书)' }
        StorePath         = [IO.Path]::GetFullPath($storePath)
        Alias             = $alias
        PasswordFile      = $usedPassFile
        StorePassword     = $storePassword
        KeyPassword       = $keyPassword
        SignerSha256Raw   = $details.SignerSha256Raw
        SignerSha256Colon = $details.SignerSha256Colon
        SignerSha1Colon   = $details.SignerSha1Colon
        Valid             = $details.Valid
        DCloudAppKey      = $effectiveAppKey
    }
}

# ============================================================================
# 5. 前置校验、无头离线转译、原生工程同步与严格门禁构建
# ============================================================================

function Invoke-AppValidation {
    param(
        [Parameter(Mandatory = $true)][string]$AppDir,
        [AllowEmptyString()][string]$NodeExe = '',
        [bool]$RunUnitTests = $false
    )
    if (-not $NodeExe -or -not [IO.File]::Exists($NodeExe)) {
        throw '未找到 node.exe，无法执行前置静态校验（可使用 --skip-validate 跳过）。'
    }
    Write-Step '执行 App 前置静态校验（validate:uts / validate:sfc / validate:integration）...'
    $scripts = @(
        'scripts/validate-uts-syntax.mjs',
        'scripts/validate-sfc.mjs',
        'scripts/validate-integration.mjs'
    )
    foreach ($rel in $scripts) {
        $fullScript = Join-Path $AppDir $rel
        if (-not [IO.File]::Exists($fullScript)) { continue }
        $code = Invoke-NativeStream -FilePath $NodeExe -Arguments @($fullScript) -WorkingDirectory $AppDir -ExtraEnv @{ NODE_NO_WARNINGS = '1' }
        if ($code -ne 0) {
            throw "App 静态校验失败：node $rel（退出码 $code）"
        }
    }
    Write-Ok 'App 静态校验全部通过。'

    if ($RunUnitTests) {
        Write-Step '执行 App 单元测试（node --test tests/wms-*.test.mjs）...'
        $testFiles = @(Get-ChildItem -LiteralPath (Join-Path $AppDir 'tests') -Filter 'wms-*.test.mjs' -File -ErrorAction SilentlyContinue | Sort-Object Name | ForEach-Object { $_.FullName })
        if ($testFiles.Count -gt 0) {
            $code = Invoke-NativeStream -FilePath $NodeExe -Arguments (@('--test') + $testFiles) -WorkingDirectory $AppDir -ExtraEnv @{ NODE_NO_WARNINGS = '1' }
            if ($code -ne 0) {
                throw "App 单元测试失败（退出码 $code）。"
            }
            Write-Ok "App 单元测试全部通过（共 $($testFiles.Count) 个测试文件）。"
        }
    }
}

function Get-CompilerLogErrors {
    param([Parameter(Mandatory = $true)][string]$LogFile)
    if (-not [IO.File]::Exists($LogFile)) { return @() }
    $errorPattern = '(?i)(?:\berror\s+(?:TS|UTS|KOTLIN)\d*\b|(?:^|[\s\]])(?:error|fatal error)\s*[:：]|\[(?:error|fatal)\]|\b(?:compilation|compile|build)\s+failed\b|\bFAILURE:\s*Build failed\b|\bBUILD FAILED\b|(?:^|\s)e:\s+(?:file://|.*\.kt(?:[:\s]|$)|.*(?:Unresolved reference|Type mismatch|Cannot infer|Expecting))|(?:UTS|Kotlin|原生|资源|项目|源码|代码)[^\r\n]{0,24}(?:编译失败|编译错误)|(?:^|\s)编译失败)'
    return @(Get-Content -LiteralPath $LogFile -Encoding UTF8 | ForEach-Object {
        $plain = Remove-AnsiAndZeroWidth ([string]$_)
        if ($plain -match $errorPattern) { $plain }
    })
}

function Invoke-RobocopySync {
    param([string]$Source, [string]$Destination, [switch]$Mirror)
    [void][IO.Directory]::CreateDirectory($Destination)
    $flag = if ($Mirror) { '/MIR' } else { '/E' }
    $res = Invoke-NativeCapture -FilePath 'robocopy.exe' -Arguments @($Source, $Destination, $flag, '/NFL', '/NDL', '/NJH', '/NJS', '/NC', '/NS')
    if ($res.ExitCode -ge 8) { throw "同步目录失败（robocopy 退出码 $($res.ExitCode)）：$Source -> $Destination" }
}

function Export-OfflineAndroidResources {
    param(
        [Parameter(Mandatory = $true)][pscustomobject]$Compiler,
        [Parameter(Mandatory = $true)][string]$RepoRoot,
        [Parameter(Mandatory = $true)][string]$AppDir,
        [Parameter(Mandatory = $true)][string]$AppId,
        [Parameter(Mandatory = $true)][string]$VersionName,
        [Parameter(Mandatory = $true)][int]$VersionCode,
        [Parameter(Mandatory = $true)][string]$DistDir,
        [Parameter(Mandatory = $true)][string]$ResourceDir,
        [Parameter(Mandatory = $true)][string]$LogDir,
        [Parameter(Mandatory = $true)][string]$BuildLog,
        [Parameter(Mandatory = $true)][string]$TargetEnv,
        [Parameter(Mandatory = $true)][string]$EffectiveApiBaseUrl,
        [Parameter(Mandatory = $true)][bool]$UseOverrideApi,
        [Parameter(Mandatory = $true)][bool]$DoClean
    )
    $envSig = "$TargetEnv|$EffectiveApiBaseUrl|$AppId|$VersionName|$VersionCode"
    $lastEnvFile = Join-Path $LogDir 'last-target-env-app.txt'
    $prevSig = if ([IO.File]::Exists($lastEnvFile)) { Read-TrimmedUtf8File -Path $lastEnvFile } else { '' }
    $envChanged = ($prevSig -ne '' -and $prevSig -cne $envSig) -or ($prevSig -eq '' -and $UseOverrideApi)

    $cacheDir = Join-Path $AppDir 'unpackage\cache'
    if ($DoClean -or $envChanged) {
        if ($envChanged -and -not $DoClean) {
            Write-Warn "检测到目标环境/版本元数据变更（$(if ($prevSig) { $prevSig } else { '<首次覆盖>' }) -> $envSig），自动清理编译缓存以避免旧配置残留。"
        }
        $cleanTargets = if ($DoClean) { @($cacheDir, $DistDir, $ResourceDir) } else { @($cacheDir, $DistDir) }
        foreach ($d in $cleanTargets) {
            if (Test-Path -LiteralPath $d) {
                Write-Step "清理旧编译目录：$d"
                Remove-Item -LiteralPath $d -Recurse -Force
            }
        }
    }

    Write-Step '无头转译 uni-app x -> Android Kotlin 与静态资源（node + uni.js build -p app-android，不启动 HBuilderX）...'
    Write-Info "目标环境：$TargetEnv | API 地址：$EffectiveApiBaseUrl"
    Write-Info "日志文件：$BuildLog"

    $activeBuildEnvFile = Join-Path $RepoRoot 'certs\.active-build-env-App.json'
    $exportStartedAt = Get-Date
    $compileEnv = @{
        HX_APP_ROOT           = $Compiler.RootDir
        UNI_HBUILDERX_PLUGINS = $Compiler.PluginsRoot
        UNI_INPUT_DIR         = $AppDir
        UNI_OUTPUT_DIR        = $DistDir
        UNI_APP_X             = 'true'
        NODE_PATH             = $Compiler.NodeModules
        NODE_ENV              = 'production'
        WMS_PACK_ACTIVE       = '1'
        UNI_APP_TARGET_ENV    = $TargetEnv
        UNI_APP_API_BASE_URL  = if ($UseOverrideApi) { $EffectiveApiBaseUrl } else { '' }
    }

    try {
        if ($UseOverrideApi) {
            Assert-CertPathGitSafe -TargetPath (Join-Path $RepoRoot 'certs') -RepoRoot $RepoRoot
            $envPayload = [ordered]@{
                targetEnv  = $TargetEnv
                apiBaseUrl = $EffectiveApiBaseUrl
                updatedAt  = (Get-Date).ToString('o')
            }
            Write-Utf8NoBom -Path $activeBuildEnvFile -Content ($envPayload | ConvertTo-Json -Depth 3)
        } elseif ([IO.File]::Exists($activeBuildEnvFile)) {
            Remove-Item -LiteralPath $activeBuildEnvFile -Force -ErrorAction SilentlyContinue
        }

        $code = Invoke-NativeStream -FilePath $Compiler.NodeExe -Arguments @($Compiler.UniCliJs, 'build', '-p', 'app-android') `
            -LogFile $BuildLog -ExtraEnv $compileEnv -WorkingDirectory $AppDir
    } finally {
        if ([IO.File]::Exists($activeBuildEnvFile)) {
            Remove-Item -LiteralPath $activeBuildEnvFile -Force -ErrorAction SilentlyContinue
        }
    }

    $diagErrors = @(Get-CompilerLogErrors -LogFile $BuildLog)
    [IO.File]::AppendAllText($BuildLog, "TranspileFinished: $((Get-Date).ToString('o')); exit=$code; diagErrors=$($diagErrors.Count)`r`n", $script:Utf8NoBom)
    if ($code -ne 0 -or $diagErrors.Count -gt 0) {
        if ($diagErrors.Count -gt 0) {
            Write-Err "检测到 $($diagErrors.Count) 条 TS/UTS/Kotlin 编译错误："
            $diagErrors | Select-Object -First 20 | ForEach-Object { Write-Host "  $_" }
        }
        throw "无头转译 Android 离线资源失败（退出码 $code），请查看日志：$BuildLog"
    }

    # 按标准 Android 离线打包资源结构组装到 App\unpackage\resources\app-android\
    $distManifest = Join-Path $DistDir 'manifest.json'
    $distStatic   = Join-Path $DistDir 'static'
    $distKtSrc    = Join-Path $DistDir '.uniappx\android\src'
    $distModules  = Join-Path $DistDir 'uni_modules'
    $distIndexKt  = Join-Path $distKtSrc 'index.kt'

    foreach ($mustExist in @($distManifest, $distIndexKt)) {
        if (-not [IO.File]::Exists($mustExist)) {
            throw "转译完成但缺少预期产物：$mustExist"
        }
        if ((Get-Item -LiteralPath $mustExist).LastWriteTime -lt $exportStartedAt.AddSeconds(-5)) {
            throw "转译产物时间过旧，疑似未重新生成：$mustExist"
        }
    }

    # 断言转译后的 Kotlin index.kt 确已嵌入预期的 apiBaseUrl 与 manifest.json 元数据
    $indexKtContent = [IO.File]::ReadAllText($distIndexKt, [Text.Encoding]::UTF8)
    $expectedApiPattern = 'val\s+apiBaseUrl(?:\s*:\s*String)?\s*=\s*' + [Regex]::Escape('"' + $EffectiveApiBaseUrl + '"')
    if ($indexKtContent -notmatch $expectedApiPattern) {
        throw "产物断言失败：转译后的 $distIndexKt 未包含预期的 apiBaseUrl（$EffectiveApiBaseUrl）。请检查 App/vite.config.ts 与 App/config/endpoints.ts。"
    }
    $expectedAppIdPattern = 'val\s+appId(?:\s*:\s*String)?\s*=\s*' + [Regex]::Escape('"' + $AppId + '"')
    if ($indexKtContent -notmatch $expectedAppIdPattern) {
        throw "产物断言失败：转译后的 $distIndexKt 未包含预期的 appId（$AppId）。请检查 App/vite.config.ts 与 App/config/index.ts。"
    }
    $expectedCodePattern = 'val\s+fallbackVersionCode(?:\s*:\s*Number)?\s*=\s*' + $VersionCode + '\b'
    if ($indexKtContent -notmatch $expectedCodePattern) {
        throw "产物断言失败：转译后的 $distIndexKt 未包含预期的 fallbackVersionCode（$VersionCode）。请检查 App/vite.config.ts 与 App/config/index.ts。"
    }
    $expectedVerPattern = '"version"\s+to\s+' + [Regex]::Escape('"' + $VersionName + '"')
    if ($indexKtContent -notmatch $expectedVerPattern) {
        throw "产物断言失败：转译后的 $distIndexKt 未包含预期的 config.version（$VersionName）。请检查 App/vite.config.ts 与 App/config/index.ts。"
    }

    if (Test-Path -LiteralPath $ResourceDir -PathType Container) {
        Get-ChildItem -LiteralPath $ResourceDir -Directory -Filter '__UNI__*' -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -cne $AppId } |
            ForEach-Object { Remove-Item -LiteralPath $_.FullName -Recurse -Force }
    }

    $wwwDir = Join-Path $ResourceDir "$AppId\www"
    [void][IO.Directory]::CreateDirectory($wwwDir)
    Copy-Item -LiteralPath $distManifest -Destination (Join-Path $wwwDir 'manifest.json') -Force
    if (Test-Path -LiteralPath $distStatic -PathType Container) {
        Invoke-RobocopySync -Source $distStatic -Destination (Join-Path $wwwDir 'static') -Mirror
    }
    Invoke-RobocopySync -Source $distKtSrc -Destination (Join-Path $ResourceDir 'uniappx\app-android\src') -Mirror
    if (Test-Path -LiteralPath $distModules -PathType Container) {
        Invoke-RobocopySync -Source $distModules -Destination (Join-Path $ResourceDir 'uni_modules') -Mirror
    }

    Write-Utf8NoBom -Path $lastEnvFile -Content $envSig
    Write-Ok "转译产物与嵌入 API 地址（$EffectiveApiBaseUrl）校验通过。"
}

function Test-GradleModuleDir {
    param([string]$ModuleDir)
    return (Test-Path -LiteralPath $ModuleDir -PathType Container) -and (
        [IO.File]::Exists((Join-Path $ModuleDir 'build.gradle')) -or
        [IO.File]::Exists((Join-Path $ModuleDir 'build.gradle.kts'))
    )
}

function Sync-OfflineResourcesToNativeProject {
    param([string]$ResourceDir, [string]$NativeDir, [string]$ModuleName, [string]$AppId)
    Write-Step '同步离线资源到本地 Android 原生工程...'

    $uniappxDir = Join-Path $NativeDir 'uniappx'
    $hasUniappxModule = (Test-GradleModuleDir -ModuleDir $uniappxDir) -or (Test-Path -LiteralPath (Join-Path $uniappxDir 'src\main\assets') -PathType Container)
    if (-not $hasUniappxModule) {
        throw "原生工程缺少 :uniappx 模块（未找到 $uniappxDir\build.gradle），请确认使用了 uni-app x VDOM 离线工程。"
    }

    $targetAssetsApps = Join-Path $uniappxDir 'src\main\assets\apps'
    $appDst = Join-Path $targetAssetsApps $AppId
    Write-Info "同步 $AppId -> $appDst"
    Invoke-RobocopySync -Source (Join-Path $ResourceDir $AppId) -Destination $appDst -Mirror

    $vdomSrc = Join-Path $ResourceDir 'uniappx\app-android\src'
    $vdomDst = Join-Path $uniappxDir 'src\main\java'
    if (Test-Path -LiteralPath $vdomSrc -PathType Container) {
        Write-Info "同步 VDOM Kotlin 源码 -> $vdomDst"
        Invoke-RobocopySync -Source $vdomSrc -Destination $vdomDst -Mirror
    }

    # 借鉴 CY-MES：完整同步每个 UTS 插件的 src / libs / assets / res，缺失模块时快速失败
    $uniModulesSrc = Join-Path $ResourceDir 'uni_modules'
    $missingUtsModules = New-Object Collections.Generic.List[string]
    if (Test-Path -LiteralPath $uniModulesSrc -PathType Container) {
        Get-ChildItem -LiteralPath $uniModulesSrc -Directory -ErrorAction SilentlyContinue | ForEach-Object {
            $modAndroidDir = Join-Path $_.FullName 'utssdk\app-android'
            $modSrc = Join-Path $modAndroidDir 'src'
            if (-not (Test-Path -LiteralPath $modSrc -PathType Container)) { return }

            $matchedHostMod = ''
            foreach ($candMod in @((Join-Path $NativeDir $_.Name), (Join-Path $NativeDir ("uni_modules\" + $_.Name)))) {
                if ((Test-GradleModuleDir -ModuleDir $candMod) -or (Test-Path -LiteralPath (Join-Path $candMod 'src\main\java') -PathType Container)) {
                    $matchedHostMod = $candMod
                    break
                }
            }
            if (-not $matchedHostMod) {
                $missingUtsModules.Add($_.Name)
                return
            }

            $modDst = Join-Path $matchedHostMod 'src\main\java'
            Write-Info "同步 UTS 插件 $($_.Name) -> $modDst"
            Invoke-RobocopySync -Source $modSrc -Destination $modDst -Mirror
            foreach ($optFolder in @('libs', 'assets', 'res')) {
                $srcOpt = Join-Path $modAndroidDir $optFolder
                if (Test-Path -LiteralPath $srcOpt -PathType Container) {
                    $dstOpt = if ($optFolder -eq 'libs') {
                        Join-Path $matchedHostMod 'libs'
                    } else {
                        Join-Path $matchedHostMod ("src\main\" + $optFolder)
                    }
                    Invoke-RobocopySync -Source $srcOpt -Destination $dstOpt -Mirror
                }
            }
        }
    }
    if ($missingUtsModules.Count -gt 0) {
        throw "原生 Android 工程（$NativeDir）缺少 UTS 插件库模块：$($missingUtsModules -join ', ')。请先在 settings.gradle 中接入对应模块。"
    }

    $nativeManifest = Join-Path $NativeDir "$ModuleName\src\main\AndroidManifest.xml"
    if ([IO.File]::Exists($nativeManifest)) {
        $text = [IO.File]::ReadAllText($nativeManifest, [Text.Encoding]::UTF8)
        if ($text -notmatch 'REQUEST_INSTALL_PACKAGES') {
            Write-Warn "提示：$nativeManifest 未声明 REQUEST_INSTALL_PACKAGES，应用内整包升级安装 APK 需要该权限与 FileProvider。"
        }
    }
}

function Get-AndroidOutputFileName {
    param([string]$VersionName, [int]$VersionCode, [bool]$IsRelease, [string]$TargetEnv)
    $envPart = if ($TargetEnv -eq 'test') { '-test' } else { '' }
    if (-not $IsRelease) { return "ShuangxiWMS-Android$envPart-debug.apk" }
    $label = ($VersionName -replace '[^\p{L}\p{M}\p{N}._+-]+', '-').Trim('._+-')
    if ($label.Length -gt 64) { $label = $label.Substring(0, 64).TrimEnd('._+-') }
    if ($label) { return "ShuangxiWMS-Android$envPart-$label-build$VersionCode.apk" }
    return "ShuangxiWMS-Android$envPart-build$VersionCode.apk"
}

function Assert-ApkZipAndDexIntegrity {
    param([Parameter(Mandatory = $true)][string]$ApkPath)
    $item = Get-Item -LiteralPath $ApkPath
    if ($item.Length -lt 22) {
        throw "APK 文件为空或已损坏：$ApkPath（$($item.Length) 字节）"
    }
    $magic = New-Object byte[] 4
    $fs = [IO.File]::OpenRead($ApkPath)
    try { $readCount = $fs.Read($magic, 0, 4) } finally { $fs.Close() }
    if ($readCount -lt 4 -or $magic[0] -ne 0x50 -or $magic[1] -ne 0x4B) {
        throw "APK 文件缺少有效 ZIP 魔数头（PK）：$ApkPath"
    }

    $zip = [IO.Compression.ZipFile]::OpenRead($ApkPath)
    try {
        $hasManifest = $false
        $dexCount = 0
        foreach ($entry in $zip.Entries) {
            if ($entry.FullName -ceq 'AndroidManifest.xml') {
                $hasManifest = $true
            } elseif ($entry.FullName -cmatch '^classes[0-9]*\.dex$') {
                $dexMagic = New-Object byte[] 4
                $ds = $entry.Open()
                try { $dRead = $ds.Read($dexMagic, 0, 4) } finally { $ds.Close() }
                if ($dRead -lt 4 -or $dexMagic[0] -ne 0x64 -or $dexMagic[1] -ne 0x65 -or $dexMagic[2] -ne 0x78 -or $dexMagic[3] -ne 0x0A) {
                    throw "APK 内的 $($entry.FullName) DEX 头无效：$ApkPath"
                }
                $dexCount++
            }
        }
        if (-not $hasManifest) { throw "APK 压缩包缺少 AndroidManifest.xml：$ApkPath" }
        if ($dexCount -lt 1)   { throw "APK 压缩包缺少有效的 classes.dex：$ApkPath" }
    } finally {
        $zip.Dispose()
    }
}

function Build-AndVerifyLocalApk {
    param(
        [Parameter(Mandatory = $true)][pscustomobject]$Opts,
        [Parameter(Mandatory = $true)][pscustomobject]$Manifest,
        [Parameter(Mandatory = $true)][pscustomobject]$Toolchain,
        [pscustomobject]$Cert,
        [Parameter(Mandatory = $true)][string]$NativeDir,
        [Parameter(Mandatory = $true)][string]$OutputDirectory,
        [Parameter(Mandatory = $true)][string]$EffectiveApiBaseUrl,
        [AllowEmptyString()][string]$EffectiveDCloudAppKey = '',
        [Parameter(Mandatory = $true)][string]$BuildLog
    )

    $isRelease  = ($Opts.Environment -eq 'release')
    $variant    = if ($isRelease) { 'release' } else { 'debug' }
    $module     = $Opts.ModuleName
    $taskSuffix = if ($isRelease) { 'Release' } else { 'Debug' }
    $task       = if ($Opts.GradleTask) { $Opts.GradleTask } else { ":${module}:assemble$taskSuffix" }

    $wrapper    = Join-Path $NativeDir 'gradlew.bat'
    $wrapperJar = Join-Path $NativeDir 'gradle\wrapper\gradle-wrapper.jar'
    $gradleCmd  = if ([IO.File]::Exists($wrapper) -and [IO.File]::Exists($wrapperJar)) { $wrapper } elseif ($Toolchain.GradleExe) { $Toolchain.GradleExe } else { '' }
    foreach ($req in @(
        @{ Path = $gradleCmd; Name = 'gradlew.bat / gradle.bat' },
        @{ Path = $Toolchain.JavaExe; Name = 'java.exe' },
        @{ Path = $Toolchain.Aapt2Exe; Name = 'Android Build-Tools aapt2.exe' },
        @{ Path = $Toolchain.ApkSignerJar; Name = 'Android Build-Tools lib\apksigner.jar' }
    )) {
        if (-not $req.Path -or -not [IO.File]::Exists($req.Path)) {
            throw "Android 本地离线构建缺少 $($req.Name)。请检查 JAVA_HOME、ANDROID_HOME 与 Android SDK Build-Tools。"
        }
    }

    # 仅在 test 环境且显式指向 http:// 测试服务器时允许明文流量；prod 始终为 false
    $allowCleartext = ($Opts.TargetEnv -eq 'test' -and $EffectiveApiBaseUrl -match '^http://')
    $gradleEnv = @{
        ANDROID_HOME                = $Toolchain.AndroidHome
        ANDROID_SDK_ROOT            = $Toolchain.AndroidHome
        WMS_ANDROID_PACKAGE_NAME    = $Opts.PackageName
        WMS_ANDROID_ALLOW_CLEARTEXT = if ($allowCleartext) { 'true' } else { 'false' }
        WMS_ANDROID_DCLOUD_APPKEY   = $EffectiveDCloudAppKey
        # 限制 Gradle Wrapper 客户端 JVM 虚拟内存占用，避免与构建进程叠加触发 Windows 提交上限 OOM
        GRADLE_OPTS                 = '-Xmx64m -Xms32m -XX:+UseSerialGC -Dfile.encoding=UTF-8'
    }
    if ($Toolchain.JavaHome) { $gradleEnv['JAVA_HOME'] = $Toolchain.JavaHome }

    $maskSecrets = @()
    $gradleEnv['WMS_ANDROID_VERSION_NAME'] = $Manifest.VersionName
    $gradleEnv['WMS_ANDROID_VERSION_CODE'] = [string]$Manifest.VersionCode
    if ($isRelease) {
        $gradleEnv['WMS_SIGN_STORE_FILE']      = $Cert.StorePath
        $gradleEnv['WMS_SIGN_KEY_ALIAS']       = $Cert.Alias
        $gradleEnv['WMS_SIGN_STORE_PASSWORD']  = $Cert.StorePassword
        $gradleEnv['WMS_SIGN_KEY_PASSWORD']    = $Cert.KeyPassword
        $maskSecrets = @($Cert.StorePassword, $Cert.KeyPassword)
    } else {
        foreach ($v in @('WMS_SIGN_STORE_FILE', 'WMS_SIGN_KEY_ALIAS', 'WMS_SIGN_STORE_PASSWORD', 'WMS_SIGN_KEY_PASSWORD')) {
            $gradleEnv[$v] = $null
        }
    }

    # 借鉴 CY-MES：编译前清理目标变体旧 APK，防止回退拾取陈旧产物
    $variantOutput = Join-Path $NativeDir "$module\build\outputs\apk\$variant"
    if (Test-Path -LiteralPath $variantOutput -PathType Container) {
        Get-ChildItem -LiteralPath $variantOutput -Filter '*.apk' -File -ErrorAction SilentlyContinue |
            Remove-Item -Force -ErrorAction SilentlyContinue
    }

    $gradleArgs = @($task, '--stacktrace', '-Dfile.encoding=UTF-8')
    if (-not $Opts.UseGradleDaemon) {
        $gradleArgs += '--no-daemon'
        # 单次无守护进程构建时在 Gradle JVM 内直接编译 Kotlin，避免额外拉起 Kotlin Daemon 发生 RMI 断连/OOM 崩溃
        $gradleArgs += '-Pkotlin.compiler.execution.strategy=in-process'
    }

    # 构建前检测 Windows 可用提交虚拟内存（RAM + 分页文件）；剩余额度偏低时自动降为低提交模式（SerialGC + 768m + 单 Worker）避免 JVM mmap 闪退
    try {
        $osMem = Get-CimInstance -ClassName Win32_OperatingSystem -ErrorAction Stop
        $freeCommitMB = [int][math]::Floor([double]$osMem.FreeVirtualMemory / 1024.0)
        $freeRamMB    = [int][math]::Floor([double]$osMem.FreePhysicalMemory / 1024.0)
        if ($freeCommitMB -lt 2048) {
            $inProcessXmx = if ($freeCommitMB -ge 1400) { '1024m' } else { '768m' }
            Write-Warn "当前 Windows 剩余可提交虚拟内存仅 ${freeCommitMB} MB（物理内存空闲 ${freeRamMB} MB），已自动切换为低提交构建模式（SerialGC / -Xmx${inProcessXmx} / CodeCache=128m / --max-workers=1）。"
            if ($freeCommitMB -lt 1536) {
                Write-Warn '建议在 Windows「高级系统设置 → 虚拟内存」启用系统管理或将分页文件调大至 8~16 GB，以彻底消除内存提交瓶颈。'
            }
            $gradleArgs += '--max-workers=1'
            $gradleArgs += "-Dorg.gradle.jvmargs=-Xmx${inProcessXmx} -Xms128m -XX:MaxMetaspaceSize=320m -XX:ReservedCodeCacheSize=128m -Xss512k -XX:+UseSerialGC -Dfile.encoding=UTF-8"
        }
    } catch {}

    Write-Step "执行本地 Gradle 编译：$task（环境：$variant / 目标后端：$($Opts.TargetEnv)）"
    Write-Info "Gradle 命令：$gradleCmd $($gradleArgs -join ' ')"
    if ($isRelease) { Write-Info '正式签名凭据通过 WMS_SIGN_* 进程环境变量注入，不写入命令行参数与日志。' }
    if ($allowCleartext) { Write-Warn '当前为 test 环境 HTTP 地址，已仅对本次构建开启 usesCleartextTraffic=true。' }

    $gradleStart = Get-Date
    $code = Invoke-NativeStream -FilePath $gradleCmd -Arguments $gradleArgs -LogFile $BuildLog `
        -MaskSecrets $maskSecrets -ExtraEnv $gradleEnv -WorkingDirectory $NativeDir
    [IO.File]::AppendAllText($BuildLog, "GradleFinished: $((Get-Date).ToString('o')); exit=$code`r`n", $script:Utf8NoBom)
    if ($code -ne 0) {
        if ([IO.File]::Exists($BuildLog)) {
            $logLines = Get-Content -LiteralPath $BuildLog -Encoding UTF8 -ErrorAction SilentlyContinue
            $kotlinErrors = @($logLines | Where-Object { $_ -match '^e:\s+file:///' } | Select-Object -First 8)
            if ($kotlinErrors.Count -gt 0) {
                Write-Err '检测到 Kotlin 编译错误：'
                foreach ($kErr in $kotlinErrors) { Write-Err "  $kErr" }
            }
            $crashMatch = $logLines | Where-Object { $_ -match 'DaemonDisappearedException|hs_err_pid|Out of Memory Error' } | Select-Object -First 3
            if ($crashMatch) {
                Write-Err '检测到 Gradle JVM 异常退出（多为 Windows 可提交虚拟内存不足触发 mmap OOM）。'
                Write-Err '排查建议：增大 Windows 分页文件（pagefile.sys）或关闭高内存占用的虚拟机/进程后重试。'
            }
        }
        throw "Android Gradle 构建失败，退出码 $code。请查看日志：$BuildLog"
    }

    # 定位构建产物：优先严格校验 AGP output-metadata.json，兼容 unsigned APK 兜底签名
    $metadataPath = Join-Path $variantOutput 'output-metadata.json'
    $sourceApk = ''
    if ([IO.File]::Exists($metadataPath)) {
        $meta = Get-Content -LiteralPath $metadataPath -Raw -Encoding UTF8 | ConvertFrom-Json
        $expectedSigned = "$module-$variant.apk"
        $expectedUnsigned = "$module-$variant-unsigned.apk"
        $metaOutFile = if (@($meta.elements).Count -eq 1) { [string]$meta.elements[0].outputFile } else { '' }
        if ($meta.applicationId -cne $Opts.PackageName -or $meta.variantName -cne $variant -or
            @($meta.elements).Count -ne 1 -or ($metaOutFile -cne $expectedSigned -and $metaOutFile -cne $expectedUnsigned)) {
            throw "output-metadata.json 未报告预期的单一安装包（applicationId=$($meta.applicationId), variant=$($meta.variantName), outputFile=$metaOutFile）。"
        }
        $sourceApk = Join-Path $variantOutput $metaOutFile
    } else {
        $searchRoot = if (Test-Path -LiteralPath $variantOutput -PathType Container) { $variantOutput } else { Join-Path $NativeDir "$module\build\outputs\apk" }
        $found = @(Get-ChildItem -LiteralPath $searchRoot -Recurse -Filter '*.apk' -File -ErrorAction SilentlyContinue)
        $latest = $found | Where-Object { $_.LastWriteTime -ge $gradleStart.AddSeconds(-5) } | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if (-not $latest) { $latest = $found | Sort-Object LastWriteTime -Descending | Select-Object -First 1 }
        if ($latest) { $sourceApk = $latest.FullName }
    }
    if (-not $sourceApk -or -not [IO.File]::Exists($sourceApk)) {
        throw "Gradle 编译成功但未找到生成的 APK（检查目录：$variantOutput）。"
    }

    # 复制到临时验签文件（若为 unsigned release APK，先按 CY-MES 策略执行 zipalign + apksigner 签名）
    [void][IO.Directory]::CreateDirectory($OutputDirectory)
    $candidate  = Join-Path $OutputDirectory ("verify-" + [Guid]::NewGuid().ToString('N') + '.apk')
    $alignedTmp = Join-Path $OutputDirectory ("align-"  + [Guid]::NewGuid().ToString('N') + '.apk')
    try {
        if ($isRelease -and $sourceApk -match '-unsigned\.apk$') {
            if (-not $Toolchain.ZipAlignExe -or -not [IO.File]::Exists($Toolchain.ZipAlignExe)) {
                throw "Gradle 产出了未签名 APK（$sourceApk），但未找到 zipalign.exe，无法执行兜底签名。"
            }
            Write-Step '检测到未签名 APK，执行 zipalign + apksigner.jar 兜底正式签名...'
            $alignRes = Invoke-NativeCapture -FilePath $Toolchain.ZipAlignExe -Arguments @('-f', '-p', '4', $sourceApk, $alignedTmp)
            if ($alignRes.ExitCode -ne 0) {
                throw "zipalign 对齐失败：$($alignRes.Lines -join [Environment]::NewLine)"
            }
            $signRes = Invoke-NativeCapture -FilePath $Toolchain.JavaExe -Arguments @(
                '-jar', $Toolchain.ApkSignerJar, 'sign',
                '--ks', $Cert.StorePath,
                '--ks-key-alias', $Cert.Alias,
                '--ks-pass', 'env:WMS_AS_SP',
                '--key-pass', 'env:WMS_AS_KP',
                '--v1-signing-enabled', 'true',
                '--v2-signing-enabled', 'true',
                '--out', $candidate,
                $alignedTmp
            ) -ExtraEnv @{ WMS_AS_SP = $Cert.StorePassword; WMS_AS_KP = $Cert.KeyPassword }
            if ($signRes.ExitCode -ne 0) {
                throw "apksigner 兜底签名失败：$($signRes.Lines -join [Environment]::NewLine)"
            }
        } else {
            Copy-Item -LiteralPath $sourceApk -Destination $candidate -Force
        }

        Write-Step '执行 APK 结构、签名与清单全链路严格门禁校验（ZIP/DEX + apksigner + aapt2）...'

        # 门禁 0：ZIP 魔数、AndroidManifest.xml 与 DEX 结构完整性校验
        Assert-ApkZipAndDexIntegrity -ApkPath $candidate

        # 门禁 1：apksigner.jar 完整校验 APK 签名（v1/v2/v3）并比对 DER SHA-256 摘要
        $sigRes = Invoke-NativeCapture -FilePath $Toolchain.JavaExe -Arguments @('-jar', $Toolchain.ApkSignerJar, 'verify', '--print-certs', $candidate)
        if ($sigRes.ExitCode -ne 0) {
            throw "apksigner 签名校验失败：$($sigRes.Lines -join [Environment]::NewLine)"
        }
        $digests = @($sigRes.Lines | ForEach-Object {
            if ($_ -match '^(?:Signer #\d+|V\d+(?:\.\d+)? Signer:) certificate SHA-256 digest: ([a-fA-F0-9]{64})\s*$') { $Matches[1].ToLowerInvariant() }
        } | Sort-Object -Unique)
        $sha1Digests = @($sigRes.Lines | ForEach-Object {
            if ($_ -match '^(?:Signer #\d+|V\d+(?:\.\d+)? Signer:) certificate SHA-1 digest: ([a-fA-F0-9]{40})\s*$') {
                $h = $Matches[1].ToUpperInvariant()
                ((0..19 | ForEach-Object { $h.Substring($_ * 2, 2) }) -join ':')
            }
        } | Sort-Object -Unique)
        if ($isRelease) {
            if ($digests.Count -ne 1 -or $digests[0] -cne $Cert.SignerSha256Raw) {
                throw "APK 签署者摘要（$($digests -join ', ')）与本地密钥库证书（$($Cert.SignerSha256Raw)）不一致！"
            }
        }

        # 门禁 2：aapt2 dump badging 校验包名、版本、debuggable 标志、minSdk 与 ABI
        $badgingRes = Invoke-NativeCapture -FilePath $Toolchain.Aapt2Exe -Arguments @('dump', 'badging', $candidate)
        $escapedPkg = [Regex]::Escape($Opts.PackageName)
        if ($badgingRes.ExitCode -ne 0 -or $badgingRes.Lines.Count -eq 0 -or
            -not ($badgingRes.Lines[0] -cmatch "^package: name='$escapedPkg' versionCode='([0-9]+)' versionName='(.*?)'(?: [a-zA-Z]+=|$)")) {
            throw "APK 内的应用包名/版本标识无效或与预期 $($Opts.PackageName) 不符。"
        }
        $apkVersionCode = $Matches[1]
        $apkVersionName = $Matches[2]
        $debuggable = @($badgingRes.Lines -match '^application-debuggable\b').Count -gt 0
        if ($debuggable -eq $isRelease) {
            throw "APK 的 debuggable 状态（$debuggable）与构建环境（$variant）不符。"
        }
        if ($isRelease -and ($apkVersionCode -cne [string]$Manifest.VersionCode -or $apkVersionName -cne $Manifest.VersionName)) {
            throw "APK 版本 $apkVersionName ($apkVersionCode) 与 App\manifest.json 版本 $($Manifest.VersionName) ($($Manifest.VersionCode)) 不一致。"
        }

        $minSdk = ''
        $abis = @()
        $sdkLines = @($badgingRes.Lines -cmatch '^(?:sdkVersion|minSdkVersion):')
        if ($sdkLines.Count -eq 1 -and $sdkLines[0] -cmatch "^(?:sdkVersion|minSdkVersion):'([1-9][0-9]*)'$") {
            $minSdk = $Matches[1]
        } elseif ($isRelease) {
            throw '无法从 APK 读取最低 Android SDK 版本（minSdkVersion）。'
        }

        $nativeLine = $badgingRes.Lines | Where-Object { $_ -cmatch '^native-code:' } | Select-Object -First 1
        $abis = @()
        if ($nativeLine) {
            $abis = @([Regex]::Matches($nativeLine, "'([^']+)'") | ForEach-Object { $_.Groups[1].Value })
        }
        if ($isRelease -and $Opts.RequireAbis.Count -gt 0) {
            if ($abis.Count -eq 0) {
                throw "正式 APK 未包含任何原生架构（native-code 缺失），要求至少包含：$($Opts.RequireAbis -join ', ')。"
            }
            foreach ($abi in $Opts.RequireAbis) {
                if ($abis -notcontains $abi) { throw "正式 APK 缺少要求的原生架构：$abi（当前包含：$($abis -join ', ')）。" }
            }
        }

        # 原子发布到最终目录
        $finalName = Get-AndroidOutputFileName -VersionName $apkVersionName -VersionCode ([int]$apkVersionCode) -IsRelease:$isRelease -TargetEnv $Opts.TargetEnv
        $finalApk  = Join-Path $OutputDirectory $finalName
        if ([IO.File]::Exists($finalApk)) { [IO.File]::Delete($finalApk) }
        [IO.File]::Move($candidate, $finalApk)

        $apkInfo    = Get-Item -LiteralPath $finalApk
        $sizeMb     = [Math]::Round($apkInfo.Length / 1MB, 2)
        $fileSha256 = (Get-FileHash -LiteralPath $finalApk -Algorithm SHA256).Hash.ToLowerInvariant()
        $signerHex  = if ($digests.Count -gt 0) { $digests[0] } else { '' }
        $signerSha1 = if ($sha1Digests.Count -gt 0) { $sha1Digests[0] } else { '' }

        if ($isRelease) {
            $manifestOut = [ordered]@{
                product      = 'ShuangxiWMS-Android'
                packageId    = $Opts.PackageName
                appId        = $Manifest.AppId
                targetEnv    = $Opts.TargetEnv
                apiBaseUrl   = $EffectiveApiBaseUrl
                versionName  = $apkVersionName
                versionCode  = [int]$apkVersionCode
                minSdk       = if ($minSdk) { [int]$minSdk } else { $null }
                abis         = $abis
                fileName     = $finalName
                fileSize     = $apkInfo.Length
                sha256       = $fileSha256
                signerSha1   = $signerSha1
                signerSha256 = $signerHex
                builtAt      = (Get-Date).ToString('o')
            }
            $releaseJsonPath = [IO.Path]::ChangeExtension($finalApk, '.json')
            Write-Utf8NoBom -Path $releaseJsonPath -Content ($manifestOut | ConvertTo-Json -Depth 4)
            Write-Ok "发布清单 JSON : $releaseJsonPath"
        }

        Write-Host ''
        Write-Ok "Android $apkVersionName ($apkVersionCode) 已通过全部结构、包名、版本与签名门禁校验。"
        Write-Ok "目标后端环境  : $($Opts.TargetEnv) ($EffectiveApiBaseUrl)"
        Write-Ok "最终输出包    : $finalApk ($sizeMb MB)"
        Write-Ok "文件 SHA-256  : $fileSha256"
        if ($signerSha1) { Write-Ok "签名 SHA-1    : $signerSha1" }
        if ($signerHex)  { Write-Ok "签名 SHA-256  : $signerHex" }
        if ($minSdk)     { Write-Ok "最低 SDK / ABI: API $minSdk | $(if ($abis.Count) { $abis -join ', ' } else { 'universal' })" }

        if (-not $Opts.NoOpen) {
            try {
                if ([IO.File]::Exists($finalApk)) {
                    Start-Process -FilePath 'explorer.exe' -ArgumentList "/select,`"$finalApk`"" | Out-Null
                } else {
                    Start-Process -FilePath 'explorer.exe' -ArgumentList "`"$OutputDirectory`"" | Out-Null
                }
                Write-Info "已打开文件资源管理器定位 APK：$finalApk"
            } catch {
                try { Start-Process -FilePath 'explorer.exe' -ArgumentList "`"$OutputDirectory`"" | Out-Null } catch {}
                Write-Warn "自动打开文件资源管理器定位失败，已尝试打开目录：$OutputDirectory"
            }
        }
    } finally {
        if ([IO.File]::Exists($alignedTmp)) { Remove-Item -LiteralPath $alignedTmp -Force -ErrorAction SilentlyContinue }
        if ([IO.File]::Exists($candidate))  { Remove-Item -LiteralPath $candidate -Force -ErrorAction SilentlyContinue }
    }
}

function Show-NativeSetupGuide {
    param([string]$AppDir, [string]$RepoRoot, [string]$PackageName, [pscustomobject]$Cert, [string]$ExportedManifestPath)
    $compilerVer = ''
    $requiredModules = @()
    if ($ExportedManifestPath -and [IO.File]::Exists($ExportedManifestPath)) {
        try {
            $em = Get-Content -LiteralPath $ExportedManifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($em.'uni-app-x' -and $em.'uni-app-x'.compilerVersion) { $compilerVer = [string]$em.'uni-app-x'.compilerVersion }
            if ($em.'app-android' -and $em.'app-android'.distribute -and $em.'app-android'.distribute.modules) {
                $requiredModules = @($em.'app-android'.distribute.modules.PSObject.Properties.Name | Sort-Object)
            }
        } catch {}
    }

    Write-Host ''
    Write-Host '--------------------------------------------------------------------'
    Write-Host '  未检测到本地 Android 原生 Gradle 工程，本次已完成无头转译与离线资源组装。'
    Write-Host "  接入对应版本（uni-app x $(if ($compilerVer) { $compilerVer } else { '5.26' })）Android 离线 SDK 原生工程后即可直接 Gradle 出 APK："
    Write-Host '--------------------------------------------------------------------'
    Write-Host '  1. 将配好基础库的原生工程放到默认目录（或通过 --native-dir 指定）：'
    Write-Host "     - $(Join-Path $RepoRoot 'android\uniappxnativepackage')"
    Write-Host "     - $(Join-Path $AppDir 'native-android')"
    Write-Host '  2. 如需配置离线 dcloud_appkey，可在 DCloud 开发者中心登记以下指纹后通过 --dcloud-appkey 传入：'
    Write-Host "     包名   : $PackageName"
    if ($Cert) {
        Write-Host "     SHA1   : $($Cert.SignerSha1Colon)"
        Write-Host "     SHA256 : $($Cert.SignerSha256Colon)"
    }
    if ($requiredModules.Count -gt 0) {
        Write-Host "  3. 本次转译检测到的原生内置模块（共 $($requiredModules.Count) 个）："
        Write-Host "     $($requiredModules -join ', ')"
    }
    Write-Host '--------------------------------------------------------------------'
}

# ============================================================================
# 6. 主流程与分步交互向导入口
# ============================================================================

try {
    $opts = Parse-CliArgs -RawArgs $args
    if ($opts.ShowHelp) { Show-Help; exit 0 }

    $repoRoot    = [IO.Path]::GetFullPath((Split-Path -Parent $MyInvocation.MyCommand.Path))
    $appDir      = [IO.Path]::GetFullPath((Join-Path $repoRoot 'App'))
    $certsDir    = if ($opts.CertDir) { Resolve-NormalizedPath -Path $opts.CertDir -BaseDir $repoRoot } else { Join-Path $repoRoot 'certs\App' }
    $distDir     = Join-Path $appDir 'unpackage\dist\build\app-android'
    $resourceDir = Join-Path $appDir 'unpackage\resources\app-android'
    $logDir      = if ($opts.LogDir) { Resolve-NormalizedPath -Path $opts.LogDir -BaseDir $repoRoot } else { Join-Path $appDir 'unpackage\verification' }
    $outputDir   = if ($opts.OutputDir) { Resolve-NormalizedPath -Path $opts.OutputDir -BaseDir $repoRoot } else { Join-Path $appDir 'unpackage\release\apk' }
    [void][IO.Directory]::CreateDirectory($logDir)

    $interactive = Test-InteractiveConsole -NoPause:$opts.NoPause
    $manifest    = Read-AppManifest -AppDir $appDir

    # 判断是否进入完整的分步交互向导（双击 / 无显式动作参数 / --wizard）
    $runWizard = $interactive -and ($opts.ForceWizard -or (-not $opts.HasExplicitBuildAction))

    if ($runWizard) {
        Write-Host '====================================================================' -ForegroundColor Cyan
        Write-Host '  双喜 WMS (uni-app x) - Android 本地离线编译打包向导' -ForegroundColor Cyan
        Write-Host '====================================================================' -ForegroundColor Cyan
        Write-Host "  应用信息 : $($manifest.Name) | $($manifest.AppId) | $($opts.PackageName) | v$($manifest.VersionName) ($($manifest.VersionCode))" -ForegroundColor DarkGray
        Write-Host "  证书目录 : $certsDir" -ForegroundColor DarkGray

        # [第 1 步] 选择目标后端环境
        if (-not $opts.TargetEnvExplicit -and [string]::IsNullOrWhiteSpace($opts.ApiBaseUrl)) {
            $envChoice = Select-BuildItem -Title '[第 1 步] 请选择目标后端环境：' `
                -Labels @(
                    "正式环境 (prod) - API: $($manifest.ProdApiUrl)",
                    '测试环境 (test) - 指定自定义测试 API 地址'
                ) `
                -Values @('prod', 'test') -DefaultIndex 1
            if (-not $envChoice) { Write-Warn '用户已取消打包。'; exit 0 }
            $opts.TargetEnv = $envChoice
            if ($envChoice -eq 'test') {
                $rawApi = Read-BuildValue -Prompt "请输入测试环境后端 API 地址（如 http://192.168.1.50:50000，回车沿用 $($manifest.ProdApiUrl)）" -AllowEmpty
                if (-not [string]::IsNullOrWhiteSpace($rawApi)) {
                    $cleanApi = $rawApi.Trim().TrimEnd('/')
                    if ($cleanApi -notmatch '^https?://[^\s/$.?#].[^\s]*$') {
                        throw "无效测试 API 地址：$cleanApi（必须以 http:// 或 https:// 开头）。"
                    }
                    $opts.ApiBaseUrl = $cleanApi
                }
            }
        }

        # [第 2 步] 选择构建类型 / 输出模式
        if (-not $opts.EnvironmentExplicit -and -not $opts.ExportOnly -and -not $opts.CertOnly) {
            $buildChoice = Select-BuildItem -Title '[第 2 步] 请选择构建类型：' `
                -Labels @(
                    '正式发布包 APK (release - 正式签名 + 全链路门禁校验)',
                    '本地调试包 APK (debug - 调试签名，不注入正式证书)',
                    '仅无头转译并导出离线资源（不执行 Gradle 编译）'
                ) `
                -Values @('release', 'debug', 'export-only') -DefaultIndex 1
            if (-not $buildChoice) { Write-Warn '用户已取消打包。'; exit 0 }
            if ($buildChoice -eq 'export-only') {
                $opts.ExportOnly = $true
                $opts.Environment = 'release'
            } else {
                $opts.Environment = $buildChoice
            }
        }
    }

    $isRelease = ($opts.Environment -eq 'release')
    $effectiveApiBaseUrl = if (-not [string]::IsNullOrWhiteSpace($opts.ApiBaseUrl)) { $opts.ApiBaseUrl.Trim().TrimEnd('/') } else { $manifest.ProdApiUrl }
    $useOverrideApi = ($effectiveApiBaseUrl -cne $manifest.ProdApiUrl)

    $needCompiler = (-not $opts.CertOnly) -and (-not $opts.SkipExport)
    $compiler = Find-UniCompilerToolchain -PreferredHome $opts.CompilerHome
    if ($needCompiler -and -not $compiler) {
        throw '未找到 uni-app x 无头编译器（plugins\node\node.exe 与 plugins\uniapp-cli-vite）。请通过 --compiler-dir / UNI_COMPILER_HOME 指定目录。'
    }
    $compilerRoot = if ($compiler) { $compiler.RootDir } else { '' }

    $nativeDir = ''
    $savedHostAppKey = ''
    if (-not $opts.CertOnly -and -not $opts.ExportOnly) {
        $hostRes = Resolve-NativeProjectDir -ConfiguredDir $opts.NativeDir -IsExplicit:$opts.NativeDirExplicit `
            -AppDir $appDir -RepoRoot $repoRoot -CertsDir $certsDir
        $nativeDir = $hostRes.NativeDir
        $savedHostAppKey = $hostRes.SavedAppKey
    }
    $toolchain = Resolve-LocalToolchain -HxDir $compilerRoot -NativeDir $nativeDir

    $cert = $null
    if (($isRelease -and -not $opts.ExportOnly) -or $opts.CertOnly -or $opts.CertMode) {
        $cert = Resolve-AndroidSigning -Opts $opts -CertsDir $certsDir -RepoRoot $repoRoot `
            -StageDir $logDir -KeytoolExe $toolchain.KeytoolExe -Interactive $interactive -StepPromptEnabled:$runWizard
        if (-not $cert) { Write-Warn '用户已取消打包。'; exit 0 }
    }

    $effectiveDCloudAppKey = if ($opts.DCloudAppKey) { $opts.DCloudAppKey }
                             elseif ($null -ne $cert -and $cert.DCloudAppKey) { $cert.DCloudAppKey }
                             else { $savedHostAppKey }

    # 配置总览
    Write-Host ''
    Write-Host '====================================================================' -ForegroundColor Cyan
    Write-Host '  双喜 WMS - Android 纯本地离线编译配置总览' -ForegroundColor Cyan
    Write-Host '====================================================================' -ForegroundColor Cyan
    Write-Host "  目标后端环境: $($opts.TargetEnv) | API: $effectiveApiBaseUrl"
    Write-Host "  构建类型    : $($opts.Environment)$(if ($opts.ExportOnly) { ' (仅导出离线资源)' } else { '' })"
    Write-Host "  应用 / AppID: $($manifest.Name) / $($manifest.AppId)"
    Write-Host "  版本信息    : $($manifest.VersionName) (versionCode: $($manifest.VersionCode))"
    Write-Host "  Android包名 : $($opts.PackageName)"
    if ($cert) {
        Write-Host "  证书方式    : $($cert.SourceMode)"
        Write-Host "  证书文件    : $($cert.StorePath)"
        if ($cert.ConfigPath)   { Write-Host "  凭据配置    : $($cert.ConfigPath) (DPAPI 当前用户加密)" }
        Write-Host "  证书别名    : $($cert.Alias)"
        if ($cert.PasswordFile) { Write-Host "  密码文件    : $($cert.PasswordFile)" }
        Write-Host "  证书 SHA1   : $($cert.SignerSha1Colon)" -ForegroundColor Yellow
        Write-Host "  证书 SHA256 : $($cert.SignerSha256Colon)"
        if ($cert.Valid)        { Write-Host "  有效期      : $($cert.Valid)" }
    } elseif ($opts.ExportOnly) {
        Write-Host '  签名方式    : 仅导出离线资源（未执行 APK 签名）'
    } else {
        Write-Host '  签名方式    : debug 默认调试签名（已清空正式签名环境变量）'
    }
    if ($compilerRoot)            { Write-Host "  无头编译器  : $compilerRoot (node + uni.js)" }
    if ($toolchain.JavaHome)      { Write-Host "  JAVA_HOME   : $($toolchain.JavaHome)" }
    if ($toolchain.AndroidHome)   { Write-Host "  ANDROID_SDK : $($toolchain.AndroidHome)" }
    if ($toolchain.BuildToolsDir) { Write-Host "  Build-Tools : $($toolchain.BuildToolsDir)" }
    if (-not $opts.CertOnly) {
        Write-Host "  前置静态校验: $(if ($opts.SkipValidate) { '已跳过 (--skip-validate)' } elseif ($opts.RunUnitTests) { '静态校验 + 单元测试 (--validate)' } else { '默认启用 (UTS / SFC / Integration)' })"
        Write-Host "  离线资源目录: $resourceDir"
        Write-Host "  发布输出目录: $outputDir"
        if ($nativeDir) { Write-Host "  原生工程目录: $nativeDir" }
        elseif (-not $opts.ExportOnly) { Write-Host '  原生工程目录: [未检测到，本次仅执行无头转译并导出离线资源]' }
    }
    Write-Host '====================================================================' -ForegroundColor Cyan

    if ($opts.CertOnly) {
        Write-Host ''
        Write-Ok '本地证书准备与校验完成（--cert-only，未执行编译）。'
        exit 0
    }

    if (-not $opts.SkipValidate -and -not $opts.SkipExport) {
        $validateNode = if ($toolchain.SystemNodeExe) { $toolchain.SystemNodeExe } elseif ($compiler) { $compiler.NodeExe } else { '' }
        Invoke-AppValidation -AppDir $appDir -NodeExe $validateNode -RunUnitTests:$opts.RunUnitTests
    }

    $runStamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $buildLog = Join-Path $logDir "pack-android-offline-$($opts.TargetEnv)-$($opts.Environment)-$runStamp.log"
    Write-Utf8NoBom -Path $buildLog -Content "Started: $((Get-Date).ToString('o')) | TargetEnv: $($opts.TargetEnv) ($effectiveApiBaseUrl) | BuildType: $($opts.Environment) | App: $($manifest.Name) ($($manifest.AppId)) v$($manifest.VersionName) ($($manifest.VersionCode))`r`n"

    if (-not $opts.SkipExport) {
        Export-OfflineAndroidResources -Compiler $compiler -RepoRoot $repoRoot -AppDir $appDir -AppId $manifest.AppId `
            -VersionName $manifest.VersionName -VersionCode $manifest.VersionCode `
            -DistDir $distDir -ResourceDir $resourceDir -LogDir $logDir -BuildLog $buildLog `
            -TargetEnv $opts.TargetEnv -EffectiveApiBaseUrl $effectiveApiBaseUrl -UseOverrideApi:$useOverrideApi -DoClean:$opts.DoClean
    }
    $exportedManifest = Join-Path $resourceDir "$($manifest.AppId)\www\manifest.json"
    if (-not [IO.File]::Exists($exportedManifest)) {
        throw "未找到有效的本地离线资源：$exportedManifest"
    }
    if ($opts.SkipExport) {
        $existingIndexKt = Join-Path $resourceDir 'uniappx\app-android\src\index.kt'
        if (-not [IO.File]::Exists($existingIndexKt)) {
            throw "使用 --skip-export 时未找到已转译的 Kotlin 文件：$existingIndexKt"
        }
        $existingKtText = [IO.File]::ReadAllText($existingIndexKt, [Text.Encoding]::UTF8)
        $expectedSkipApi = 'val\s+apiBaseUrl(?:\s*:\s*String)?\s*=\s*' + [Regex]::Escape('"' + $effectiveApiBaseUrl + '"')
        if ($existingKtText -notmatch $expectedSkipApi) {
            throw "安全拦截：当前离线资源 $existingIndexKt 中的 apiBaseUrl 与本次目标地址（$effectiveApiBaseUrl）不匹配，禁止使用 --skip-export，请移除 --skip-export 重新转译。"
        }
        $expectedSkipCode = 'val\s+fallbackVersionCode(?:\s*:\s*Number)?\s*=\s*' + $manifest.VersionCode + '\b'
        $expectedSkipVer  = '"version"\s+to\s+' + [Regex]::Escape('"' + $manifest.VersionName + '"')
        if ($existingKtText -notmatch $expectedSkipCode -or $existingKtText -notmatch $expectedSkipVer) {
            throw "安全拦截：当前离线资源 $existingIndexKt 中的版本信息与 manifest.json（v$($manifest.VersionName) / $($manifest.VersionCode)）不匹配，请移除 --skip-export 重新转译。"
        }
    }

    Write-Host ''
    Write-Ok '本地离线资源已就绪：'
    Write-Host "     - 应用资源 (assets/apps): $(Join-Path $resourceDir $manifest.AppId)"
    if (Test-Path -LiteralPath (Join-Path $resourceDir 'uniappx\app-android\src')) {
        Write-Host "     - Kotlin 源码 (VDOM)    : $(Join-Path $resourceDir 'uniappx\app-android\src')"
    }
    if (Test-Path -LiteralPath (Join-Path $resourceDir 'uni_modules')) {
        Write-Host "     - UTS 原生插件          : $(Join-Path $resourceDir 'uni_modules')"
    }

    if ($opts.ExportOnly) {
        Write-Host ''
        Write-Ok "已按 --export-only 完成无头转译与离线资源导出。日志：$buildLog"
        exit 0
    }

    if (-not $nativeDir) {
        Show-NativeSetupGuide -AppDir $appDir -RepoRoot $repoRoot -PackageName $opts.PackageName -Cert $cert -ExportedManifestPath $exportedManifest
        exit 0
    }

    Sync-OfflineResourcesToNativeProject -ResourceDir $resourceDir -NativeDir $nativeDir -ModuleName $opts.ModuleName -AppId $manifest.AppId
    Build-AndVerifyLocalApk -Opts $opts -Manifest $manifest -Toolchain $toolchain -Cert $cert -NativeDir $nativeDir `
        -OutputDirectory $outputDir -EffectiveApiBaseUrl $effectiveApiBaseUrl -EffectiveDCloudAppKey $effectiveDCloudAppKey -BuildLog $buildLog

    Write-Host ''
    Write-Ok "本地离线编译打包全部完成。详细日志：$buildLog"
    exit 0
} catch {
    Write-Host ''
    Write-Err $_.Exception.Message
    exit 1
}
