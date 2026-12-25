---
name: wms-deploy
description: 正时 WMS 生产部署与发版流程，覆盖 api（Go 二进制、健康探针、索引/目录迁移、Caddy 反代）和 web（TS 7 + Vite 8 静态资源）的编译、上传、切换、重启、验证与回滚，以及 Android/Windows 客户端安装包通过后台版本管理上线的衔接流程。只在用户明确要求部署、发布、上线或回滚到生产环境时使用，不用于本地开发或测试。
---

# 生产部署与客户端发版（api / web / 客户端分发）

> [!CAUTION]
> - 服务器 IP、SSH 密钥路径和部署目录**只保存在本机 `GEMINI.md`**（已被 git 忽略）。执行前先读取它，**严禁把这些信息写进任何会提交到 git 的文件**。
> - 只有用户明确要求时才连接生产服务器。**每一步改动服务器的操作**（上传、替换、重启、回滚、重载 Caddy）执行前都必须列出具体命令，等用户确认后再执行；只读探查命令也先告知用户。
> - 禁止在服务器上执行 `rm -rf` 删除部署目录、改动 `etc/main.yaml`、操作数据库或 Redis 数据，除非用户单独明确要求。

下文用变量代替真实值，执行时从 `GEMINI.md` 读取后在 PowerShell 中赋值：
```powershell
# 本机使用 Git 自带的 ssh/scp
Set-Alias ssh 'D:\Program Files\Git\usr\bin\ssh.exe'
Set-Alias scp 'D:\Program Files\Git\usr\bin\scp.exe'
$KEY       = '<GEMINI.md 中的 SSH 密钥路径>'   # 路径含中文全角括号，必须加引号
$HOST_     = 'root@<GEMINI.md 中的服务器 IP>'
$API_DIR   = '<api 部署目录>'                 # /var/www/wmsx
$WEB_DIR   = '<web 部署目录>'                 # /var/www/wmsx_front
$SVC       = 'wmsx'                           # systemd 服务名
$DATE      = Get-Date -Format 'yyyyMMdd'      # 同日多次发布改用 yyyyMMdd-HHmm
$DATE_DASH = Get-Date -Format 'yyyy-MM-dd'
```

## 0. 已核实的生产环境结构
- **SSH**：用户 `root`，使用 Git 自带 `ssh.exe` / `scp.exe`（加 `-C` 压缩提速）。
- **api**：systemd 服务 `wmsx`（`ExecStart=$API_DIR/wmsx -f etc/main.yaml`，监听 `50000`），由 Caddy v2（`caddy.service`，`/etc/caddy/Caddyfile`）在 `1443` 端口反代 `wmsx.api.goexc.cn:1443` 并自动管理 HTTPS 证书；已配置 `/app/version/upload` 与 `/app/version/download` 专用路由；安装包目录独立在 `/var/www/wmsx_releases/app/...`（由 `etc/main.yaml` 的 `AppRelease.Dir` 指定）；日志查看 `journalctl -u wmsx` / `journalctl -u caddy`；历史二进制备份为 `wmsx-YYYYMMDD`。
- **web**：Caddy 在 `443` 端口直接以 `$WEB_DIR` 为 root（屏蔽 `.key`/`.pem`/`.crt`/`.bak`）。**严禁整体移动或删除 `$WEB_DIR` 目录本身！** 仅替换前端构建产物（`index.html`、`assets`、`logo.png`、`logo.svg`）并保留历史备份目录 `old-YYYY-MM-DD/`。
- **Caddy 配置变更（如有）**：修改 `/etc/caddy/Caddyfile` 前先备份，再校验并重载：`caddy validate --config /etc/caddy/Caddyfile && systemctl reload caddy`。

## 1. 部署前检查（本地）
```powershell
git status --short
git log -1 --oneline
node scripts/verify-contracts.mjs   # 四端跨端契约与后端卫生门禁（必跑）
```
- **api**：在 `api/` 下通过 `go vet -composites=false ./...`、`go build ./...`、`go test -p 2 -count=1 ./...`。若修改了 `.api` 文件，编译前先跑 `goctl api go -api main.api -style goZero -home ./template -dir .`。
- **web**：在 `web/` 下通过 `pnpm run lint`、`pnpm test`、`pnpm run build:prod`（内置 TS 7 `vue-typecheck` + Vite 8 打包）。
- **上线影响提醒**：
  - 新增/修改了 `api` 权限或菜单目录：服务启动会幂等补齐缺失目录、初始化默认经营主体并清理已退役模块残留，不覆盖已有自定义授权；新增普通角色权限仍需在「角色管理」中按需分配。
  - 新增了唯一索引或大表索引：`NewServiceContext` 启动时自动建索引，若存量数据违反唯一约束会导致启动 panic；变更较大时可先用 `./wmsx -f etc/main.yaml -migrate-only` 预检验证。
  - 若 `api/internal/config/config.go` 新增配置项（如 `AppRelease`、`Observability`）：先对比差异列出，请用户确认是否需调整服务器 `etc/main.yaml`（同时确认 `Auth.AccessSecret` 与 `Salt` 非空，满足 `ValidateSecurity()` 启动门禁）。

## 2. 编译（本地）
```powershell
# api：Linux amd64 静态二进制
cd api
$env:CGO_ENABLED='0'; $env:GOOS='linux'; $env:GOARCH='amd64'
go build -o wmsx main.go
Remove-Item Env:CGO_ENABLED, Env:GOOS, Env:GOARCH

# web：生产构建，产物在 web/dist
cd ../web
pnpm install --frozen-lockfile
pnpm run build:prod
```

## 3. 上传与切换（每一步执行前必须等用户确认）
### api
```powershell
scp -C -i $KEY api/wmsx "${HOST_}:$API_DIR/wmsx.new"
ssh -i $KEY $HOST_ "set -e; cd $API_DIR; sha256sum wmsx.new; cp -p wmsx wmsx-$DATE; chmod +x wmsx.new; mv -f wmsx.new wmsx; systemctl restart $SVC; sleep 2; systemctl status $SVC --no-pager | head -20"
```
- 上传后先核对本地与远端 `sha256sum`；当天已有 `wmsx-$DATE` 时改用 `yyyyMMdd-HHmm` 后缀，不覆盖更早备份。
- **绝不覆盖**服务器上的 `etc/main.yaml`、`etc/rbac_model.conf`、证书文件或 `/var/www/wmsx_releases/` 下的客户端安装包。

### web
```powershell
ssh -i $KEY $HOST_ "rm -rf ${WEB_DIR}_new_$DATE"
scp -C -r -i $KEY web/dist "${HOST_}:${WEB_DIR}_new_$DATE"
ssh -i $KEY $HOST_ "set -e; mkdir -p $WEB_DIR/old-$DATE_DASH; mv $WEB_DIR/index.html $WEB_DIR/assets $WEB_DIR/logo.png $WEB_DIR/logo.svg $WEB_DIR/old-$DATE_DASH/; mv ${WEB_DIR}_new_$DATE/index.html ${WEB_DIR}_new_$DATE/assets ${WEB_DIR}_new_$DATE/logo.png ${WEB_DIR}_new_$DATE/logo.svg $WEB_DIR/; rmdir ${WEB_DIR}_new_$DATE"
```
- 同分区 `mv` 毫秒切换，保留 `$WEB_DIR` 本身与历史 `old-*` 备份不动。若 `web/public/` 新增其他顶层静态文件，切换列表同步补齐。

## 4. 发布后验证
```powershell
ssh -i $KEY $HOST_ "journalctl -u $SVC -n 30 --no-pager"   # 确认无 panic、无 ValidateSecurity/建索引失败
curl.exe -s -w " healthz=%{http_code}`n" https://wmsx.api.goexc.cn:1443/healthz
curl.exe -s -w " readyz=%{http_code}`n"  https://wmsx.api.goexc.cn:1443/readyz    # 探活 MongoDB Primary + Redis
curl.exe -s -o NUL -w "web=%{http_code}`n" https://wmsx.goexc.cn/
```
然后请用户在浏览器中登录 Web（若涉及菜单/权限变更，提醒刷新页面或重登）验证本次改动的核心流程。

## 5. 客户端版本发布衔接（Android APK / Windows 安装包）
移动端与桌面端安装包**不通过 SSH 手工上传**，统一走后台版本管理流：
1. **本地打包**：
   - Android：按 `uniappx-mobile-dev` 升级 `App/manifest.json` + `App/package.json`，运行 `pack-android.bat` 产出同签名 APK 与清单 `.json`。
   - Windows：按 `windows-wpf-dev` 同步 7 处版本号，运行 `.\WindowsApp\scripts\verify-release.ps1 -PackageInstaller` 产出 `ZhengshiWMS-Setup-<arch>-<ver>.exe` 与 `SHA256SUMS`。
2. **后台上传与上线**：登录 Web「移动端版本管理」（`/acl/app_version`）→ 选择平台（`android` 或 `windows`）→ 上传安装包（`POST /app/version/upload`，后端自动验魔数/包名/版本号并计算 SHA-256 写入 `AppRelease.Dir`）→ 核对版本号与更新日志、配置可选/强制更新 → 切换状态为 `published`。
3. **应急止血**：发现客户端严重故障时，在后台一键切为 `disabled` 即可停止新端检出更新。

## 6. 回滚
```powershell
# api
ssh -i $KEY $HOST_ "set -e; cd $API_DIR; cp -p wmsx-<DATE> wmsx; systemctl restart $SVC"
# web（仅替换静态产物，不动目录本身与历史备份）
ssh -i $KEY $HOST_ "set -e; mkdir -p $WEB_DIR/failed-$DATE_DASH; mv $WEB_DIR/index.html $WEB_DIR/assets $WEB_DIR/logo.png $WEB_DIR/logo.svg $WEB_DIR/failed-$DATE_DASH/; cp -rp $WEB_DIR/old-<DATE_DASH>/* $WEB_DIR/"
```
- 回滚仅恢复程序文件，**不回滚 MongoDB 数据**；若新版本已写入新字段/新集合结构，必须先提醒用户评估数据兼容性。

## 7. 发布汇报
部署完成后向用户汇总：发布的 commit、服务器备份路径（`wmsx-<DATE>` / `old-<DATE_DASH>/`）、`/healthz` & `/readyz` 与 Web 验证结果，以及需用户手动跟进的事项（角色授权、配置变更或客户端发版）。
