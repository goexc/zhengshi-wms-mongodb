---
name: token-efficient-workflow
description: 本项目的省 Token 工作法，包括如何定位代码、读取大文件、裁剪命令输出、处理 PowerShell 中文乱码、何时使用子代理和压缩上下文。在本仓库中做任何探索、排查、修改或运行构建测试之前使用，尤其是任务需要搜索代码或执行 go test、pnpm build、git diff 等输出很长的命令时。
---

# 省 Token 工作法（正时 WMS）

## 1. 先查知识，再读代码
按以下顺序获取信息，前一步能回答的问题就不要往下走：
1. `AGENTS.md`（自动加载）和本机 `GEMINI.md`
2. 项目 skill：`wms-domain`（业务规则、集合、状态机）、`gozero-api-dev`（后端约定）、`web-crud-page`（前端约定）、`wms-deploy`（部署）
3. 文档：`api/README.md`、`api/CUSTOMER_DOCUMENTS.md`
4. 最后才去搜索和阅读源码

## 2. 精确定位，不要整片阅读
- **以下目录永远不要搜索或读取**：`node_modules`、`dist`、`unpackage`、`uni_modules`、`App/.cool`、`WindowsApp/.gotmp`、`WindowsApp/dist`、`.git`、`api/wmsx`（二进制）、`web/src/assets/json/china.json`。
- **生成文件不要整个读**：`api/internal/types/types.go`（约 1600 行）和 `api/internal/handler/routes.go`（约 1000 行）。应该去看源头 `api/apis/<模块>.api` 和 `api/main.api`，或者按名字定位：
  ```powershell
  Select-String -Path api\internal\types\types.go -Pattern '^type OutboundOrderConfirmRequest' -Context 0,15
  ```
- 查路由不要读 routes.go，直接在 `api/main.api` 中搜索 `prefix: <模块>`。
- 大文件先 `Select-String` 拿到行号，再用 `read_file` 的 `StartLine/EndLine` 只读需要的那一段。已知的大文件：`material/quote/logic.go`（1000 行）、`outbound/fastDepartureLogic.go`、`customer/recountLogic.go`、`web/src/views/material/quote/components/MaterialQuoteDialog.vue`、`WindowsApp/internal/ui/mainwindow.go`。
- 同一个文件不要重复读，前面已经读过的内容直接引用。

## 3. 命令输出要裁剪（PowerShell）
```powershell
# Go 编译：只看前 30 行错误
go build ./... 2>&1 | Select-Object -First 30
# Go 测试：只看失败和 panic，最后打印一行汇总
go test ./... 2>&1 | Select-String -Pattern '^(FAIL|--- FAIL|panic:|ok\s)' | Select-Object -First 60
# 单个包或单个用例
go test ./internal/logic/outbound -run '^TestXxx$' -count=1
# 前端构建：只看结尾部分
pnpm run build:prod 2>&1 | Select-Object -Last 40
# git：先看统计，再按需看单个文件
git status --short; git diff --stat; git diff -- <path>
# 列目录时排除依赖目录
Get-ChildItem -Recurse -File | ? { $_.FullName -notmatch 'node_modules|\\dist\\|unpackage|uni_modules|\\.git\\' }
```

## 4. 中文乱码
仓库中的源码是 UTF-8 编码，PowerShell 默认按系统代码页读取，输出会变成乱码（例如"鍟嗗煄"），而且越乱越费 Token。因此：
- 读文件**优先用 `read_file` 工具**。
- 必须在命令行读取时，加上 `Get-Content -Encoding UTF8` / `Select-String -Encoding UTF8`。

## 5. 任务分工
- 需要跨 3 个以上模块调研，或者要读几十个文件时，交给 `research` 子代理，并要求它**只返回结论和 file:line 引用**；多个互相独立的方向可以并行派出。
- 简单的定点查找自己做，不要为此派子代理。
- 对话较长、阶段性任务已经完成时，建议用户使用 `/compact` 压缩上下文。

## 6. 输出要精简
- 回复只说结论、改动点和需要用户决定的事项。不要复述用户的需求，也不要大段贴出未修改的代码。
- 修改代码时只编辑需要改的片段，不要重写整个文件。
- 长篇分析报告写进 artifact，回复中只给出链接和要点。

## 7. 本机已安装的外部工具
| 工具 | 状态 | 用法 |
|---|---|---|
| **Serena**（MCP `serena`，GPL-3.0） | 已在全局 `~/.gemini/config/mcp_config.json` 中注册；项目配置在 `.serena/project.yml`（Go + Vue） | **探索代码时优先使用**：先用 `get_symbols_overview` 看文件结构，再用 `find_symbol` 读取单个函数，或用 `find_referencing_symbols` 查调用方，最后才整文件读取 |
| **Context7**（MCP `context7`） | 已安装（插件） | Vue 3.5、Vite 8、Element Plus、uni-app x、go-zero 等版本较新的 API 不确定时，先查文档 |
| **zero-skills**（go-zero 官方，MIT） | 已安装为全局 skill `~/.gemini/config/skills/zero-skills` | 只作为 go-zero 通用知识参考。与本项目约定冲突时，**以 `gozero-api-dev` 为准**（例如本项目不用 goctl model，也不拆 RPC） |
| **RTK OSS**（Apache-2.0） | 二进制在 `~/agent-tools/bin/rtk.exe`，未加入 PATH，未启用自动 hook | 可以手动给命令加前缀，例如 `& "$HOME\agent-tools\bin\rtk.exe" test go test ./...`、`... rtk.exe git diff`；没有加前缀时用第 3 节的裁剪写法 |
| **mcp-zero**（go-zero 官方，MIT） | 已编译到 `~/agent-tools/bin/mcp-zero.exe`，**未注册** | 它生成代码时不支持 `-home ./template`，会绕开本项目的自定义模板，所以不要用它来生成 api 代码 |
