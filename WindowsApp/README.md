# 正时 WMS Windows 原生客户端（v3.0.0）

基于 **.NET 10 (LTS) + WPF + WPF-UI + CommunityToolkit.Mvvm** 打造的 Windows 原生桌面客户端，直连正时 WMS 线上 API（`https://wmsx.api.goexc.cn:1443`，支持 `ZHENGSHI_WMS_API_BASE_URL` 覆盖）。

> 旧版 Go + `lxn/walk` v2.2.0 已完整归档至 Git 标签 `windowsapp-v2-walk-final`。

## 首期已实现范围

- **账号认证与会话安全**
  - 线上账号登录、记住手机号（绝不保存明文密码）、密码可见切换、线上环境醒目标识
  - Windows DPAPI（`CurrentUser`）加密保持登录（`%APPDATA%\ZhengshiWMS\session.dat`），带原子写入与 `.bak` 损坏自愈
  - 启动在线复核身份与权限菜单；HTTP/业务 `401` 自动清会话返回登录窗口
  - 安全退出（调用 `POST /auth/logout` 吊销服务端令牌，并强制清理本地缓存无缝切回登录页）
  - 单实例保护（`Local\ZhengshiWMS.WindowsApp`）与重复启动自动唤醒前置主窗口
  - **任务栏系统托盘常驻**：点击主窗口右上角「×」收起到右下角托盘继续运行（首次收起弹温和气泡提示）；左键单击或双击托盘图标均可随时打开；右键菜单提供「打开主界面」「极速开单」「极速签收」「退出登录」「彻底退出程序」，退出或系统关机时彻底清理托盘图标不留残影
  - 本地脱敏滚动日志（5 MB × 3）与全局未处理异常捕获
- **发货单工作台**
  - 支持 USB HID 扫码枪直接扫描 A5 送货单二维码回车精准查单
  - 支持待签收（已出库）/ 待财务核价 / 已签收 / 全部队列切换、客户/类型/型号/日期筛选、10/20/50 分页与主从表明细联动
  - 权限驱动展示价格列与操作入口
- **发货单 · 极速开单（`POST /outbound/dispatch` & `PATCH /outbound/dispatch`）**
  - 无单价、不扣库存不记应收，保存直达【待签收（已出库）】，未签收前随时可修改
  - 客户名称/编码模糊搜索、客户历史常购物料一键点选（`GET /outbound/customer-materials`）、复制历史单据、全库物料分页多选
  - `DataGrid` 行内直接编辑发货数量，实时汇总
  - **A5 激光带二维码送货单 1:1 预览与直打**：Win32 `winspool.drv` `DEVMODE` 纸型精准匹配（优先命中小米 K200 `A5R 210×148mm` 横放直出，支持 A5 竖放横打自动 90° 旋转兜底、A5 纵向、A4 一页两联、1/2/3 联及记住打印机偏好），以及独立单号二维码弹窗
- **发货单 · 确认签收与极速签收闭环**
  - **确认签收（`PATCH /outbound/receipt`）**：针对待签收送货单，行内核对实交数量与原单差异、现场增删料、勾选纸单涂改标记、多选/拖拽上传回单照片（`POST /images`, `scope=outbound_receipt`）、`revision_no` 乐观锁提交并流转财务待核价
  - **极速签收（`POST /outbound/fast_departure`）**：过渡期手写纸单一步补录（含客户默认含税/未税联动、批量拉取最新参考价 `POST /material/price/latest`、历史价格弹窗、简化与高级作业日期链校验、回单照片上传、`decimal` 精确汇总、提交前二次确认、绝不自动重试 + 异常按单号回读复核 + 防重提交锁定）

## 开发与验证

```powershell
# 编译与单元测试（包含 api/main.api 路由契约、DPAPI、A5R 打印与防重回读测试）
dotnet test WindowsApp\ZhengshiWMS.sln

# 全四端契约校检
node scripts\verify-contracts.mjs

# 一键发布验证（默认 amd64，可加 -PackageInstaller 生成 Inno Setup 6 安装包）
.\WindowsApp\scripts\verify-release.ps1 -PackageInstaller
```

## 打包与安装

- 构建脚本输出自包含（Self-Contained）64 位客户端（`amd64` / `arm64`），目标仓库电脑无需预装 .NET Runtime。
- Inno Setup 6 安装包沿用既有 `AppId={{D67042A1-E59C-4EE2-95C4-42A5074B1D67}}`，以当前用户低权限（`PrivilegesRequired=lowest`）安装到 `%LOCALAPPDATA%\Programs\ZhengshiWMS`，支持无管理员权限原位升级并保留用户配置。
