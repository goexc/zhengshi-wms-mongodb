---
name: gozero-api-dev
description: 正时 WMS 后端（api/，go-zero + MongoDB）的接口开发流程与代码约定。在 api 工程中新增或修改接口、编写 logic、调整 .api 定义、写 MongoDB 事务或测试时使用。不适用于 web/App/WindowsApp 前端开发。
---

# go-zero 接口开发（api/）

所有命令都在 `api/` 目录下执行。Go module 名是 `api`，所以 import 写成 `api/internal/...`、`api/model`、`api/pkg/...`。

## 1. 硬性约束

- 遵循 go-zero 规范，**不改目录结构，不新增顶层目录**（不建 repository/service/domain）。
- 以下文件由 goctl 生成，**禁止手改**：`internal/handler/**`、`internal/handler/routes.go`、`internal/types/types.go`。handler 中重复的校验代码来自 `template/1.5.3/api/handler.tpl`，属于预期行为。
- 改完必须通过 `go build ./...` 和 `go test ./...`。

## 2. 新增接口流程

1. **定义类型**：写在 `apis/<模块>.api`。这些文件**只放 type**，不放 service。
2. **定义路由**：在 `main.api` 里对应模块的 `@server` 块中添加 `@doc` + `@handler` + 路由。新模块要先在 `main.api` 的 `import` 中引入 `apis/<模块>.api`，再新建一个 `@server` 块：
   ```
   @server (
   	jwt:    Auth            // 除 /auth/login、/auth/register 外都要加
   	group:  carrier         // 子模块用 customer/acceptance 形式，对应 logic 子目录
   	prefix: carrier
   )
   service main {
   	@doc "承运商分页"
   	@handler paginate
   	get / (CarriersRequest) returns (CarriersResponse)
   }
   ```
   上传类接口可以在 `@server` 上加 `maxBytes`、`timeout`（参考 images 模块）。
3. **生成代码**：
   ```bash
   goctl api go -api main.api -style goZero -home ./template -dir .
   ```
   已有的 logic 文件不会被覆盖，只会补生成新的。
4. **实现 logic**：在 `internal/logic/<group>/<handler>Logic.go` 中实现。
5. **授权**：中间件会对每个请求执行 casbin `Enforce("user_"+uid, path, method)`。新接口要在 Web 的「接口管理」中登记 path + method，再在「角色管理 → 分配 API」中授权，否则非超管用户访问会被拒。如果某个只读接口需要沿用写接口的权限，在 `pkg/permissionx/target.go` 中加映射（可参考 remove-preview 的写法）。

## 3. .api 类型写法

```go
type CarriersRequest {
    Page int64  `form:"page,optional" validate:"required,gte=1" comment:"页数"`
    Size int64  `form:"size,optional" validate:"required,gte=5,lte=100" comment:"条数"`
    Name string `form:"name,optional" validate:"omitempty" comment:"承运商名称"`
}
type CarrierRequest {
    Id   string `json:"id,optional" validate:"omitempty,mongodb" comment:"承运商"`
    Type string `json:"type,optional" validate:"required,oneof=个人 企业 组织" comment:"承运商类型"`
}
type CarriersResponse {
    Code int             `json:"code"`
    Msg  string          `json:"msg"`
    Data CarrierPaginate `json:"data"`
}
type CarrierPaginate {
    Total int64     `json:"total"`
    List  []Carrier `json:"list"`
}
```

- 字段统一写 `,optional`，交给 go-zero 解析，必填与否由 `validate` 决定。`comment` 会被用作中文错误提示。
- GET 参数用 `form`，请求体用 `json`。
- 自定义校验规则（如 `mobile`、`mongodb`）在 `pkg/validatorx/validator.go` 中注册。
- 没有业务数据返回的写接口统一返回 `BaseResponse`；带数据的返回 `{code,msg,data}`；分页的 data 为 `{total,list}`。
- 时间字段都是 Unix 秒（int64）。

## 4. logic 约定

- **错误返回格式**：HTTP 状态码始终是 200，业务结果放在 `resp.Code`（使用 `net/http` 常量：200/400/404/409/500）和 `resp.Msg`（中文）中。业务失败时 **`err` 返回 nil**。只有希望走 go-zero 默认错误响应时才返回非 nil 的 err，一般不这样用。
- **数据访问**：通过 `l.svcCtx.XxxModel`（`*mongo.Collection`）访问，`model/` 中是 bson 结构体。可复用的查询或写入逻辑抽成函数，放在 `model/` 或本模块内的私有文件里（例如 `outbound/mutation.go`）。
- **当前用户**：从 `l.ctx.Value("uid")`、`l.ctx.Value("name")` 读取。新代码用 `v, ok := l.ctx.Value("uid").(string)` 的写法，不要强制断言，否则值缺失时会 panic。
- **日志**：新代码用 `l.Logger.Errorf` / `logx.WithContext(ctx)`，**不要再新增 `fmt.Printf`**。
- **ObjectID**：`primitive.ObjectIDFromHex` 返回的错误必须检查，失败时返回 400。
- **模糊查询**：拼 `$regex` 前必须用 `regexp.QuoteMeta(input)` 转义。
- **状态和类型**：新增字段优先用 ASCII code，同时保留中文 label 用于展示（参考 `pkg/code/customer_finance.go` 中 `type_code` 与 `type` 的双字段做法）。业务常量放在 `pkg/code/`，不要在 logic 中散落硬编码。
- **金额计算**：用 `github.com/shopspring/decimal` 计算，不要直接对 float64 做加减乘，涉及数量的同样处理。
- **跨模块复用**：
  - 客户应收：`internal/logic/customer/finance`（`PostTransaction`、`ApplyBalanceDelta`、`RebuildCustomerBalance`）
  - 首次交付和报价：`internal/logic/material/delivery`、`material/quote`
  - 通用工具：`pkg/`（`code`、`sortx`、`urlx`、`attachmentx`、`jwtx`、`cryptx`）
- **索引**：在 `internal/svc/serviceContext.go` 的 `NewServiceContext` 中创建。命名规则为唯一索引 `uniq_<集合>_<字段>`、普通索引 `idx_<集合>_<字段>`。软删除场景用 `SetPartialFilterExpression`。

## 5. 事务写法（必须遵守）

只要写操作涉及多个集合，或者涉及库存、应收，就**必须**使用会自动重试的 `session.WithTransaction`，**不要再写手动的 `StartTransaction/CommitTransaction`**。标准写法参考 `internal/logic/outbound/mutation.go`：

```go
// 对外入口：开启事务，再用携带 session 的 ctx 重新构造 logic
func (l *ConfirmLogic) Confirm(req *types.OutboundOrderConfirmRequest) (*types.BaseResponse, error) {
	return runOutboundMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewConfirmLogic(ctx, l.svcCtx).confirm(req) // 内部所有 l.ctx 都是 SessionContext
	})
}
```

`runOutboundMutation` 的语义：
- 返回的 `resp.Code != 200` 时回滚事务，并把这个业务响应原样返回给前端。
- 提交失败时返回 500 和"操作未确认完成，请刷新后重试"。
- 新模块需要事务时，在**本模块内**参照这个写法写一个 `runXxxMutation`。

事务内的规则：
1. 判断用的读操作也要放在事务内，读写都使用 session ctx。
2. **扣减类操作使用条件更新，并校验 MatchedCount**，不满足条件时返回 409：
   ```go
   filter := bson.M{"_id": id, "$expr": bson.M{"$gte": bson.A{
       bson.M{"$subtract": bson.A{"$available_quantity", bson.M{"$add": bson.A{
           bson.M{"$ifNull": bson.A{"$locked_quantity", 0}}, bson.M{"$ifNull": bson.A{"$frozen_quantity", 0}}}}}}, qty}}}
   // ...BulkWrite 后：if res.MatchedCount != int64(len(models)) { return 409 "可用库存已变化，请刷新后重新确认" }
   ```
3. 单据状态变更带上乐观锁：用 `outboundStateFilter(order)`（`_id` + `revision_no` + `status`），并校验 `MatchedCount == 1`，不满足时返回 409。
4. 应收流水只能通过 `customerfinance.PostTransaction(ctx, svcCtx, req)` 写入，并且要传入**确定性**的 `IdempotencyKey`（用 `code.IdempotencyKey(...)` 组装业务字段，**不能包含时间戳**）。
5. 事务内不要依赖"捕获唯一键冲突"做幂等，因为冲突会导致整个事务中止。应当先查后写（`PostTransaction` 内部已经这样处理）。

## 6. 测试

- 纯逻辑写普通单元测试，和代码放在同一个包内。
- 涉及事务的集成测试：读取 `WMS_TEST_MONGO_URI`，未设置时 `t.Skip`；每个测试用独立的 `wms_*_test_` 前缀数据库，测试结束后清理。**严禁连接业务库，也不要读取 `etc/main.yaml`**。可参考 `internal/logic/outbound/remove_integration_test.go`。
  ```powershell
  $env:WMS_TEST_MONGO_URI='mongodb://127.0.0.1:37171/?replicaSet=wms_delete_test'
  go test ./internal/logic/outbound -count=1
  ```
- 有并发风险的写接口需要补充并发回归用例：两次请求争抢同一库存或同一客户时，断言只成功一次、余额与流水一致。

## 7. 提交前自检清单

- [ ] 改的是 `.api` 并重新执行了 goctl，没有手改生成文件
- [ ] 多集合或库存或应收的写操作使用了 `WithTransaction`，扣减有条件更新并校验 MatchedCount
- [ ] 业务失败返回 `resp.Code` + 中文 `Msg`，`err` 为 nil
- [ ] 没有新增 `fmt.Printf`、uid 强制断言、未转义的 `$regex`、被忽略的 ObjectID 错误
- [ ] 新接口已提醒用户在「接口管理」登记并给角色授权
- [ ] `go build ./...`、`go test ./...` 通过
