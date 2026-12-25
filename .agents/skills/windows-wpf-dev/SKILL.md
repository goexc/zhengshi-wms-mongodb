---
name: windows-wpf-dev
description: 正时 WMS Windows 原生桌面端（WindowsApp/，.NET 10 + WPF + WPF-UI + CommunityToolkit.Mvvm + ClosedXML + Win32 原生打印）的四项目分层架构、非模态托盘与 DPAPI 会话安全、ApiRoutes 路由契约与防重回读、菜单权限与公共底座、A5R/A4 原生打印与扫码、xUnit STA 单元测试、7 处版本号同步与 Inno Setup 6 打包流程。在 WindowsApp/ 中开发新模块、修改视图/ViewModel/契约/打印/导出、排查桌面端缺陷、升级版本或打包安装包时使用。不适用于 api/、web/ 或 App/。
---

# Windows 桌面客户端开发（WindowsApp/）

基于 **.NET 10 (LTS) + WPF + WPF-UI 4.3 + CommunityToolkit.Mvvm 8.4**（旧版 Go + `lxn/walk` 已归档至 tag `windowsapp-v2-walk-final`）。常用构建测试命令在仓库根目录执行。

## 1. 解决方案与四项目分层（`WindowsApp/ZhengshiWMS.sln`）
公共属性见 `WindowsApp/Directory.Build.props`（`Nullable=enable`、`ImplicitUsings=enable`、`LangVersion=latest`、`Deterministic=true`）。

| 项目 | 目标框架 & 依赖约束 | 职责边界 |
|---|---|---|
| `src/ZhengshiWMS.Core` | `net10.0`（**纯托管、零 Windows 依赖、零第三方 NuGet**） | `Api/ApiRoutes.cs`、`WmsHttpTransport`、`WmsApiClient`、`Contracts/*.cs`、纯业务规则（菜单/权限/金额精度/幂等防重/工作流/打印规划/报表构建） |
| `src/ZhengshiWMS.Infrastructure` | `net10.0-windows`（WPF + WinForms + Unsafe、`ClosedXML`、`QRCoder`） | Win32 `winspool.drv`/GDI 打印渲染、DPAPI 存储、`AtomicFileStore`、ClosedXML 导出、`TrayIconService`、`SingleInstanceGuard`、脱敏日志、附件预览缓存、`AppUpdateService` |
| `src/ZhengshiWMS.App` | `WinExe` `net10.0-windows`（`WPF-UI`、`CommunityToolkit.Mvvm`、`DI/Http`） | `App.xaml.cs` 启动与 DI、壳层与导航、双密度样式、复用控件、ViewModels 与 Views |
| `tests/ZhengshiWMS.Tests` | `net10.0-windows`（`xUnit 2.9` + `WpfStaFixture`） | 后端 `.api` 契约校验、DPAPI、打印、防重回读、Phase 1/2 业务与全量 WPF STA 冒烟 |

- **垂直模块约定**：`Core` 严禁引入 WPF/Win32/第三方包以保持纯逻辑可测；`App` 新增业务模块统一放在 **`src/ZhengshiWMS.App/Modules/<Domain>/`**（如 `Modules/Home/`、`Modules/Outbound/`、`Modules/Finance/`、`Modules/Common/`），不再向旧 `Views/`、`ViewModels/` 平铺堆积。

## 2. 启动壳层、托盘、单实例与持久化红线
- **显式退出与非模态主窗（核心避坑）**：`App.xaml` 设 `ShutdownMode="OnExplicitShutdown"`；`App.xaml.cs` 中 `MainWindow` **必须使用非模态 `Show()` + `await closedTcs.Task`，严禁使用 `ShowDialog()`**（否则点击「×」收起到托盘触发 `Hide()` 会立刻结束 `ShowDialog()` 导致进程退出）。
- **单实例与托盘**：`SingleInstanceGuard` 通过 Mutex `Local\ZhengshiWMS.WindowsApp` + 命名管道 `ZhengshiWMS.WindowsApp.Activate` 唤醒前置窗口；`TrayIconService` 须保证 Tooltip ≤ 63 字符，真实退出或 `SessionEnding` 关机时必须先 `Visible = false` 再 `Dispose()` 防幽灵图标。
- **DI 与 HttpClient**：`App.xaml.cs` 手动装配 `ServiceProvider`；单例 `HttpClient` 配 `SocketsHttpHandler` 且 `Timeout = Timeout.InfiniteTimeSpan`（超时全权交由 `WmsHttpTransport` 分级控制）；`WmsApiClient` 同时实现 `IWmsApiClient` 与 `IAuthApiClient`/`IMasterDataApiClient`/`IOutboundApiClient`/`IMediaApiClient`。
- **加密与原子存储**：
  - 会话：`DpapiSessionStore` 用 Windows DPAPI（`CurrentUser`）加密存 `%APPDATA%\ZhengshiWMS\session.dat`；
  - 配置：`JsonAppConfigStore` 存 `%APPDATA%\ZhengshiWMS\windowsapp.json`（只记手机号，**绝不保存明文密码**）；
  - 两者均经 `AtomicFileStore`（先 `.bak` 备份 → 写随机 `.tmp` + `Flush(true)` → `File.Move` 覆盖，读损坏自动从 `.bak` 恢复）。
- **异常与脱敏日志**：三层全局异常捕获 + `RedactedFileLogger`（`%LOCALAPPDATA%\ZhengshiWMS\logs\windowsapp.log`，5 MB × 3 轮转），严禁打印密码、Token 或敏感响应体。

## 3. API 契约、通信与财务防重规范
- **静态路由真源（`Core/Api/ApiRoutes.cs`）**：所有接口路径必须登记到 `ApiRoutes.RegisteredRoutes`（受 `ContractRegistryTests` 和根目录 `scripts/verify-contracts.mjs` 双重校验，必须与 `api/main.api` 完全一致）。
- **传输引擎（`Core/Api/WmsHttpTransport.cs`）**：
  - 分级超时：`Read 25s`、`Write 35s`、`Report 60s`、`Upload 90s`、`Recount 120s`、`Download 60s`（大文件 5min）、`Logout 2s`；响应上限 JSON 4MB / 附件 25MB。
  - **认证头**：直接写原始 JWT（`Authorization: <token>`，**不带 `Bearer ` 前缀**）；HTTP 401 或业务 `code == 401`（非登录接口）触发 `UnauthorizedDetected`，经 `Interlocked.Exchange` 去重清理并切回登录窗。
  - 环境变量覆盖：`ZHENGSHI_WMS_API_BASE_URL`（默认 `https://wmsx.api.goexc.cn:1443`）、`ZHENGSHI_WMS_IMAGE_BASE_URL`（默认 `https://wms.file.goexc.cn/images/`）。
- **DTO 与序列化（`Core/Contracts/*.cs`）**：
  - 统一使用 `System.Text.Json`，所有属性必须显式标注 **`[JsonPropertyName("snake_case")]` 且紧贴属性声明行**（`scripts/verify-contracts.mjs` 静态正则解析该格式比对后端 `.api` 字段与类型）。
  - 可选请求属性加 `[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]`。
  - **精度与日期**：金额/单价/数量/重量一律用 **`decimal`**（禁止 `double`/`float`）；自然日参数严格按 `YYYY-MM-DD`（`BeijingTime.TryParseDate` + `CultureInfo.InvariantCulture`），时间戳用 `long` 秒；统一固定北京时间（`BeijingTime`）。
- **防重与不确定异常处理**：
  - 写操作接入 `IdempotentWriteCoordinator`：网络超时/5xx 绝不自动重试，保留原 `idempotency_key` 进入 `UncertainLocked`；400/409 业务拒绝才重置。
  - `OutboundWorkflowService.SubmitFastDepartureWithVerificationAsync`：绝不自动重试，提交后或遇不确定异常强制按单号在线回读复核，未确认则锁定表单防重复记应收。
  - 签收/核价/退回/修正必传 `revision_no`；删单 `preview_token` 遇 409 或网络异常必须强制清空禁止复用。
  - 开单/签收新增物料行数量不默认填 `1`，提交前显式校验空数量。

## 4. 菜单权限、公共底座、UI 样式与 MVVM 导航
- **动态菜单与 RBAC**：`MenuNormalizer` 与 Web `web/src/utils/menu.ts` 1:1 对齐（过滤退役菜单、排序、`/finance` 紧跟 `/business_partner`、单可见子项提升、`/home` 置顶）；未实现路由映射到 `ModuleComingSoonViewModel`。`PermissionChecker` 严格控制价格列与核价/调价入口，禁止过度放权兜底。
- **公共底座与控件**：
  - 业务底座：`MoneyPrecision`（`MidpointRounding.AwayFromZero` / 整数分 / 人民币大写）、`OutboundDomainHelper`（参考价优先级与 ≥20% 偏离 / 5 倍均量告警）、`TreeTableAdapter`、`ClosedXmlReportExporter`（无 Office `.xlsx` + UTF-8 BOM CSV）。
  - 可复用控件（`App/Controls/`）：`PaginationBar`、`FilterPanel`、`ImageZoomViewer`（0.5×–3.0× 缩放/拖拽/90°旋转/24 图 LRU 缓存）、`AttachmentManagerControl`（拖拽上传、安全后缀白名单打开、退出自动清理临时预览目录）。
- **双密度样式与 MVVM**：
  - 样式：`Styles/AppTheme.xaml`（清风适老，松石青 `#0F766E`）+ `Styles/DenseWorkspace.xaml`（财务/报表紧凑宽表，`DataGrid` 开启虚拟化与 `Recycling`）。
  - MVVM：`partial class XxxViewModel : ObservableObject`，使用 `[ObservableProperty]` / `[RelayCommand]`；通过 `MainWindow.xaml` `DataTemplate` 映射 View，弹窗统一走 `IDialogService`（便于单测替换）。
  - 导航（`NavigationService`）：区分 `PageCachePolicy.KeepAlive`（草稿保活）与 `DisposeOnLeave`（报表释放），按需实现 `INavigationAware`、`INavigationGuard`（未保存拦截）、`IRefreshablePage`（`F5` 刷新）；全局快捷键含 `F5`、`Ctrl+K`/`H`/`1`/`2`/`3`。

## 5. 原生桌面特色能力
- **Win32 原生打印**：`Win32PrinterDriver`（P/Invoke `winspool.drv` + `gdi32.dll` 构造 `DEVMODEW`）+ `DeliveryGdiPrintEngine`（4 种预设含小米 K200 `A5R 210×148mm` 横放直出与 90° 旋转兜底、A4 双联、经营主体抬头、`QRCoder` ECC-H 二维码）+ `ReportA4LandscapePrintEngine`（A4 横向多页与跨页 `RowSpan` 续画），两者均提供 1:1 预览位图与直打。
- **USB HID 扫码枪**：`OutboundListView` 的 `ScanInputBox` 监听回车触发 `ScanLookupCommand`（自动切「全部」队列精准查单并全选输入便于连扫）。
- **自检更新**：`AppUpdateService` 调用 `GET /app/version/check`（`platform=windows`、`app_id=zhengshi-wms-windows`），下载到 `%TEMP%\ZhengshiWMS\updates`（上限 300MB），**强制校验 SHA-256** 后拉起安装包。

## 6. 测试、版本号同步与打包发版
### 6.1 单元测试与契约校验（改完必跑）
```powershell
dotnet test WindowsApp\ZhengshiWMS.sln --verbosity minimal
node scripts/verify-contracts.mjs
```
- **WPF UI 测试红线**：涉及 WPF 控件/窗口的测试必须标记 `[Collection(WpfStaCollection.Name)]` 并通过 `WpfStaFixture.Run(...)` 运行（仅加载资源字典，不走 `App.OnStartup`，避免与本机托盘真实客户端发生 Mutex 冲突）。设置 `WMS_CAPTURE_UI_DIR` 可无头导出 PNG 截图巡检。

### 6.2 版本号同步清单（每次发版必同步，缺一不可）
按 `AGENTS.md` 语义化策略更新，整型 `VersionCode = MAJOR*10000 + MINOR*100 + PATCH`（如 `3.2.0 → 30200`），同步 **7 处代码 + 1 处文档**：
1. `WindowsApp/Directory.Build.props`（`Version`、`AssemblyVersion`、`FileVersion`）
2. `WindowsApp/build/windowsapp.manifest`（`assemblyIdentity version="X.Y.Z.0"`）
3. `WindowsApp/build/installer.iss`（`#define MyAppVersion "X.Y.Z"`）
4. `WindowsApp/src/ZhengshiWMS.Core/Configuration/ClientConstants.cs`（`AppVersion`、`VersionCode`）
5. `WindowsApp/scripts/build.ps1`（默认 `$Version`）
6. `WindowsApp/scripts/package.ps1`（默认 `$Version`）
7. `WindowsApp/scripts/verify-release.ps1`（默认 `$Version`）
8. 文档同步：`WindowsApp/README.md`

### 6.3 一键发布验证与 Inno Setup 6 打包
```powershell
# 编译 Release + 单元测试 + 四端契约校检 + 自包含发布 + Inno Setup 6 安装包
.\WindowsApp\scripts\verify-release.ps1 -PackageInstaller
```
- 产出位于 `WindowsApp/dist/`（自包含 `publish-<arch>` + `ZhengshiWMS-Setup-<arch>-<ver>.exe` + `SHA256SUMS-*.txt`），目标机器无需预装 .NET Runtime；安装包沿用固定 `AppId` 与 `PrivilegesRequired=lowest` 无管理员原位升级，自动清理旧 Go 版残留。
- 如需线上分发更新：将打包好的 `Setup` 安装包上传至 Web 管理后台「移动端版本管理」（`/acl/app_version`，平台选择 `windows`）并发布。
