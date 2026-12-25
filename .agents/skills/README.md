# 项目 Skill 组合（正时 WMS）

Antigravity 会自动发现本目录下的 skill：默认只加载每个 skill 的 `name` 与 `description`，任务匹配时才按需读取全文。

## 项目 Skill 清单（7 个，覆盖全四端与运维）

| Skill | 适用范围与技术栈 | 何时使用 |
|---|---|---|
| [token-efficient-workflow](token-efficient-workflow/SKILL.md) | 全仓四端工作法与跨端质量门禁 | 任何探索、排查、构建、测试或跑跨端契约校检之前：目录排除、大文件定位、PowerShell 输出裁剪、UTF-8 乱码处理、子代理分工与外部工具优先级 |
| [wms-domain](wms-domain/SKILL.md) | 全仓统一业务领域模型 | 涉及出入库无库存主线、两态出库+财务核价、入库单表、经营主体快照、应收应付/二态计税/票据/差额对账、三道单据轻锁、报价/首次交付、版本管理、RBAC 会话与 34 个 MongoDB 集合时 |
| [gozero-api-dev](gozero-api-dev/SKILL.md) | `api/`（Go + go-zero 1.7.2 + goctl 1.10.2 + MongoDB） | 后端接口、`.api` 定义、`YYYY-MM-DD` 自然日与 `pkg/timex`、`logic`、MongoDB `WithTransaction` 事务、乐观锁/幂等、权限映射、健康探针与副本集集成测试 |
| [web-crud-page](web-crud-page/SKILL.md) | `web/`（Vue 3.5 + Element Plus 按需 + Pinia 4 + Vue Router 5 + TS 7 + Vite 8） | 管理后台列表页/三步向导、正时账簿双模 UI、`plugins/element-plus.ts` 按需注册、全局组件、日期/数值精度、经营主体、菜单权限与 13 项 `node:test` 契约门禁 |
| [uniappx-mobile-dev](uniappx-mobile-dev/SKILL.md) | `App/`（uni-app x `.uvue`/UTS + Cool Unix + Tailwind 3.4）+ `android/` | 移动端页面/服务/组件开发、4-Tab 主壳、UTS/Android 必守红线、扫码与整包 APK 升级、`validate:*` 与 15 套测试、`pack-android.ps1` Android 离线打包与发版 |
| [windows-wpf-dev](windows-wpf-dev/SKILL.md) | `WindowsApp/`（.NET 10 + WPF + WPF-UI + CommunityToolkit.Mvvm） | Windows 桌面端模块/MVVM/控件、`ApiRoutes.cs` 契约与防重回读、非模态托盘与 DPAPI、Win32 A5R/A4 原生打印、STA 单测、7 处版本同步与 Inno Setup 6 打包 |
| [wms-deploy](wms-deploy/SKILL.md) | 生产服务器（systemd + Caddy）与客户端发版 | 仅在用户明确要求时执行 `api/` + `web/` 生产部署、健康检查、回滚，及 Android/Windows 客户端包上传上线（服务器凭据保存在被 git 忽略的本机 `GEMINI.md`） |

## 外部工具与全局 Skill（安装在本机，不在仓库中）
以下工具/全局 Skill 优先级**低于本目录的项目 Skill**；规则冲突时一律以本目录为准：

| 工具 / Skill | 安装位置 | 状态与定位 |
|---|---|---|
| Serena | `~/.local/bin/serena.exe`（全局 MCP 已注册；项目配置 `.serena/project.yml`） | 已启用（符号级代码探索，当前配置 Go + Vue + C#） |
| Context7 | 插件（MCP `context7`） | 已启用（查询 Vue 3.5 / Vite 8 / Pinia 4 / .NET 10 / WPF-UI / uni-app x / go-zero 等最新 API 文档） |
| zero-skills | `~/.gemini/config/skills/zero-skills` | 已启用（go-zero 通用参考；冲突时以 `gozero-api-dev` 为准） |
| uniapp-x | `~/.agents/skills/uniapp-x` | 已启用（uni-app x/UTS 通用参考；冲突时以 `uniappx-mobile-dev` 为准） |
| ui-ux-pro-max / frontend-design | `~/.agents/skills/` | 已启用（通用 UI/UX 参考；本项目须服从各端既定视觉规范） |
| mongodb-* | 插件 `mongodb-atlas` | 已启用（MongoDB 查询、索引与 Schema 优化参考） |
| RTK OSS | `~/agent-tools/bin/rtk.exe` | 已下载，未启用 hook（可手动前缀压缩输出） |
| mcp-zero | `~/agent-tools/bin/mcp-zero.exe` | 已编译，**未注册**（不支持 `-home ./template`，禁止用来生成 `api/` 代码） |

## 维护约定
- 任意端技术栈升级、业务规则演进、新增/下线模块或门禁脚本变化时，同步更新对应 `SKILL.md` 及本索引表。
- **严禁**在本目录中写入服务器 IP、SSH 密钥、数据库密码、签名证书口令等敏感信息（统一保存在被 git 忽略的 `GEMINI.md` 或 `certs/App/` 中）。
