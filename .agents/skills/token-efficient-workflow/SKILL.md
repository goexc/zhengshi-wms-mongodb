---
name: token-efficient-workflow
description: 本项目的省 Token 工作法与跨端质量门禁导航，包括四端（api/web/App/WindowsApp）精准定位代码、排除生成/构建目录、读取大文件、裁剪 PowerShell 构建测试输出、处理中文乱码、子代理分工与外部工具/全局 Skill 协作优先级。在本仓库中做任何探索、排查、修改或运行构建测试之前使用，尤其是需要搜索代码或执行 go test、pnpm build、dotnet test、git diff 等长输出命令时。
---

# 省 Token 工作法（正时 WMS）

## 1. 先查知识，再读代码
按以下顺序获取信息，前一步能回答的问题就不要往下走：
1. `AGENTS.md`（自动加载，含 Go 规范与客户端版本策略）和本机 `GEMINI.md`（生产环境配置，未入库）
2. 项目 Skill（`.agents/skills/`）：
   - `wms-domain`（业务领域、状态机、单据轻锁、经营主体、集合与索引）
   - `gozero-api-dev`（`api/` Go + go-zero 后端）
   - `web-crud-page`（`web/` Vue 3.5 + Element Plus + TS 7 管理后台）
   - `uniappx-mobile-dev`（`App/` uni-app x 移动端 + `android/` 离线打包）
   - `windows-wpf-dev`（`WindowsApp/` .NET 10 + WPF 桌面端）
   - `wms-deploy`（生产部署、回滚与客户端发版）
3. 核心文档：`api/README.md`、`api/CUSTOMER_DOCUMENTS.md`、`WindowsApp/README.md`、`doc/`
4. 最后才搜索和阅读源码

## 2. 精确定位，不要整片阅读
- **以下目录/文件永远不要搜索或整读**：
  - 依赖与缓存：`node_modules`、`.git`、`.gradle`、`.vs`、`TestResults`
  - 构建产物：`dist`、`api/wmsx`（二进制）、`WindowsApp/**/bin`、`WindowsApp/**/obj`、`WindowsApp/dist`、`android/uniappxnativepackage/**/build`
  - 移动端生成/三方目录：`App/unpackage`、`App/uni_modules`（仅排查 Cool UI 补丁时定向读）、`App/.cool/icons`、`App/.cool/data`、`App/.cool/ctx`、`android/SDK/libs`、`android/uniappxnativepackage/uniappx/src/main/{java,assets/apps}`
  - 巨型静态资产：`web/src/assets/icons/ranking-icon.ts`（82 KB）、`web/src/assets/images/{team.svg,work.svg}`（100–200 KB）
- **生成文件不要整读**：`api/internal/types/types.go`（约 2100 行）和 `api/internal/handler/routes.go`（约 1150 行）。应直接看源头 `api/apis/<模块>.api` 和 `api/main.api`，或按符号名定点查询：
  ```powershell
  Select-String -Encoding UTF8 -Path api\internal\types\types.go -Pattern '^type OutboundFinanceApproveRequest' -Context 0,20
  ```
- 查路由直接搜 `api/main.api` 的 `prefix: <模块>`，或对照 `scripts/verify-contracts.mjs`。
- **已知大文件先 `Select-String` 拿行号，再 `read_file(StartLine, EndLine)` 分段读**：
  - `api/`：`finance/invoice/reconciliationLogic.go`（~706 行）、`inbound/receipt/mutation.go`（~698 行）、`internal/svc/outbound_catalog.go`（~696 行）、`internal/svc/serviceContext.go`（~590 行）、`customer/recountLogic.go`（~573 行）、`outbound/correctLogic.go`（~511 行）、`outbound/fastDepartureLogic.go`（~505 行）
  - `web/`：`inbound/report/index.vue`（~1780 行）、`inbound/receipt/index.vue`（~1390 行）、`outbound/report/index.vue`（~1386 行）、`inbound/receipt/components/FastInbound.vue`（~1369 行）、`outbound/receipt/index.vue`（~1361 行）、`home/index.vue`（~1207 行）、`QuickInbound.vue`（~1180 行）、`FastOutbound.vue`（~1171 行）、`Dispatch.vue`（~1013 行）、`styles/voucher.scss`（~897 行）、`DeliveryPrint.vue`（~877 行）
  - `App/`：`pack-android.ps1`（~2318 行）、`pages/outbound/detail.uvue`（~1101 行）、`components/wms/OutboundOrderPanel.uvue`（~924 行）、`pages/outbound/receipt.uvue`（~878 行）、`pages/material/quote.uvue`（~771 行）、`services/update.ts`（~755 行）
  - `WindowsApp/`：`FastReceiptViewModel.cs`（~1028 行）、`FastDispatchViewModel.cs`（~974 行）、`DeliveryGdiPrintEngine.cs`（~783 行）、`OutboundListViewModel.cs`（~777 行）、`OutboundFinanceApproveViewModel.cs`（~732 行）、`OutboundContracts.cs`（~729 行）、`ReportA4LandscapePrintEngine.cs`（~648 行）
- 同一个文件不重复读取，直接引用已读内容。

## 3. 四端与跨端校验命令（PowerShell 输出裁剪）
Windows PowerShell 5.1 不支持 `&&`/`||`，用 `;` 连接并检查 `$LASTEXITCODE`。
```powershell
# 1) Go 后端（api/）
go build ./... 2>&1 | Select-Object -First 30
go test ./... -count=1 2>&1 | Select-String -Pattern '^(FAIL|--- FAIL|panic:|ok\s)' | Select-Object -First 60
go test ./internal/logic/outbound -run '^TestXxx$' -count=1

# 2) Web 管理后台（web/）
pnpm test 2>&1 | Select-Object -Last 40
pnpm run typecheck 2>&1 | Select-Object -First 40
pnpm run build:prod 2>&1 | Select-Object -Last 40

# 3) 移动端 App（App/）
pnpm run validate:uts; if ($LASTEXITCODE -eq 0) { pnpm run validate:sfc }; if ($LASTEXITCODE -eq 0) { pnpm run validate:integration }; if ($LASTEXITCODE -eq 0) { pnpm test 2>&1 | Select-Object -Last 35 }

# 4) Windows 桌面端（仓库根目录）
dotnet test WindowsApp\ZhengshiWMS.sln --verbosity minimal 2>&1 | Select-Object -Last 40

# 5) 四端契约与卫生门禁（仓库根目录，改接口/DTO/枚举必跑）
node scripts/verify-contracts.mjs

# 6) Git & 排除依赖目录列文件
git status --short; git diff --stat; git diff -- <path>
Get-ChildItem -Recurse -File | Where-Object { $_.FullName -notmatch 'node_modules|\\dist\\|\\bin\\|\\obj\\|unpackage|uni_modules|\\.git\\|android\\SDK' }
```

## 4. 中文乱码处理
仓库源码均为 UTF-8，PowerShell 5.1 默认按系统代码页读取易出现乱码并大幅增加 Token 消耗：
- 读文件**优先用 `read_file` 工具**。
- 必须在命令行读取或检索中文时，显式加 `-Encoding UTF8`（`Get-Content -Encoding UTF8` / `Select-String -Encoding UTF8`）。

## 5. 任务分工与上下文控制
- 跨 3 个以上模块调研或需读取十余个文件时，派 `research` 子代理，并要求**只返回结构化结论与 `file:line` 引用**；多个独立方向并行派发。
- 定点查找直接自己完成，不为简单查找启子代理。
- 阶段性任务完成、对话较长时，建议用户使用 `/compact`。

## 6. 输出精简约定
- 回复只给结论、改动点与待确认事项，不复述需求，不大段贴未修改代码。
- 改代码用局部编辑，不整文件重写。
- 长篇分析报告写入 artifact，聊天正文只放链接与摘要。

## 7. 外部工具与全局 Skill 协作优先级
项目内 `.agents/skills/` 的优先级高于一切全局 Skill；与本项目约定冲突时，**一律以项目 Skill 为准**。

| 工具 / Skill | 位置与状态 | 本项目用法 |
|---|---|---|
| **Serena**（MCP `serena`） | 全局已注册；项目配置 `.serena/project.yml`（当前配置 Go + Vue + C#） | 探索 Go/Vue/C# 代码时优先用 `get_symbols_overview` → `find_symbol` / `find_referencing_symbols`，再按需读行段 |
| **Context7**（MCP `context7`） | 插件已启用 | 查询 Vue 3.5、Vite 8、Pinia 4、Element Plus、.NET 10 / WPF-UI、uni-app x、go-zero 等较新版本 API 文档 |
| **zero-skills** | 全局 `~/.gemini/config/skills/zero-skills` | 仅作 go-zero 通用参考；冲突时以 `gozero-api-dev` 为准（本项目不用 goctl model、不拆 RPC、用自定义模板） |
| **uniapp-x** | 全局 `~/.agents/skills/uniapp-x` | 仅作 uni-app x/UTS 通用语法参考；冲突时以 `uniappx-mobile-dev` 为准（本项目用 Cool Unix、特定校验脚本与离线打包流） |
| **ui-ux-pro-max / frontend-design** | 全局 `~/.agents/skills/` | 设计新界面时参考；在 `web/` 中须严格服从「正时账簿」设计令牌，在 `App/` 中服从「青岚山谷」规范，在 `WindowsApp/` 中服从「清风适老/紧凑双密度」规范 |
| **mongodb-*** | 插件 `mongodb-atlas` | 排查 MongoDB 聚合查询、索引优化、Schema 设计时参考 |
| **RTK OSS** | `~/agent-tools/bin/rtk.exe`（未入 PATH、未启 hook） | 可手动加前缀压缩命令输出；未加前缀时按第 3 节 PowerShell 裁剪写法 |
| **mcp-zero** | `~/agent-tools/bin/mcp-zero.exe`（**未注册**） | 不支持 `-home ./template`，会绕开本项目自定义模板，**禁止用于生成 `api/` 代码** |
