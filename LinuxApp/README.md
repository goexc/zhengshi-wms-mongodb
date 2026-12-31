# 正时 WMS Linux 原生桌面客户端（AlmaLinux 10）

基于 **.NET 10 (LTS) + Avalonia 12 + SkiaSharp + CUPS** 打造的 Linux 原生桌面客户端，直接复用 `WindowsApp/src/ZhengshiWMS.Core`（纯 `net10.0` 业务与契约真源，零重复定义），面向 **AlmaLinux 10 / RHEL 10** 桌面环境。

## 项目分层（`LinuxApp/ZhengshiWMS.Linux.sln`）

| 项目 | 目标框架 | 职责 |
|---|---|---|
| `../WindowsApp/src/ZhengshiWMS.Core` | `net10.0` | API 路由与 DTO、分级超时引擎、幂等防重、高精度金额、菜单/权限、送货单与报表排版模型（**与 Windows 端 100% 共用**） |
| `src/ZhengshiWMS.Linux.Infrastructure` | `net10.0` | XDG 原子存储、`Secret Service / HKDF+AES-256-GCM (0600)` 会话加密、Unix Domain Socket 单实例、脱敏滚动日志、ClosedXML 报表导出、`SkiaSharp` A5R/A5/A4 矢量 PDF & PNG 渲染、`CUPS` 打印驱动、桌面环境/托盘宿主探测 |
| `src/ZhengshiWMS.Linux.App` | `net10.0` | Avalonia 12 原生应用壳层（Wayland/XWayland 双后端）、登录与会话自动恢复、动态权限侧栏、首页工作台，以及与 Windows 端 100% 齐平的全部 25 个业务路由（出入库全闭环与对账报表、往来单位与幂等资金流水、承兑与进销项发票差额对账、物料/报价/计划/素材库、用户/角色/菜单/接口/部门/经营主体/客户端版本管理） |
| `tests/ZhengshiWMS.Linux.Tests` | `net10.0` | xUnit v3 基础设施测试、SkiaSharp A5R/A4 矢量渲染测试、财务闭环与安全删单令牌测试、Avalonia Headless UI 冒烟测试 |

## Wayland 与 XWayland 双后端策略

可通过环境变量 `ZHENGSHI_WMS_BACKEND` 或命令行参数 `--backend` 灵活控制显示后端：

- `auto`（默认）：检测到有效 `WAYLAND_DISPLAY` 时优先启用原生 **Wayland**（`Avalonia.Wayland`）；无 Wayland 套接字时自动回退 **X11 / XWayland**。
- `wayland`：强制使用原生 Wayland。
- `x11`（或 `xwayland`）：强制走 X11 / XWayland（开启 `X11PlatformOptions.EnableIme = true`），作为特定合成器或输入法场景的即时兜底。

## 常用开发与验证命令

在仓库根目录执行：

```powershell
# 1. 编译与单元测试（含 Avalonia Headless UI 冒烟）
dotnet test LinuxApp\ZhengshiWMS.Linux.sln

# 2. 跨平台自包含发布（linux-x64 / linux-arm64）
.\LinuxApp\scripts\publish-linux.ps1 -Rid linux-x64 -Version 1.0.0

# 3. 核验四端契约不受影响
node scripts\verify-contracts.mjs
```

在 AlmaLinux 10 目标机上：

```bash
# 无头自动化体检（验证字体、A5R PDF/PNG、AES-GCM 0600、单实例 Socket、Excel、API /healthz）
./zhengshi-wms --self-test --out-dir /tmp/zhengshi-p0

# 打包原生 RPM（需安装 rpm-build）
bash build-rpm.sh ./publish-linux-x64 ./zhengshi-wms.spec ./zhengshi-wms.desktop ./logo.png 0.1.0 ./rpm-out
```
