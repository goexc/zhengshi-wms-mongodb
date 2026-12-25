---
name: gozero-api-dev
description: 正时 WMS 后端（api/，Go + go-zero 1.7.2 + goctl 1.10.2 + MongoDB 副本集）的接口开发流程与代码约定，涵盖 .api 定义、YYYY-MM-DD 自然日与 pkg/timex、goctl 自定义模板生成、logic 规范、pkg 工具包、WithTransaction 事务与乐观锁/幂等、Casbin 权限映射、健康探针与副本集集成测试。在 api 工程中新增或修改接口、编写 logic、调整 .api、写 MongoDB 事务或测试时使用。不适用于 web/App/WindowsApp 客户端开发。
---

# go-zero 接口开发（api/）

所有 Go 命令都在 `api/` 目录下执行。Go module 为 `api`（`go 1.22`+，`go-zero v1.7.2`，`mongo-driver v1.17.0`），import 写为 `api/internal/...`、`api/model`、`api/pkg/...`。

## 1. 硬性约束
- 遵循 go-zero 规范，**不改目录结构，不新增顶层目录**（不建 repository/service/domain）。
- 以下文件由 `goctl`（当前版本 `1.10.2`）生成，**禁止手改**：`internal/handler/**`、`internal/handler/routes.go`、`internal/types/types.go`。handler 中重复的校验代码来自自定义模板 `template/api/handler.tpl`（及 `template/1.10.2/api/handler.tpl`），属于预期行为；**禁止在 handler 中出现 `fmt.Print*`**（`scripts/verify-contracts.mjs` 强制拦截）。
- 改完必须通过 `go vet -composites=false ./...`、`go build ./...`、`go test ./...` 及仓库根目录 `node scripts/verify-contracts.mjs`。

## 2. 新增接口流程
1. **定义类型**：写在 `apis/<模块>.api`（**只放 type**，不放 service）。
2. **定义路由**：在 `main.api` 对应 `@server` 块中添加 `@doc` + `@handler` + 路由；新模块先在 `main.api` 顶部 `import "apis/<模块>.api"` 再建 `@server` 块：
   ```go
   @server (
       jwt:    Auth            // 除公开白名单接口外均须声明
       group:  operating_entity // 子模块如 customer/acceptance 对应 logic 子目录
       prefix: operating-entity
   )
   service main {
       @doc "经营主体列表"
       @handler list
       get / (OperatingEntitiesRequest) returns (OperatingEntitiesResponse)
   }
   ```
   - 上传接口在 `@server` 上显式配置 `maxBytes` 与 `timeout`（参考 `images` 模块）。
   - 流式大文件上传/下载或健康探针等特殊端点在 `api/main.go` 手动挂载（如 `POST /app/version/upload`、绕过 TimeoutHandler 的 `GET/HEAD /app/version/download`、`GET /healthz`、`GET /readyz`），新增此类手工路由时**必须同步补录**到 `scripts/verify-contracts.mjs` 的 `parseBackendRoutes()`。
3. **生成代码**：
   ```powershell
   goctl api go -api main.api -style goZero -home ./template -dir .
   ```
   已有 logic 文件不会被覆盖，仅增量生成新 handler/logic。**不要使用 `mcp-zero`**（不支持 `-home ./template`）。
4. **实现 logic**：在 `internal/logic/<group>/<handler>Logic.go` 中编写。
5. **权限与目录**：
   - 中间件调用 `ctx.EnforceEnabledRoles` 校验 Casbin（过滤禁用角色）并实时核对 `user.status` 与 `token_version`。
   - 新接口需在启动目录初始化（`internal/svc/*_catalog.go`）或 Web「接口管理」中登记 `path + method` 并给角色授权。
   - 若辅助/预览接口复用既有权限，在 `pkg/permissionx/target.go` 中追加映射（现有 8 条映射，如 `GET /outbound/remove-preview → DELETE /outbound`）。

## 3. .api 类型与日期口径（重要）
```go
type OutboundSummaryRequest {
    CustomerId        string `form:"customer_id,optional" validate:"omitempty,mongodb" comment:"客户"`
    OperatingEntityId string `form:"operating_entity_id,optional" validate:"omitempty,mongodb" comment:"我方交易主体"`
    StartDate         string `form:"start_date,optional" validate:"omitempty,date_ymd" comment:"开始日期"`
    EndDate           string `form:"end_date,optional" validate:"omitempty,date_ymd" comment:"结束日期"`
}
```
- **Tag 硬规则（`verify-contracts.mjs` 强制门禁）**：
  - 凡含 `validate:"...omitempty..."` 的字段**必须**在 `json:`/`form:` 中带 `,optional`（或 `,default=`），避免客户端省略空键触发 `httpx.Parse` 400。
  - 统一给请求字段加 `,optional`，必填与否交由 `validate` 与 `comment`（中文报错名）控制；`required_if`/`excluded_if` 必须写 Go 大写字段名（如 `Type`，禁写 `type`）。
  - GET 用 `form`，请求体用 `json`。自定义校验规则在 `pkg/validatorx/validator.go` 注册（现含 `mobile`、`date_ymd`）。
- **日期参数口径（全四端统一规范）**：
  - **所有业务自然日请求参数统一使用 `YYYY-MM-DD` 字符串** + `validate:"...,date_ymd"`，在 logic 中通过 `pkg/timex`（统一 `Asia/Shanghai` 北京时间）解析为自然日边界 Unix 秒（`ParseDateStart`、`ParseDateEnd`、`ParseDateRange`、`ParseOptionalDateStart/End`）。
  - **仍用 Unix 秒（`int64`）的场景**：全部响应 DTO、MongoDB 持久化字段，以及少数精确时刻请求字段（`outbound/receipt` & `outbound/finance-approve` 的 `receipt_time`、`/{customer,supplier,carrier}/transaction` 的 `time`、`material_quote` 的 `valid_from`/`valid_to`）。
- **响应信封**：无数据写操作返回 `BaseResponse`；有数据返回 `{code,msg,data}`；分页 `data` 为 `{total,list}`。

## 4. logic 编码与 `pkg/` 工具约定
- **错误返回**：HTTP 状态码保持 200，业务状态放在 `resp.Code`（`net/http` 常量 200/400/404/409/500）与中文 `resp.Msg`，**业务失败时 `err` 返回 `nil`**。
- **当前用户**：必须安全断言 `uid, ok := l.ctx.Value("uid").(string)`，禁止裸强转。
- **日志与敏感数据**：用 `l.Logger.Errorf` / `logx.WithContext(ctx)`，**禁止新增 `fmt.Print*`**；COS/鉴权日志不打印文件正文与 Token。
- **输入安全**：`primitive.ObjectIDFromHex` 必检错返回 400；`$regex` 前必须 `regexp.QuoteMeta(input)`；附件上传走 `pkg/attachmentx` 校验 scope 与文件魔数。
- **金额与精度**：算术运算统一用 `github.com/shopspring/decimal`（禁直接对 float64 加减乘）；票据、期初差额与开票池额外用 `code.MoneyToMinor`/`DecimalToMinor`/`MinorToMoney`/`BillableLineAmountMinor` 存整数分（`*_minor`）。
- **经营主体解析**：往来单位与单据/票据统一调用 `internal/svc/operating_entity.go` 的快照/默认回退辅助函数，不手写多套回退。
- **单据写前门禁**：涉及出/入库单修改或删除前，必须调用 `internal/logic/customer/finance/lock.go` 的 `CheckDocumentLock` 校验三道轻锁（人工锁/自动引用锁/期间关账锁），并写 `order_revision_log`。
- **现行 `api/pkg/` 全量工具包（10 个）**：
  - `attachmentx`（6 种受控 scope、权限映射、引用与魔数校验）
  - `code`（业务状态/类型常量、计税与锁常量、无碰撞编号与 `IdempotencyKey`）
  - `cryptx`（scrypt 哈希与常量时间比对 `PasswordMatch`）
  - `jwtx`（JWT 签发含 `tv`、`token:revoked:<sha256>` 撤销与解析）
  - `permissionx`（8 条权限复用映射）
  - `timex`（北京时间 `YYYY-MM-DD` 解析、自然日边界与格式化）
  - `validatorx`（`validator/v10` 中文翻译器 + `mobile`/`date_ymd`）
  - `sortx`、`urlx`、`middleware`（遗留未使用）
- **索引与可观测性**：索引定义在 `internal/svc/{serviceContext,indexes,customer_documents,operating_entity,app_version}.go`（`uniq_<集合>_<字段>` / `idx_<集合>_<字段>`，软删用 `SetPartialFilterExpression`）；`main.go` 强制执行 `Config.ValidateSecurity()`、`X-Request-Id` 透传、慢请求（`Observability.SlowRequestMs`）与 MongoDB 慢查询监控（`Observability.SlowQueryMs`）。

## 5. MongoDB 事务、乐观锁与幂等（必须遵守）
凡涉及多集合或财务/单据状态变更的写操作，**必须**使用自动重试的 `session.WithTransaction`（`Snapshot` + `Majority`），**禁止手写 `StartTransaction/CommitTransaction`**。参照现有模块封装：`outbound/mutation.go`（`runOutboundMutation`）、`inbound/receipt/mutation.go`（`runInboundMutation`）、`operating_entity/common.go`（`runOperatingEntityMutation`）、`customer/documents/common.go`（`transaction`）。

```go
// 对外入口：开启事务并用携带 session 的 ctx 重建 logic
func (l *FinanceApproveLogic) FinanceApprove(req *types.OutboundFinanceApproveRequest) (*types.BaseResponse, error) {
	return runOutboundMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewFinanceApproveLogic(ctx, l.svcCtx).financeApprove(req)
	})
}
```

事务内硬规则：
1. 判断用的读操作必须放在事务内，全部读写使用 session `ctx`。
2. **乐观锁条件更新并校验 `MatchedCount == 1`**，不满足返回 `409`：
   ```go
   // 出/入库单据按 _id + revision_no + status 条件更新；票据用 version；伙伴余额用 balance_revision
   filter := bson.M{"_id": order.Id, "revision_no": order.RevisionNo, "status": order.Status}
   res, err := l.svcCtx.OutboundOrderModel.UpdateOne(ctx, filter, bson.M{"$set": updates, "$inc": bson.M{"revision_no": 1}})
   if err != nil { return nil, err }
   if res.MatchedCount != 1 {
       return &types.BaseResponse{Code: http.StatusConflict, Msg: "单据已被其他人修改，请刷新后重试"}, nil
   }
   ```
3. 客户/供应商/承运商财务流水必须通过 `internal/logic/customer/finance/`（`PostTransaction` / `PostPartnerTransaction`）写入，传入**确定性** `IdempotencyKey`（`code.IdempotencyKey(...)`，**严禁包含时间戳或随机数**）与 `RequestHash`（同键异参返回 409）。
4. 事务内禁止依赖"捕获唯一键冲突"做幂等（冲突会直接中止整个 MongoDB 事务），应始终先查后写。
5. 防写偏斜：如客户删除与新开票据竞争，对父文档递增 `document_revision` 建立事务写冲突门闸。

## 6. 测试与验证
- **常规验证**：`go vet -composites=false ./...`、`go build ./...`、`go test -p 2 -count=1 ./...` + 根目录 `node scripts/verify-contracts.mjs`。
- **事务与并发集成测试**：仅读取本机隔离副本集 `WMS_TEST_MONGO_URI`（未设时自动 `t.Skip`），每个用例使用独立临时库并在结束后清理，**严禁连接业务库或读取 `etc/main.yaml`**。
  ```powershell
  $env:WMS_TEST_MONGO_URI='mongodb://127.0.0.1:37171/?replicaSet=rs0'
  go test -p 2 -count=1 ./internal/logic/outbound ./internal/logic/inbound/receipt ./internal/logic/customer/documents ./internal/logic/images
  # 故障注入用例须副本集开启 --setParameter enableTestCommands=1 且必须 -p 1 串行
  $env:WMS_TEST_MONGO_FAILPOINTS='1'
  go test -p 1 -count=1 ./internal/logic/customer/documents ./internal/logic/images
  Remove-Item Env:WMS_TEST_MONGO_URI, Env:WMS_TEST_MONGO_FAILPOINTS
  ```

## 7. 提交前自检清单
- [ ] 修改 `.api` 后已用 `goctl -home ./template` 重新生成，未手改生成文件，handler 无 `fmt.Print*`
- [ ] `omitempty` 字段均带 `,optional`；自然日请求参数用 `YYYY-MM-DD` + `date_ymd` + `pkg/timex`
- [ ] 多集合/单据/财务写操作均走 `WithTransaction`，带乐观锁条件更新（校验 `MatchedCount`）与确定性幂等键
- [ ] 单据修改/删除前已调用 `CheckDocumentLock` 并记录 `order_revision_log`；经营主体使用统一快照解析
- [ ] 业务失败返回 `resp.Code` + 中文 `Msg` 且 `err == nil`；无裸断言 `uid`、未转义 `$regex`、未检错 `ObjectID`
- [ ] `go vet` / `go build` / `go test` 与 `node scripts/verify-contracts.mjs` 全部通过；若影响客户端接口已同步评估三端
