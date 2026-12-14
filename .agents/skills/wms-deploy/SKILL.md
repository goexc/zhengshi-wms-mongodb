---
name: wms-deploy
description: 正时 WMS 生产部署流程，覆盖 api（Go 二进制）和 web（Vite 静态资源）的编译、上传、切换、重启、验证和回滚。只在用户明确要求部署、发布、上线或回滚到生产服务器时使用，不用于本地运行或测试。
---

# 生产部署（api / web）

> [!CAUTION]
> - 服务器 IP、SSH 密钥路径和部署目录**只保存在本机 `GEMINI.md`**（已被 git 忽略）。执行前先读取它，**不要把这些信息写进任何会提交到 git 的文件**。
> - 只有用户明确要求时才连接生产服务器。**每一步改动服务器的操作**（上传、替换、重启、回滚）在执行前都要列出具体命令，等用户确认后再执行。只读的探查命令也要先告诉用户。
> - 禁止在服务器上执行 `rm -rf` 删除部署目录、改动 `etc/main.yaml`、操作数据库或 Redis 数据，除非用户单独明确要求。

下文用变量代替真实值。执行时从 `GEMINI.md` 读取后在 PowerShell 中赋值：

```powershell
# 本机没有 Windows OpenSSH，使用 Git 自带的 ssh/scp
Set-Alias ssh 'D:\Program Files\Git\usr\bin\ssh.exe'
Set-Alias scp 'D:\Program Files\Git\usr\bin\scp.exe'
$KEY  = '<GEMINI.md 中的 SSH 密钥路径>'   # 路径含中文全角括号，必须加引号
$HOST_ = 'root@<GEMINI.md 中的服务器 IP>'
$API_DIR = '<api 部署目录>'               # /var/www/wmsx
$WEB_DIR = '<web 部署目录>'               # /var/www/wmsx_front
$SVC = 'wmsx'                             # systemd 服务名
$DATE = Get-Date -Format 'yyyyMMdd'       # 同一天多次发布改用 yyyyMMdd-HHmm
$DATE_DASH = Get-Date -Format 'yyyy-MM-dd'
```

## 0. 已核实的生产环境结构

- **SSH**：用户 `root`，使用 Git 自带的 `ssh.exe` / `scp.exe`（加 `-C` 开启压缩可显著加速传输）。
- **api**：systemd 服务名 `wmsx`，`ExecStart=$API_DIR/wmsx -f etc/main.yaml`，监听 `50000` 端口，由 Caddy（`caddy.service`，`/etc/caddy/Caddyfile`）在 `1443` 端口反代并自动管理 HTTPS 证书；日志通过 `journalctl -u wmsx`（反代日志 `journalctl -u caddy`）查看；历史备份命名为 `wmsx-YYYYMMDD`。
- **web**：Caddy 在 `443` 端口直接以 `$WEB_DIR` 为 root（自动 HTTPS 证书，已配置屏蔽敏感后缀 `.key`/`.pem`/`.crt`/`.bak`）。**严禁整体移动或删除 `$WEB_DIR` 目录本身！** 只替换前端构建产物（`index.html`、`assets`、`logo.png`、`logo.svg`）并保留历史备份目录 `old-YYYY-MM-DD/`。
- **反代配置变更（如有）**：修改 `/etc/caddy/Caddyfile` 前先备份，校验并平滑重载：`caddy validate --config /etc/caddy/Caddyfile && systemctl reload caddy`。

## 1. 部署前检查（本地）

```powershell
git status --short          # 确认要发布的改动都已提交，记录 commit
git log -1 --oneline
```
- api：在 `api/` 下执行 `go build ./...` 和 `go test ./...`，必须全部通过。
- web：在 `web/` 下执行 `pnpm test`。`build:prod` 会先自动跑 typecheck。
- 如果新增了接口，提醒用户：上线后要在「接口管理」登记，并在「角色管理」中授权。
- 如果新增了索引，要告诉用户：`NewServiceContext` 启动时会自动建索引，失败会 panic。数据量大的集合建索引可能比较慢，存量数据违反唯一约束时会导致服务启动失败，部署前要先核对数据。

## 2. 编译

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
修改了 `.api` 文件时，编译前要先执行 `goctl api go -api main.api -style goZero -home ./template -dir .`。

## 3. 上传和切换（每一步都要等用户确认）

### api
```powershell
scp -C -i $KEY api/wmsx "${HOST_}:$API_DIR/wmsx.new"
ssh -i $KEY $HOST_ "set -e; cd $API_DIR; cp -p wmsx wmsx-$DATE; chmod +x wmsx.new; mv -f wmsx.new wmsx; systemctl restart $SVC; sleep 2; systemctl status $SVC --no-pager | head -20"
```
- 上传后先核对 `sha256sum`；若当天已有 `wmsx-$DATE`，备份名改加时间后缀，不要覆盖当天更早的备份。
- 只替换二进制文件，**不要覆盖服务器上的 `etc/main.yaml`、`etc/rbac_model.conf` 和证书文件**。如果配置有新增项，把差异列给用户，由用户手动修改。

### web
```powershell
ssh -i $KEY $HOST_ "rm -rf ${WEB_DIR}_new_$DATE"
scp -C -r -i $KEY web/dist "${HOST_}:${WEB_DIR}_new_$DATE"
ssh -i $KEY $HOST_ "set -e; mkdir -p $WEB_DIR/old-$DATE_DASH; mv $WEB_DIR/index.html $WEB_DIR/assets $WEB_DIR/logo.png $WEB_DIR/logo.svg $WEB_DIR/old-$DATE_DASH/; mv ${WEB_DIR}_new_$DATE/index.html ${WEB_DIR}_new_$DATE/assets ${WEB_DIR}_new_$DATE/logo.png ${WEB_DIR}_new_$DATE/logo.svg $WEB_DIR/; rmdir ${WEB_DIR}_new_$DATE"
```
- 同分区 `mv` 毫秒级完成切换，保留 `$WEB_DIR` 目录本身和历史 `old-*` 备份目录（及可能残留的任何敏感/证书文件）不动。若 `web/public` 新增了其他顶层静态文件，切换列表同步加上。

## 4. 发布后验证

```powershell
ssh -i $KEY $HOST_ "journalctl -u $SVC -n 30 --no-pager"   # 确认没有 panic 或建索引失败
curl.exe -s -o NUL -w "web=%{http_code} " https://wmsx.goexc.cn/
curl.exe -s -w "`napi=%{http_code}`n" -X POST https://wmsx.api.goexc.cn:1443/auth/login -H "Content-Type: application/json" -d "{}"
```
然后请用户在浏览器中登录 Web，验证本次改动涉及的页面和流程。

## 5. 回滚

```powershell
# api
ssh -i $KEY $HOST_ "set -e; cd $API_DIR; cp -p wmsx-<DATE> wmsx; systemctl restart $SVC"
# web（只替换静态产物，不动证书和备份目录）
ssh -i $KEY $HOST_ "set -e; mkdir -p $WEB_DIR/failed-$DATE_DASH; mv $WEB_DIR/index.html $WEB_DIR/assets $WEB_DIR/logo.png $WEB_DIR/logo.svg $WEB_DIR/failed-$DATE_DASH/; cp -rp $WEB_DIR/old-<DATE_DASH>/* $WEB_DIR/"
```
- 回滚只恢复程序文件，**不会回滚数据**。如果新版本已经写入了新的数据结构，必须告诉用户需要评估数据兼容性。

## 6. 发布记录

部署完成后，向用户汇报：发布的 commit、服务器上的备份路径（`wmsx-<DATE>` / `old-<DATE_DASH>/`）、验证结果，以及仍需用户手动处理的事项（接口登记、配置变更等）。
