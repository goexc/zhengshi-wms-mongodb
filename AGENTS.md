# 项目开发规则（正时 WMS）

## api 工程（`api/`）基础开发规范

- 以 **go-zero 框架规范**作为基础开发规范，**不要改动 api 工程现有目录结构**，不新增顶层目录（例如不新增 repository/service/domain 层目录）。
- 接口先在 `api/apis/*.api`（由 `api/main.api` 引入）中定义，再在 `api/` 目录下用 goctl 和项目自定义模板生成代码：
  ```bash
  goctl api go -api main.api -style goZero -home ./template -dir .
  ```
  - `internal/handler/**`、`internal/handler/routes.go`、`internal/types/types.go` 都由 goctl 生成，不要手工改动，有变更时改 `.api` 文件后重新生成。
  - handler 里重复的参数校验代码来自 `api/template/` 模板，是有意为之，**不当作重复代码问题处理**；如需调整，修改模板。
- 业务代码写在 `internal/logic/<模块>/` 中；数据结构和通用数据访问放在 `model/`；跨模块共享的规则复用现有公共包（例如 `internal/logic/customer/finance`、`pkg/`）；依赖统一通过 `internal/svc/ServiceContext` 注入。
- 涉及多集合或库存、应收的写操作必须使用 MongoDB 事务，优先使用会自动重试的 `WithTransaction` 写法（参考 `internal/logic/outbound/mutation.go` 中的 `runOutboundMutation`）。
- 验证：在 `api/` 下执行 `go build ./...`、`go test ./...`；涉及事务的集成测试见 `api/README.md`（需要设置 `WMS_TEST_MONGO_URI` 指向隔离的本地副本集，禁止连接业务库）。

## 客户端版本升级策略（`App/` 与 `WindowsApp/`）

移动端（Android `App/`）与桌面端（`WindowsApp/`）统一采用语义化版本号 **`MAJOR.MINOR.PATCH`**（大版本.中版本.小版本），按变更幅度升级：

- **小幅度更新 → 升级小版本（`PATCH + 1`）**：Bug 修复、文案/样式微调、性能小优化、单一页面交互细节改进或兼容性补丁，无新增核心模块且无破坏性接口变更（例：`2.1.0 → 2.1.1`、`1.7.0 → 1.7.1`）。
- **中等幅度更新 → 升级中版本（`MINOR + 1`，`PATCH` 归 `0`）**：新增独立业务页面/重要功能模块，或单业务模块的重要闭环增强，保持主架构与存量功能兼容（例：`2.1.0 → 2.2.0`、`1.7.0 → 1.8.0`）。
- **大幅度更新 → 升级大版本（`MAJOR + 1`，`MINOR` 与 `PATCH` 归 `0`）**：重大架构或技术栈重构、核心业务流程破坏性改版（例如下线旧接口/旧状态机导致老版本客户端不兼容）、跨多模块重大能力跃迁或 UI/品牌体系全面换代（例：`1.7.0 → 2.0.0`、`2.2.0 → 3.0.0`）。

### 版本号真源与整型 `versionCode` 约定

- **Android 移动端（`App/`）**：以 `App/manifest.json` 的 `versionName` / `versionCode` 为唯一真源（构建期自动注入 `App/config/index.ts` 与 Android Gradle）；`versionCode` 必须严格递增，常规采用 `MAJOR*100 + MINOR*10 + PATCH`（如 `2.2.0 → 220`；若未来单段超过 `9`，统一升级至 `MAJOR*10000 + MINOR*100 + PATCH` 保持单调递增），并同步更新 `App/package.json` 的 `version`。
- **Windows 桌面端（`WindowsApp/`）**：同步更新 `WindowsApp/build/versioninfo.json`、`WindowsApp/build/windowsapp.manifest`、`WindowsApp/build/installer.iss`、`WindowsApp/internal/ui/mainwindow.go`、`WindowsApp/internal/ui/updater.go` 及 `WindowsApp/scripts/{build,package,verify-release}.ps1` 默认版本；整型 `versionCode` 固定采用 `MAJOR*10000 + MINOR*100 + PATCH`（如 `2.0.0 → 20000`）。

## 部署

- 生产服务器连接信息和部署目录保存在本机 `GEMINI.md` 中（不提交到 git）。
