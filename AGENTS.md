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

## 部署

- 生产服务器连接信息和部署目录保存在本机 `GEMINI.md` 中（不提交到 git）。
