# 双喜 WMS (uni-app x) Android 纯本地离线编译打包脚本（方案 A：无头转译 + Gradle 编 APK）
# 参照 Build-Android.ps1 工程规范：
#   - 零 HBuilderX IDE / cli.exe 依赖：直接通过无头 node + uni.js 将 .uvue/.uts 转译为 Kotlin 与静态资源
#   - 原子化本地密钥库生成（临时同级文件 + 原子 Move）与已有证书自动别名识别
#   - 本地 Gradle 编译 APK + 基于 keytool -exportcert / apksigner.jar / aapt2.exe 的严格门禁校验
#   - 原子归档发布 APK 并生成发布清单（含 APK 文件 SHA-256）
# 兼容 Windows PowerShell 5.1 与 PowerShell 7+，由根目录 pack-android.bat 调用。

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:Utf8NoBom = New-Object System.Text.UTF8Encoding($false)
try {
    [Console]::InputEncoding = $script:Utf8NoBom
    [Console]::OutputEncoding = $script:Utf8NoBom
} catch {}
$OutputEncoding = $script:Utf8NoBom

# ============================================================================
# 1. 基础输出、交互提示与子进程封装
# ============================================================================

function Write-Info { param([string]$Message) Write-Host "[INFO] $Message" }
function Write-Step { param([string]$Message) Write-Host ''; Write-Host "[STEP] $Message" -ForegroundColor Cyan }
function Write-Ok   { param([string]$Message) Write-Host "[OK] $Message" -ForegroundColor Green }
function Write-Warn { param([string]$Message) Write-Host "[WARN] $Message" -ForegroundColor Yellow }
function Write-Err  { param([string]$Message) Write-Host "[ERROR] $Message" -ForegroundColor Red }

function Test-InteractiveConsole {
    param([bool]$NoPause)
    if ($NoPause) { return $false }
    try { return (-not [Console]::IsInputRedirected) } catch { return $false }
}

function Read-BuildValue {
    param(
        [Parameter(Mandatory = $true)][string]$Prompt,
        [string]$Default = '',
        [switch]$Secret,
        [switch]$AllowEmpty
    )
    $label = if ($Default -and -not $Secret) { "$Prompt [$Default]" } else { $Prompt }
    if ($Secret) {
        $secure = Read-Host -Prompt $label -AsSecureString
        $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
        try { $value = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr) }
        finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
    } else {
        $value = [string](Read-Host -Prompt $label)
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
    Write-Host $Title
    for ($i = 0; $i -lt $Labels.Count; $i++) {
        Write-Host ("  [{0}] {1}" -f ($i + 1), $Labels[$i])
    }
    Write-Host '  [0] 退出'
    $pick = (Read-Host -Prompt "请选择 [0-$($Labels.Count)，默认 $DefaultIndex]").Trim()
    if ([string]::IsNullOrEmpty($pick)) { $pick = [string]$DefaultIndex }
    if ($pick -eq '0') { return $null }
    if ($pick -match '^\d+$' -and [int]$pick -ge 1 -and [int]$pick -le $Labels.Count) {
        return $Values[[int]$pick - 1]
    }
    throw "无效选项：$pick"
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
        $lines = @(& $FilePath @Arguments 2>&1 | ForEach-Object { [string]$_ })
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
    $ErrorActionPreference = 'Continue'
    try {
        if ($WorkingDirectory) { Push-Location -LiteralPath $WorkingDirectory; $pushed = $true }
        & $FilePath @Arguments 2>&1 | ForEach-Object {
            $line = [string]$_
            foreach ($secret in $MaskSecrets) {
                if (-not [string]::IsNullOrEmpty($secret)) { $line = $line.Replace($secret, '******') }
            }
            Write-Host $line
            if ($LogFile) {
                [IO.File]::AppendAllText($LogFile, ($line + [Environment]::NewLine), $script:Utf8NoBom)
            }
        }
        $code = $LASTEXITCODE
    } finally {
        if ($pushed) { Pop-Location }
        $ErrorActionPreference = $prevEap
        foreach ($k in $ExtraEnv.Keys) {
            [Environment]::SetEnvironmentVariable($k, $savedEnv[$k], 'Process')
        }
    }
    return $code
}

function New-RandomStrongPassword {
    param([int]$Length = 16)
    $alphabet = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789'
    $chars = New-Object char[] $Length
    $bytes = New-Object byte[] ($Length * 2)
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { if ($rng -is [IDisposable]) { $rng.Dispose() } }
    for ($i = 0; $i -lt $Length; $i++) {
        $chars[$i] = $alphabet[[BitConverter]::ToUInt16($bytes, $i * 2) % $alphabet.Length]
    }
    return (-join $chars)
}

function Read-TrimmedUtf8File {
    param([Parameter(Mandatory = $true)][string]$Path)
    return ([IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8).TrimStart([char]0xFEFF).Trim())
}

function Write-Utf8NoBom {
    param([Parameter(Mandatory = $true)][string]$Path, [Parameter(Mandatory = $true)][string]$Content)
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

# ============================================================================
# 2. 参数解析与帮助
# ============================================================================

function Show-Help {
    @"

用法:
  pack-android.bat [选项]

说明:
  双喜 WMS (uni-app x) Android 纯本地离线编译打包脚本（无头转译 + Gradle 编 APK）：
    - 证书管理：支持【使用本地已有证书】或【原子化自动生成本地证书】（PKCS12 / RSA 3072 / 100年）
    - 无头转译：直接调用 node + uni.js build -p app-android 生成 Kotlin 源码与静态资源（不启动 HBuilderX / cli.exe）
    - 离线编译：同步至本地 Android 原生工程并通过 Gradle + JDK + Android SDK 编译 APK
    - 严格门禁：通过 keytool -exportcert + apksigner.jar + aapt2.exe 校验签名摘要、包名、
                版本、debuggable 标志及 ABI，全部通过后原子发布 APK 并输出发布清单与文件 SHA-256

常用选项:
  --env MODE               构建环境：release（正式签名包，默认）或 debug（本地调试包）
  --cert-mode MODE         证书模式：local（使用本地证书）或 auto（自动生成本地证书）
  --use-cert               等同于 --cert-mode local
  --gen-cert               等同于 --cert-mode auto
  --cert-only              仅生成/校验本地证书并输出指纹，不执行导出或编译
  --cert-file PATH         指定证书文件路径（默认 certs\App\shuangxi-wms.keystore，local 自动发现 *.keystore/*.jks）
  --cert-alias ALIAS       指定证书别名（local 省略时自动识别；auto 默认 shuangxi-wms）
  --cert-password-file F   指定证书密码文件（默认 certs\App\证书密码.txt）
  --cert-dname DNAME       auto 模式生成证书的主题名（默认 CN=Shuangxi WMS, OU=IT, O=Shuangxi, C=CN）
  --force-gen-cert         auto 模式允许覆盖已有证书（覆盖前自动备份旧证书与密码文件）

离线编译与门禁选项:
  --native-dir DIR         指定本地 Android 原生工程目录（默认自动检测 App\native-android 或 android\）
  --module NAME            Gradle 模块名（默认 app）
  --task TASK              覆盖 Gradle 任务（默认 :<module>:assembleRelease 或 assembleDebug）
  --out-dir DIR            APK 与发布清单输出目录（默认 App\unpackage\release\apk）
  --require-abis LIST      release 模式下 native APK 必须包含的 ABI（逗号分隔，默认 arm64-v8a；none 跳过）
  --export-only            仅执行无头转译并导出本地离线资源，不执行原生 Gradle 编译
  --skip-export            跳过前端无头转译，直接使用现有离线资源进行同步与 Gradle 编译
  --clean                  转译前先清空 App\unpackage\dist\build\app-android 与 App\unpackage\resources\app-android
  --validate               打包前先执行 App 的 validate:uts / validate:sfc / validate:integration / test
  --packagename PKG        覆盖预期 Android 包名（默认 uni.app.UNIF188260）
  --compiler-dir DIR       指定 uni-app x 编译器插件根目录（兼容 --hx，默认自动探测）
  --hx DIR                 等同于 --compiler-dir
  --no-open                编译完成后不自动打开文件资源管理器（默认自动打开并选中 APK）
  --no-pause               非交互静默模式，结束不暂停
  -h, --help               显示本帮助

环境变量覆盖:
  WMS_ANDROID_ENV / WMS_NO_OPEN / ANDROID_CERT_MODE / ANDROID_CERT_FILE / ANDROID_CERT_ALIAS /
  ANDROID_CERT_PASSWORD_FILE / ANDROID_CERT_PASSWORD / ANDROID_STORE_PASSWORD /
  ANDROID_NATIVE_PROJECT_DIR / ANDROID_PACKAGE_NAME / UNI_COMPILER_HOME / HBUILDERX_HOME / JAVA_HOME / ANDROID_HOME

"@ | Write-Host
}

function Parse-CliArgs {
    param([string[]]$RawArgs)
    $opts = [ordered]@{
        ShowHelp          = $false
        Environment       = if ($env:WMS_ANDROID_ENV) { $env:WMS_ANDROID_ENV.Trim().ToLower() } else { 'release' }
        CertMode          = if ($env:ANDROID_CERT_MODE) { $env:ANDROID_CERT_MODE.Trim().ToLower() } else { '' }
        CertOnly          = $false
        ForceGenCert      = $false
        CertFile          = if ($env:ANDROID_CERT_FILE) { $env:ANDROID_CERT_FILE.Trim() } else { '' }
        CertAlias         = if ($env:ANDROID_CERT_ALIAS) { $env:ANDROID_CERT_ALIAS.Trim() } else { '' }
        CertPasswordFile  = if ($env:ANDROID_CERT_PASSWORD_FILE) { $env:ANDROID_CERT_PASSWORD_FILE.Trim() } else { '' }
        CertDname         = if ($env:ANDROID_CERT_DNAME) { $env:ANDROID_CERT_DNAME.Trim() } else { 'CN=Shuangxi WMS, OU=IT, O=Shuangxi, L=China, ST=China, C=CN' }
        PackageName       = if ($env:ANDROID_PACKAGE_NAME) { $env:ANDROID_PACKAGE_NAME.Trim() } else { 'uni.app.UNIF188260' }
        NativeDir         = if ($env:ANDROID_NATIVE_PROJECT_DIR) { $env:ANDROID_NATIVE_PROJECT_DIR.Trim() } else { '' }
        NativeDirExplicit = [bool](-not [string]::IsNullOrWhiteSpace($env:ANDROID_NATIVE_PROJECT_DIR))
        ModuleName        = 'app'
        GradleTask        = ''
        OutputDir         = ''
        RequireAbis       = @('arm64-v8a')
        ExportOnly        = $false
        SkipExport        = $false
        DoClean           = $false
        DoValidate        = $false
        CompilerHome      = if ($env:UNI_COMPILER_HOME) { $env:UNI_COMPILER_HOME.Trim() } elseif ($env:HBUILDERX_HOME) { $env:HBUILDERX_HOME.Trim() } else { '' }
        NoOpen            = ($env:WMS_NO_OPEN -eq '1')
        NoPause           = $false
    }

    for ($i = 0; $i -lt $RawArgs.Count; $i++) {
        $arg = $RawArgs[$i]
        switch ($arg.ToLower()) {
            '-h'               { $opts.ShowHelp = $true }
            '--help'           { $opts.ShowHelp = $true }
            '/?'               { $opts.ShowHelp = $true }
            '--gen-cert'       { $opts.CertMode = 'auto' }
            '--use-cert'       { $opts.CertMode = 'local' }
            '--cert-only'      { $opts.CertOnly = $true }
            '--force-gen-cert' { $opts.ForceGenCert = $true }
            '--export-only'    { $opts.ExportOnly = $true }
            '--skip-export'    { $opts.SkipExport = $true }
            '--clean'          { $opts.DoClean = $true }
            '--validate'       { $opts.DoValidate = $true }
            '--no-open'        { $opts.NoOpen = $true }
            '--no-pause'       { $opts.NoPause = $true }
            '--env' {
                $i++; if ($i -ge $RawArgs.Count) { throw '--env 缺少参数值（release 或 debug）。' }
                $opts.Environment = $RawArgs[$i].Trim().ToLower()
            }
            '--cert-mode' {
                $i++; if ($i -ge $RawArgs.Count) { throw '--cert-mode 缺少参数值（local 或 auto）。' }
                $opts.CertMode = $RawArgs[$i].Trim().ToLower()
            }
            '--cert-file'          { $i++; if ($i -ge $RawArgs.Count) { throw '--cert-file 缺少路径参数。' };          $opts.CertFile = $RawArgs[$i].Trim() }
            '--cert-alias'         { $i++; if ($i -ge $RawArgs.Count) { throw '--cert-alias 缺少别名参数。' };         $opts.CertAlias = $RawArgs[$i].Trim() }
            '--cert-password-file' { $i++; if ($i -ge $RawArgs.Count) { throw '--cert-password-file 缺少路径参数。' }; $opts.CertPasswordFile = $RawArgs[$i].Trim() }
            '--cert-dname'         { $i++; if ($i -ge $RawArgs.Count) { throw '--cert-dname 缺少 DN 参数。' };         $opts.CertDname = $RawArgs[$i].Trim() }
            '--native-dir'         { $i++; if ($i -ge $RawArgs.Count) { throw '--native-dir 缺少目录参数。' };         $opts.NativeDir = $RawArgs[$i].Trim(); $opts.NativeDirExplicit = $true }
            '--module'             { $i++; if ($i -ge $RawArgs.Count) { throw '--module 缺少模块名。' };               $opts.ModuleName = $RawArgs[$i].Trim() }
            '--task'               { $i++; if ($i -ge $RawArgs.Count) { throw '--task 缺少 Gradle 任务名。' };         $opts.GradleTask = $RawArgs[$i].Trim() }
            '--out-dir'            { $i++; if ($i -ge $RawArgs.Count) { throw '--out-dir 缺少输出目录。' };            $opts.OutputDir = $RawArgs[$i].Trim() }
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

    if ($opts.Environment -notin @('release', 'debug')) { throw "无效 --env：$($opts.Environment)（仅支持 release 或 debug）。" }
    if ($opts.CertMode -and ($opts.CertMode -notin @('local', 'auto'))) { throw "无效 --cert-mode：$($opts.CertMode)（仅支持 local 或 auto）。" }
    if ($opts.ExportOnly -and $opts.SkipExport) { throw '--export-only 与 --skip-export 不能同时使用。' }
    return [pscustomobject]$opts
}

# ============================================================================
# 3. 清单读取与本地工具链探测（参照 Build-Android.ps1 local.properties/JDK/Build-Tools 策略）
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
        throw "manifest.json 中的 appid 或 versionName 无效。"
    }
    return [pscustomobject]@{
        Path        = $path
        Name        = [string]$m.name
        AppId       = [string]$m.appid
        VersionName = [string]$m.versionName
        VersionCode = $codeNum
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

function Find-NativeProjectDir {
    param([string]$ConfiguredDir, [bool]$IsExplicit, [string]$AppDir, [string]$RepoRoot)
    if ($ConfiguredDir) {
        $resolved = Resolve-NormalizedPath -Path $ConfiguredDir -BaseDir $RepoRoot
        if (-not (Test-Path -LiteralPath $resolved -PathType Container)) {
            throw "指定的 Android 原生工程目录不存在：$resolved"
        }
        $hasSettings = [IO.File]::Exists((Join-Path $resolved 'settings.gradle')) -or [IO.File]::Exists((Join-Path $resolved 'settings.gradle.kts'))
        if (-not $hasSettings) {
            $nested = Join-Path $resolved 'uniappxnativepackage'
            if ([IO.File]::Exists((Join-Path $nested 'settings.gradle')) -or [IO.File]::Exists((Join-Path $nested 'settings.gradle.kts'))) {
                return $nested
            }
            throw "指定目录缺少 settings.gradle / settings.gradle.kts，不是有效的 Android Gradle 工程：$resolved"
        }
        return $resolved
    }
    if ($IsExplicit) { return '' }
    foreach ($cand in @(
        (Join-Path $AppDir 'native-android'),
        (Join-Path $RepoRoot 'android'),
        (Join-Path $RepoRoot 'android\uniappxnativepackage')
    )) {
        if ([IO.File]::Exists((Join-Path $cand 'settings.gradle')) -or [IO.File]::Exists((Join-Path $cand 'settings.gradle.kts'))) {
            return $cand
        }
    }
    return ''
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

    # 3. Build Tools（自动取最高版本，定位 aapt2.exe 与 lib\apksigner.jar）
    $buildToolsDir = ''
    $aapt2Exe = ''
    $apkSignerJar = ''
    if ($sdk) {
        $btRoot = Join-Path $sdk 'build-tools'
        if (Test-Path -LiteralPath $btRoot -PathType Container) {
            $btCandidates = @(Get-ChildItem -LiteralPath $btRoot -Directory -ErrorAction SilentlyContinue | Sort-Object {
                $ver = $null
                if ([Version]::TryParse(($_.Name -replace '[^0-9.]', ''), [ref]$ver)) { $ver } else { [Version]'0.0.0' }
            } -Descending)
            foreach ($bt in $btCandidates) {
                $candAapt = Join-Path $bt.FullName 'aapt2.exe'
                $candSigner = Join-Path $bt.FullName 'lib\apksigner.jar'
                if ([IO.File]::Exists($candAapt) -and [IO.File]::Exists($candSigner)) {
                    $buildToolsDir = $bt.FullName
                    $aapt2Exe = $candAapt
                    $apkSignerJar = $candSigner
                    break
                }
            }
        }
    }

    # 4. 兜底 Gradle（无 gradlew.bat 时使用）
    $gradleExe = ''
    $gCmd = Get-Command 'gradle.bat' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($gCmd) { $gradleExe = $gCmd.Source }
    elseif ([IO.File]::Exists('D:\gradle-8.14.5\bin\gradle.bat')) { $gradleExe = 'D:\gradle-8.14.5\bin\gradle.bat' }

    return [pscustomobject]@{
        JavaHome      = $javaHome
        JavaExe       = $javaExe
        KeytoolExe    = $keytoolExe
        AndroidHome   = $sdk
        BuildToolsDir = $buildToolsDir
        Aapt2Exe      = $aapt2Exe
        ApkSignerJar  = $apkSignerJar
        GradleExe     = $gradleExe
    }
}

# ============================================================================
# 4. 本地签名证书管理（原子生成 + 自动别名识别 + DER 证书导出校验）
# ============================================================================

function Get-LocalKeystoreCandidates {
    param([Parameter(Mandatory = $true)][string]$CertsDir)
    if (-not (Test-Path -LiteralPath $CertsDir -PathType Container)) { return @() }
    return @(
        Get-ChildItem -LiteralPath $CertsDir -File -ErrorAction SilentlyContinue |
            Where-Object { ($_.Extension -ieq '.keystore' -or $_.Extension -ieq '.jks') -and ($_.Name -notmatch '\.bak-') } |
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

    # 参照 Build-Android.ps1：keytool 会原地修改已有文件，先生成到同级临时文件再原子 Move 发布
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
            $sha256Raw = [BitConverter]::ToString($sha256Alg.ComputeHash($cerBytes)).Replace('-', '').ToLowerInvariant()
            $sha1Colon = [BitConverter]::ToString($sha1Alg.ComputeHash($cerBytes)).Replace('-', ':')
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

function Resolve-AndroidSigning {
    param(
        [Parameter(Mandatory = $true)][pscustomobject]$Opts,
        [Parameter(Mandatory = $true)][string]$CertsDir,
        [Parameter(Mandatory = $true)][string]$RepoRoot,
        [Parameter(Mandatory = $true)][string]$StageDir,
        [Parameter(Mandatory = $true)][string]$KeytoolExe,
        [Parameter(Mandatory = $true)][bool]$Interactive
    )
    if (-not $KeytoolExe) { throw '未找到 keytool.exe，请检查 JAVA_HOME 或安装 JDK 17。' }

    $defaultStore = Join-Path $CertsDir 'shuangxi-wms.keystore'
    $existingList = @(Get-LocalKeystoreCandidates -CertsDir $CertsDir)

    # 1. 交互选择证书模式（未通过参数显式指定时）
    if (-not $Opts.CertMode) {
        if ($Interactive) {
            $hint = if ($existingList.Count -gt 0) {
                "已检测到本地证书（$($existingList[0].Name)）。已发布的应用应沿用原密钥库，才能覆盖升级。"
            } else {
                'certs\App 暂无签名密钥库。首次发布可选择自动生成新密钥库，或指定其他已有密钥库。'
            }
            $defaultIdx = if ($existingList.Count -gt 0) { 1 } else { 2 }
            $choice = Select-BuildItem -Title $hint `
                -Labels @('使用本地已有证书（本地离线编译）', '自动生成新本地证书（本地离线编译）', '仅校验本地已有证书并查看指纹', '仅自动生成新本地证书并查看指纹') `
                -Values @('local', 'auto', 'local-only', 'auto-only') -DefaultIndex $defaultIdx
            if (-not $choice) { return $null }
            if ($choice -eq 'local-only') { $Opts.CertMode = 'local'; $Opts.CertOnly = $true }
            elseif ($choice -eq 'auto-only') { $Opts.CertMode = 'auto'; $Opts.CertOnly = $true }
            else { $Opts.CertMode = $choice }
        } else {
            $Opts.CertMode = 'local'
        }
    }

    $create = ($Opts.CertMode -eq 'auto')
    $storePath = ''
    if ($Opts.CertFile) {
        $storePath = Resolve-NormalizedPath -Path $Opts.CertFile -BaseDir $RepoRoot
    } elseif ($create) {
        $storePath = $defaultStore
    } elseif ($existingList.Count -eq 1) {
        $storePath = $existingList[0].FullName
        Write-Info "自动发现本地密钥库：$storePath"
    } elseif ($existingList.Count -gt 1) {
        if ($Interactive) {
            $labels = @($existingList | ForEach-Object { "$($_.Name) ($($_.LastWriteTime.ToString('yyyy-MM-dd HH:mm')))" }) + @('手动输入其他密钥库路径')
            $values = @($existingList | ForEach-Object { $_.FullName }) + @('__manual__')
            $picked = Select-BuildItem -Title '在 certs\App 中发现多个本地密钥库，请选择：' -Labels $labels -Values $values -DefaultIndex 1
            if (-not $picked) { return $null }
            $storePath = if ($picked -eq '__manual__') {
                Resolve-NormalizedPath -Path (Read-BuildValue -Prompt '已有 Android 正式签名密钥库文件路径（JKS 或 PKCS12）') -BaseDir $RepoRoot
            } else { $picked }
        } else {
            throw "certs\App 中存在多个密钥库（$(($existingList | ForEach-Object { $_.Name }) -join ', ')），请通过 --cert-file 明确指定。"
        }
    } else {
        if ($Interactive) {
            $storePath = Resolve-NormalizedPath -Path (Read-BuildValue -Prompt '已有 Android 正式签名密钥库文件路径（支持直接拖入）') -BaseDir $RepoRoot
        } else {
            throw "未找到本地 Android 签名密钥库（默认 $defaultStore）。首次发布请使用 --gen-cert 自动生成，或用 --cert-file 指定已有密钥库。"
        }
    }

    $passFile = if ($Opts.CertPasswordFile) {
        Resolve-NormalizedPath -Path $Opts.CertPasswordFile -BaseDir $RepoRoot
    } else {
        Join-Path ([IO.Path]::GetDirectoryName($storePath)) '证书密码.txt'
    }

    # 2. 防误覆盖保护（已有发布版本必须沿用同一签名）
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
            if ([IO.File]::Exists($passFile)) {
                $passBak = "$passFile.bak-$bakStamp"
                Copy-Item -LiteralPath $passFile -Destination $passBak -Force
                Write-Warn "已备份原密码文件至：$passBak"
            }
        }
    } elseif (-not $create -and -not [IO.File]::Exists($storePath)) {
        throw "找不到 Android 签名密钥库文件：$storePath"
    }

    # 3. 读取或生成密码（优先环境变量 -> 密码文件 -> 交互输入/自动生成）
    $storePassword = if ($env:ANDROID_STORE_PASSWORD) { $env:ANDROID_STORE_PASSWORD.Trim() }
                     elseif ($env:ANDROID_CERT_PASSWORD) { $env:ANDROID_CERT_PASSWORD.Trim() } else { '' }
    $keyPassword   = if ($env:ANDROID_CERT_PASSWORD) { $env:ANDROID_CERT_PASSWORD.Trim() } else { '' }
    $usedPassFile  = ''

    if (-not $storePassword) {
        if ($create) {
            if ($Interactive) {
                $entered = Read-BuildValue -Prompt '设置新密钥库密码（至少 6 位，直接回车自动生成 16 位强随机密码）' -Secret -AllowEmpty
                if ([string]::IsNullOrEmpty($entered)) {
                    $storePassword = New-RandomStrongPassword -Length 16
                    Write-Info '已自动生成 16 位强随机密码。'
                } else {
                    if ($entered.Length -lt 6) { throw 'Android 签名密钥库密码不能少于 6 位。' }
                    $confirm = Read-BuildValue -Prompt '请再次输入密码确认' -Secret
                    if ($entered -ne $confirm) { throw '两次输入的密码不一致。' }
                    $storePassword = $entered
                }
            } else {
                $storePassword = New-RandomStrongPassword -Length 16
                Write-Info '已自动生成 16 位强随机密码。'
            }
            $keyPassword = $storePassword
        } else {
            $passCandidates = New-Object Collections.Generic.List[string]
            $passCandidates.Add($passFile)
            $defaultPass = Join-Path $CertsDir '证书密码.txt'
            if ($defaultPass -ine $passFile) { $passCandidates.Add($defaultPass) }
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
                    throw "未找到密钥库密码文件（$passFile），请设置 ANDROID_CERT_PASSWORD 或通过 --cert-password-file 指定。"
                }
            }
            if (-not $keyPassword) {
                $keyPassword = if ($usedPassFile -or -not $Interactive) { $storePassword } else {
                    Read-BuildValue -Prompt 'Android 私钥密码（回车沿用密钥库密码）' -Secret -Default $storePassword
                }
            }
        }
    } elseif (-not $keyPassword) {
        $keyPassword = $storePassword
    }

    # 4. 生成或解析别名
    $alias = $Opts.CertAlias
    if ($create) {
        if (-not $alias) { $alias = 'shuangxi-wms' }
        Write-Step '正在原子生成本地 Android 签名密钥库（PKCS12 / RSA 3072 / 100年有效期）...'
        New-AndroidSigningStore -KeytoolExe $KeytoolExe -StorePath $storePath -Alias $alias `
            -StorePassword $storePassword -KeyPassword $keyPassword -Dname $Opts.CertDname
        Write-Utf8NoBom -Path $passFile -Content $storePassword
        $usedPassFile = $passFile
        Write-Ok "密钥库密码已写入：$passFile（控制台与日志不回显明文）"
        Write-Warn '请妥善离线备份 certs\App\ 目录（已被 .gitignore 排除），避免丢失正式签名密钥！'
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

    # 5. 导出 DER 证书计算精确 SHA-256 摘要（与 apksigner verify 严格比对）
    $details = Export-KeystoreSignerDetails -KeytoolExe $KeytoolExe -StorePath $storePath -Alias $alias -StorePassword $storePassword -StageDir $StageDir

    return [pscustomobject]@{
        SourceMode        = if ($create) { 'auto (本次原子新生成)' } else { 'local (使用本地已有证书)' }
        StorePath         = $storePath
        Alias             = $alias
        PasswordFile      = $usedPassFile
        StorePassword     = $storePassword
        KeyPassword       = $keyPassword
        SignerSha256Raw   = $details.SignerSha256Raw
        SignerSha256Colon = $details.SignerSha256Colon
        SignerSha1Colon   = $details.SignerSha1Colon
        Valid             = $details.Valid
    }
}

# ============================================================================
# 5. 校验、离线资源导出、原生工程同步与严格门禁构建
# ============================================================================

function Invoke-AppValidation {
    param([Parameter(Mandatory = $true)][string]$AppDir)
    Write-Step '执行 App 静态校验与单元测试...'
    $pnpm = Get-Command 'pnpm.cmd' -ErrorAction SilentlyContinue
    if (-not $pnpm) { $pnpm = Get-Command 'pnpm' -ErrorAction SilentlyContinue }
    if (-not $pnpm) { throw '未找到 pnpm，无法执行 --validate。' }
    foreach ($cmdArgs in @(@('run', 'validate:uts'), @('run', 'validate:sfc'), @('run', 'validate:integration'), @('test'))) {
        $code = Invoke-NativeStream -FilePath $pnpm.Source -Arguments $cmdArgs -WorkingDirectory $AppDir
        if ($code -ne 0) { throw "App 校验失败：pnpm $($cmdArgs -join ' ')（退出码 $code）" }
    }
    Write-Ok 'App 静态校验与单元测试全部通过。'
}

function Get-CompilerLogErrors {
    param([Parameter(Mandatory = $true)][string]$LogFile)
    if (-not [IO.File]::Exists($LogFile)) { return @() }
    $ansiPattern = '\x1B\[[0-?]*[ -/]*[@-~]'
    $errorPattern = '(?i)(?:\berror\s+(?:TS|UTS|KOTLIN)\d*\b|(?:^|[\s\]])(?:error|fatal error)\s*[:：]|\[(?:error|fatal)\]|\b(?:compilation|compile|build)\s+failed\b|\bFAILURE:\s*Build failed\b|\bBUILD FAILED\b|(?:^|\s)e:\s+(?:file://|.*\.kt(?:[:\s]|$)|.*(?:Unresolved reference|Type mismatch|Cannot infer|Expecting))|(?:UTS|Kotlin|原生|资源|项目|源码|代码)[^\r\n]{0,24}(?:编译失败|编译错误)|(?:^|\s)编译失败)'
    return @(Get-Content -LiteralPath $LogFile -Encoding UTF8 | ForEach-Object {
        $plain = [Regex]::Replace([string]$_, $ansiPattern, '')
        if ($plain -match $errorPattern) { $plain }
    })
}

function Export-OfflineAndroidResources {
    param(
        [Parameter(Mandatory = $true)][pscustomobject]$Compiler,
        [Parameter(Mandatory = $true)][string]$AppDir,
        [Parameter(Mandatory = $true)][string]$AppId,
        [Parameter(Mandatory = $true)][string]$DistDir,
        [Parameter(Mandatory = $true)][string]$ResourceDir,
        [Parameter(Mandatory = $true)][string]$BuildLog,
        [Parameter(Mandatory = $true)][bool]$DoClean
    )
    if ($DoClean) {
        foreach ($d in @($DistDir, $ResourceDir)) {
            if (Test-Path -LiteralPath $d) {
                Write-Step "清理旧编译目录：$d"
                Remove-Item -LiteralPath $d -Recurse -Force
            }
        }
    }

    Write-Step '无头转译 uni-app x -> Android Kotlin 与静态资源（node + uni.js build -p app-android，不启动 HBuilderX）...'
    Write-Info "日志文件：$BuildLog"

    $compileEnv = @{
        HX_APP_ROOT           = $Compiler.RootDir
        UNI_HBUILDERX_PLUGINS = $Compiler.PluginsRoot
        UNI_INPUT_DIR         = $AppDir
        UNI_OUTPUT_DIR        = $DistDir
        UNI_APP_X             = 'true'
        NODE_PATH             = $Compiler.NodeModules
        NODE_ENV              = 'production'
    }
    $code = Invoke-NativeStream -FilePath $Compiler.NodeExe -Arguments @($Compiler.UniCliJs, 'build', '-p', 'app-android') `
        -LogFile $BuildLog -ExtraEnv $compileEnv -WorkingDirectory $AppDir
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
    if (-not [IO.File]::Exists($distManifest)) {
        throw "转译完成但未生成 $distManifest。"
    }

    # 清理旧 AppID 目录避免残留旧版本资源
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
    if (Test-Path -LiteralPath $distKtSrc -PathType Container) {
        Invoke-RobocopySync -Source $distKtSrc -Destination (Join-Path $ResourceDir 'uniappx\app-android\src') -Mirror
    }
    if (Test-Path -LiteralPath $distModules -PathType Container) {
        Invoke-RobocopySync -Source $distModules -Destination (Join-Path $ResourceDir 'uni_modules') -Mirror
    }
}

function Invoke-RobocopySync {
    param([string]$Source, [string]$Destination, [switch]$Mirror)
    [void][IO.Directory]::CreateDirectory($Destination)
    $flag = if ($Mirror) { '/MIR' } else { '/E' }
    $res = Invoke-NativeCapture -FilePath 'robocopy.exe' -Arguments @($Source, $Destination, $flag, '/NFL', '/NDL', '/NJH', '/NJS', '/NC', '/NS')
    if ($res.ExitCode -ge 8) { throw "同步目录失败（robocopy 退出码 $($res.ExitCode)）：$Source -> $Destination" }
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

    $targetAssetsApps = if ($hasUniappxModule) {
        Join-Path $uniappxDir 'src\main\assets\apps'
    } else {
        Join-Path $NativeDir "$ModuleName\src\main\assets\apps"
    }
    $appDst = Join-Path $targetAssetsApps $AppId
    Write-Info "同步 $AppId -> $appDst"
    Invoke-RobocopySync -Source (Join-Path $ResourceDir $AppId) -Destination $appDst -Mirror

    $vdomSrc = Join-Path $ResourceDir 'uniappx\app-android\src'
    $vdomDst = Join-Path $uniappxDir 'src\main\java'
    if (Test-Path -LiteralPath $vdomSrc -PathType Container) {
        if ($hasUniappxModule -or (Test-Path -LiteralPath $vdomDst -PathType Container)) {
            Write-Info "同步 VDOM Kotlin 源码 -> $vdomDst"
            Invoke-RobocopySync -Source $vdomSrc -Destination $vdomDst -Mirror
        } else {
            Write-Warn '原生工程未找到 uniappx 模块（缺少 uniappx\build.gradle），请确认已按 uni-app x VDOM 离线 SDK 文档建立 uniappx 模块。'
        }
    }

    $uniModulesSrc = Join-Path $ResourceDir 'uni_modules'
    if (Test-Path -LiteralPath $uniModulesSrc -PathType Container) {
        Get-ChildItem -LiteralPath $uniModulesSrc -Directory -ErrorAction SilentlyContinue | ForEach-Object {
            $modSrc = Join-Path $_.FullName 'utssdk\app-android\src'
            if (Test-Path -LiteralPath $modSrc -PathType Container) {
                $modDir = Join-Path $NativeDir $_.Name
                $modDst = Join-Path $modDir 'src\main\java'
                if ((Test-GradleModuleDir -ModuleDir $modDir) -or (Test-Path -LiteralPath $modDst -PathType Container)) {
                    Write-Info "同步 UTS 插件 $($_.Name) -> $modDst"
                    Invoke-RobocopySync -Source $modSrc -Destination $modDst -Mirror
                } else {
                    Write-Warn "原生工程未找到 UTS 插件模块 $modDir（缺少 build.gradle），请按离线 SDK 文档接入 $($_.Name)。"
                }
            }
        }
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
    param([string]$VersionName, [int]$VersionCode, [bool]$IsRelease)
    if (-not $IsRelease) { return 'ShuangxiWMS-Android-debug.apk' }
    $label = ($VersionName -replace '[^\p{L}\p{M}\p{N}._+-]+', '-').Trim('._+-')
    if ($label.Length -gt 64) { $label = $label.Substring(0, 64).TrimEnd('._+-') }
    if ($label) { return "ShuangxiWMS-Android-$label-build$VersionCode.apk" }
    return "ShuangxiWMS-Android-build$VersionCode.apk"
}

function Build-AndVerifyLocalApk {
    param(
        [Parameter(Mandatory = $true)][pscustomobject]$Opts,
        [Parameter(Mandatory = $true)][pscustomobject]$Manifest,
        [Parameter(Mandatory = $true)][pscustomobject]$Toolchain,
        [pscustomobject]$Cert,
        [Parameter(Mandatory = $true)][string]$NativeDir,
        [Parameter(Mandatory = $true)][string]$OutputDirectory,
        [Parameter(Mandatory = $true)][string]$BuildLog
    )

    $isRelease = ($Opts.Environment -eq 'release')
    $variant = if ($isRelease) { 'release' } else { 'debug' }
    $module = $Opts.ModuleName
    $taskSuffix = if ($isRelease) { 'Release' } else { 'Debug' }
    $task = if ($Opts.GradleTask) { $Opts.GradleTask } else { ":${module}:assemble$taskSuffix" }

    $wrapper = Join-Path $NativeDir 'gradlew.bat'
    $wrapperJar = Join-Path $NativeDir 'gradle\wrapper\gradle-wrapper.jar'
    $gradleCmd = if ([IO.File]::Exists($wrapper) -and [IO.File]::Exists($wrapperJar)) { $wrapper } elseif ($Toolchain.GradleExe) { $Toolchain.GradleExe } else { '' }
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

    # 参照 Build-Android.ps1：release 注入签名与版本环境变量；debug 显式清空签名变量避免误签正式钥
    $gradleEnv = @{
        ANDROID_HOME             = $Toolchain.AndroidHome
        ANDROID_SDK_ROOT         = $Toolchain.AndroidHome
        WMS_ANDROID_PACKAGE_NAME = $Opts.PackageName
    }
    if ($Toolchain.JavaHome) { $gradleEnv['JAVA_HOME'] = $Toolchain.JavaHome }

    $maskSecrets = @()
    if ($isRelease) {
        $gradleEnv['WMS_SIGN_STORE_FILE']     = $Cert.StorePath
        $gradleEnv['WMS_SIGN_KEY_ALIAS']      = $Cert.Alias
        $gradleEnv['WMS_SIGN_STORE_PASSWORD'] = $Cert.StorePassword
        $gradleEnv['WMS_SIGN_KEY_PASSWORD']   = $Cert.KeyPassword
        $gradleEnv['WMS_ANDROID_VERSION_NAME'] = $Manifest.VersionName
        $gradleEnv['WMS_ANDROID_VERSION_CODE'] = [string]$Manifest.VersionCode
        $maskSecrets = @($Cert.StorePassword, $Cert.KeyPassword)
    } else {
        foreach ($v in @('WMS_SIGN_STORE_FILE', 'WMS_SIGN_KEY_ALIAS', 'WMS_SIGN_STORE_PASSWORD', 'WMS_SIGN_KEY_PASSWORD',
                         'WMS_ANDROID_VERSION_NAME', 'WMS_ANDROID_VERSION_CODE')) {
            $gradleEnv[$v] = $null
        }
    }

    Write-Step "执行本地 Gradle 编译：$task（环境：$variant）"
    Write-Info "Gradle 工具：$gradleCmd"
    if ($isRelease) { Write-Info '正式签名凭据通过 WMS_SIGN_* 进程环境变量注入，不写入命令行参数与日志。' }

    $gradleStart = Get-Date
    # 在原生工程目录内执行 wrapper，避免含空格的检出路径传入 cmd.exe 参数出错
    $code = Invoke-NativeStream -FilePath $gradleCmd -Arguments @($task) -LogFile $BuildLog `
        -MaskSecrets $maskSecrets -ExtraEnv $gradleEnv -WorkingDirectory $NativeDir
    [IO.File]::AppendAllText($BuildLog, "GradleFinished: $((Get-Date).ToString('o')); exit=$code`r`n", $script:Utf8NoBom)
    if ($code -ne 0) { throw "Android Gradle 构建失败，退出码 $code。请查看日志：$BuildLog" }

    # 定位构建产物：优先严格校验 AGP output-metadata.json，缺失时回退最新 .apk
    $variantOutput = Join-Path $NativeDir "$module\build\outputs\apk\$variant"
    $metadataPath = Join-Path $variantOutput 'output-metadata.json'
    $sourceApk = ''
    if ([IO.File]::Exists($metadataPath)) {
        $meta = Get-Content -LiteralPath $metadataPath -Raw -Encoding UTF8 | ConvertFrom-Json
        $expectedApkName = "$module-$variant.apk"
        if ($meta.applicationId -cne $Opts.PackageName -or $meta.variantName -cne $variant -or
            @($meta.elements).Count -ne 1 -or $meta.elements[0].outputFile -cne $expectedApkName) {
            throw "output-metadata.json 未报告预期的单一安装包 $expectedApkName（applicationId=$($meta.applicationId), variant=$($meta.variantName)）。"
        }
        $sourceApk = Join-Path $variantOutput $expectedApkName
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

    # 参照 Build-Android.ps1：复制到临时验签文件，全部门禁通过后再原子 Move 发布
    [void][IO.Directory]::CreateDirectory($OutputDirectory)
    $candidate = Join-Path $OutputDirectory ("verify-" + [Guid]::NewGuid().ToString('N') + '.apk')
    try {
        Copy-Item -LiteralPath $sourceApk -Destination $candidate -Force

        # 门禁 1：apksigner.jar 完整校验 APK 签名（v1/v2/v3）并比对 DER SHA-256 摘要
        Write-Step '执行 APK 签名与清单严格门禁校验（apksigner + aapt2）...'
        $sigRes = Invoke-NativeCapture -FilePath $Toolchain.JavaExe -Arguments @('-jar', $Toolchain.ApkSignerJar, 'verify', '--print-certs', $candidate)
        if ($sigRes.ExitCode -ne 0) {
            throw "apksigner 签名校验失败：$($sigRes.Lines -join [Environment]::NewLine)"
        }
        $digests = @($sigRes.Lines | ForEach-Object {
            if ($_ -match '^(?:Signer #\d+|V\d+(?:\.\d+)? Signer:) certificate SHA-256 digest: ([a-fA-F0-9]{64})\s*$') { $Matches[1].ToLowerInvariant() }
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
        if ($nativeLine) {
            $abis = @([Regex]::Matches($nativeLine, "'([^']+)'") | ForEach-Object { $_.Groups[1].Value })
            if ($isRelease -and $Opts.RequireAbis.Count -gt 0) {
                foreach ($abi in $Opts.RequireAbis) {
                    if ($abis -notcontains $abi) { throw "正式 APK 缺少要求的原生架构：$abi（当前包含：$($abis -join ', ')）。" }
                }
            }
        }

        # 原子发布到最终目录
        $finalName = Get-AndroidOutputFileName -VersionName $apkVersionName -VersionCode ([int]$apkVersionCode) -IsRelease:$isRelease
        $finalApk = Join-Path $OutputDirectory $finalName
        if ([IO.File]::Exists($finalApk)) { [IO.File]::Delete($finalApk) }
        [IO.File]::Move($candidate, $finalApk)

        $apkInfo = Get-Item -LiteralPath $finalApk
        $sizeMb = [Math]::Round($apkInfo.Length / 1MB, 2)
        $fileSha256 = (Get-FileHash -LiteralPath $finalApk -Algorithm SHA256).Hash.ToLowerInvariant()
        $signerHex = if ($digests.Count -gt 0) { $digests[0] } else { '' }

        if ($isRelease) {
            $manifestOut = [ordered]@{
                product        = 'ShuangxiWMS-Android'
                packageId      = $Opts.PackageName
                appId          = $Manifest.AppId
                versionName    = $apkVersionName
                versionCode    = [int]$apkVersionCode
                minSdk         = if ($minSdk) { [int]$minSdk } else { $null }
                abis           = $abis
                fileName       = $finalName
                fileSize       = $apkInfo.Length
                sha256         = $fileSha256
                signerSha256   = $signerHex
                builtAt        = (Get-Date).ToString('o')
            }
            $releaseJsonPath = [IO.Path]::ChangeExtension($finalApk, '.json')
            Write-Utf8NoBom -Path $releaseJsonPath -Content ($manifestOut | ConvertTo-Json -Depth 4)
            Write-Ok "发布清单 JSON : $releaseJsonPath"
        }

        Write-Host ''
        Write-Ok "Android $apkVersionName ($apkVersionCode) 已通过全部包名、版本与签名门禁校验。"
        Write-Ok "最终输出包    : $finalApk ($sizeMb MB)"
        Write-Ok "文件 SHA-256  : $fileSha256"
        if ($signerHex) { Write-Ok "签名 SHA-256  : $signerHex" }
        if ($minSdk)    { Write-Ok "最低 SDK / ABI: API $minSdk | $(if ($abis.Count) { $abis -join ', ' } else { 'universal' })" }

        if (-not $Opts.NoOpen) {
            try {
                if ([IO.File]::Exists($finalApk)) {
                    Start-Process -FilePath 'explorer.exe' -ArgumentList "/select,`"$finalApk`"" | Out-Null
                } else {
                    Start-Process -FilePath 'explorer.exe' -ArgumentList "`"$OutputDirectory`"" | Out-Null
                }
                Write-Info "已打开文件资源管理器定位 APK：$finalApk"
            } catch {
                Write-Warn "自动打开文件资源管理器失败：$($_.Exception.Message)"
            }
        }
    } finally {
        if ([IO.File]::Exists($candidate)) { Remove-Item -LiteralPath $candidate -Force -ErrorAction SilentlyContinue }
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
    Write-Host "     - $(Join-Path $RepoRoot 'android')"
    Write-Host "     - $(Join-Path $AppDir 'native-android')"
    Write-Host '  2. 在 DCloud 开发者中心登记包名与本地证书指纹，获取离线 dcloud_appkey 写入 AndroidManifest.xml：'
    Write-Host "     包名   : $PackageName"
    if ($Cert) {
        Write-Host "     SHA1   : $($Cert.SignerSha1Colon)"
        Write-Host "     SHA256 : $($Cert.SignerSha256Colon)"
    }
    if ($requiredModules.Count -gt 0) {
        Write-Host "  3. 本次转译检测到的原生内置模块（共 $($requiredModules.Count) 个，离线工程需引入对应 AAR）："
        Write-Host "     $($requiredModules -join ', ')"
    }
    Write-Host '  4. 在原生工程 app/build.gradle 中读取脚本注入的签名与版本环境变量：'
    Write-Host '     WMS_SIGN_STORE_FILE / WMS_SIGN_KEY_ALIAS / WMS_SIGN_STORE_PASSWORD / WMS_SIGN_KEY_PASSWORD'
    Write-Host '     WMS_ANDROID_VERSION_NAME / WMS_ANDROID_VERSION_CODE / WMS_ANDROID_PACKAGE_NAME'
    Write-Host '  5. 之后运行以下命令即可全自动无头转译 + Gradle 编译 + apksigner/aapt2 严格验签出包：'
    Write-Host '     pack-android.bat --use-cert --native-dir "D:\你的uniappx-android原生工程"'
    Write-Host '--------------------------------------------------------------------'
}

# ============================================================================
# 6. 主流程入口
# ============================================================================

try {
    $opts = Parse-CliArgs -RawArgs $args
    if ($opts.ShowHelp) { Show-Help; exit 0 }

    $repoRoot    = [IO.Path]::GetFullPath((Split-Path -Parent $MyInvocation.MyCommand.Path))
    $appDir      = [IO.Path]::GetFullPath((Join-Path $repoRoot 'App'))
    $certsDir    = Join-Path $repoRoot 'certs\App'
    $distDir     = Join-Path $appDir 'unpackage\dist\build\app-android'
    $resourceDir = Join-Path $appDir 'unpackage\resources\app-android'
    $logDir      = Join-Path $appDir 'unpackage\verification'
    $outputDir   = if ($opts.OutputDir) { Resolve-NormalizedPath -Path $opts.OutputDir -BaseDir $repoRoot } else { Join-Path $appDir 'unpackage\release\apk' }
    [void][IO.Directory]::CreateDirectory($logDir)

    $interactive = Test-InteractiveConsole -NoPause:$opts.NoPause
    $manifest    = Read-AppManifest -AppDir $appDir
    $isRelease   = ($opts.Environment -eq 'release')

    $needCompiler = (-not $opts.CertOnly) -and (-not $opts.SkipExport)
    $compiler = Find-UniCompilerToolchain -PreferredHome $opts.CompilerHome
    if ($needCompiler -and -not $compiler) {
        throw '未找到 uni-app x 无头编译器（plugins\node\node.exe 与 plugins\uniapp-cli-vite）。请通过 --compiler-dir / UNI_COMPILER_HOME 指定目录。'
    }
    $compilerRoot = if ($compiler) { $compiler.RootDir } else { '' }

    $nativeDir = ''
    if (-not $opts.CertOnly -and -not $opts.ExportOnly) {
        $nativeDir = Find-NativeProjectDir -ConfiguredDir $opts.NativeDir -IsExplicit:$opts.NativeDirExplicit -AppDir $appDir -RepoRoot $repoRoot
    }
    $toolchain = Resolve-LocalToolchain -HxDir $compilerRoot -NativeDir $nativeDir

    $cert = $null
    if ($isRelease -or $opts.CertOnly -or $opts.CertMode) {
        $cert = Resolve-AndroidSigning -Opts $opts -CertsDir $certsDir -RepoRoot $repoRoot `
            -StageDir $logDir -KeytoolExe $toolchain.KeytoolExe -Interactive $interactive
        if (-not $cert) { exit 0 }
    }

    # 配置总览
    Write-Host ''
    Write-Host '===================================================================='
    Write-Host '  双喜 WMS - Android 纯本地离线编译配置总览'
    Write-Host '===================================================================='
    Write-Host "  构建环境    : $($opts.Environment)"
    Write-Host "  应用 / AppID: $($manifest.Name) / $($manifest.AppId)"
    Write-Host "  版本信息    : $($manifest.VersionName) (versionCode: $($manifest.VersionCode))"
    Write-Host "  Android包名 : $($opts.PackageName)"
    if ($cert) {
        Write-Host "  证书方式    : $($cert.SourceMode)"
        Write-Host "  证书文件    : $($cert.StorePath)"
        Write-Host "  证书别名    : $($cert.Alias)"
        if ($cert.PasswordFile) { Write-Host "  密码文件    : $($cert.PasswordFile)" }
        Write-Host "  证书 SHA1   : $($cert.SignerSha1Colon)"
        Write-Host "  证书 SHA256 : $($cert.SignerSha256Colon)"
        if ($cert.Valid) { Write-Host "  有效期      : $($cert.Valid)" }
    } else {
        Write-Host '  签名方式    : debug 默认调试签名（已清空正式签名环境变量）'
    }
    if ($compilerRoot)            { Write-Host "  无头编译器  : $compilerRoot (node + uni.js)" }
    if ($toolchain.JavaHome)      { Write-Host "  JAVA_HOME   : $($toolchain.JavaHome)" }
    if ($toolchain.AndroidHome)   { Write-Host "  ANDROID_SDK : $($toolchain.AndroidHome)" }
    if ($toolchain.BuildToolsDir) { Write-Host "  Build-Tools : $($toolchain.BuildToolsDir)" }
    if (-not $opts.CertOnly) {
        Write-Host "  离线资源目录: $resourceDir"
        Write-Host "  发布输出目录: $outputDir"
        if ($nativeDir) { Write-Host "  原生工程目录: $nativeDir" }
        else { Write-Host '  原生工程目录: [未检测到，本次仅执行无头转译并导出离线资源]' }
    }
    Write-Host '===================================================================='

    if ($opts.CertOnly) {
        Write-Host ''
        Write-Ok '本地证书准备与校验完成（--cert-only，未执行编译）。'
        exit 0
    }

    if ($opts.DoValidate) { Invoke-AppValidation -AppDir $appDir }

    $runStamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $buildLog = Join-Path $logDir "pack-android-offline-$runStamp.log"
    Write-Utf8NoBom -Path $buildLog -Content "Started: $((Get-Date).ToString('o')) | Env: $($opts.Environment) | App: $($manifest.Name) ($($manifest.AppId)) v$($manifest.VersionName) ($($manifest.VersionCode))`r`n"

    if (-not $opts.SkipExport) {
        Export-OfflineAndroidResources -Compiler $compiler -AppDir $appDir -AppId $manifest.AppId -DistDir $distDir -ResourceDir $resourceDir -BuildLog $buildLog -DoClean:$opts.DoClean
    }
    $exportedManifest = Join-Path $resourceDir "$($manifest.AppId)\www\manifest.json"
    if (-not [IO.File]::Exists($exportedManifest)) {
        throw "未找到有效的本地离线资源：$exportedManifest"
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
    Build-AndVerifyLocalApk -Opts $opts -Manifest $manifest -Toolchain $toolchain -Cert $cert -NativeDir $nativeDir -OutputDirectory $outputDir -BuildLog $buildLog

    Write-Host ''
    Write-Ok "本地离线编译打包全部完成。详细日志：$buildLog"
    exit 0
} catch {
    Write-Host ''
    Write-Err $_.Exception.Message
    exit 1
}
