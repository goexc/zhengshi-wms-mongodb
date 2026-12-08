---
name: wms-domain
description: 正时 WMS 的业务领域知识，包括出库/入库状态机、库存数量口径（可用/锁定/冻结）、客户应收流水与余额规则、物料报价与首次交付、MongoDB 集合与关键索引。在修改或排查出库、入库、库存、应收、回款、承兑、开票、报价相关的功能或数据问题时使用。
---

# 正时 WMS 业务领域

这是一个钢材/紧固件类仓储管理系统。业务主线是：**入库形成库存批次 → 出库锁定并扣减批次 → 签收后生成客户应收 → 回款、承兑冲减应收**。

## 1. 多端与接口
- 后端只有 `api/` 一个（go-zero，`main.api` 定义全部路由）。Web（`web/`）、移动端（`App/`）、桌面端（`WindowsApp/`）三端调用同一套接口，各自手写 DTO。**修改接口字段时要同时检查这三端**。WindowsApp 有 `internal/api/contract_registry_test.go` 校验路径。
- `backend_app/` 是遗留的 MySQL→Mongo 同步程序，已停用，**不要运行，也不要在它的基础上开发**。

## 2. 库存（集合 `inventory`，按批次存储）
一条记录对应一次入库批次在一个货位上的库存，关键字段包括 `material_id`、`receipt_code`、`receive_code`、四级仓储位置、`price` 和数量。

| 字段 | 含义 |
|---|---|
| `available_quantity` | 批次在库量（拣货时扣减） |
| `locked_quantity` | 已被出库单确认锁定的量 |
| `frozen_quantity` | 冻结量 |
| **可分配量** | `available - locked - frozen`，新增扣减或锁定必须基于这个值 |

- confirm 时：`locked += q`，条件是可分配量 ≥ q。
- pick 时：`locked -= q` 且 `available -= q`，条件是两者都 ≥ q。
- 出库单删除时，按 `outbound_material.inventorys[]` 中记录的原批次分配原路恢复。
- 极速出库（`fastDepartureLogic.go`）同样只从可分配量中按先进先出扣减，所有读写都在 `runOutboundMutation` 事务内完成；可分配量不足时才自动补"生产入库"批次。

## 3. 出库（`outbound_order` + `outbound_material`）
状态以中文存储（参见 `pkg/code/outbound.go`、`model/outbound_order.go`）：

```
预发货 --confirm(锁库存, 未确认部分拆成新的"预发货"单)--> 待拣货
待拣货 --pick(扣库存)--> 已拣货 --pack--> 已打包 / --weigh--> 已称重   (打包、称重可选，顺序不限)
已拣货|已打包|已称重 --departure--> 已出库 --receipt--> 已签收 (生成应收)
```

- 接口：`POST /outbound`（建单）、`PATCH /outbound/{confirm,pick,pack,weigh,departure,receipt,revise}`、`POST /outbound/fast_departure`、`GET /outbound/remove-preview` + `DELETE /outbound`、`GET /outbound/{page,page2,summary,materials}`。
- 出库单类型存两个字段：`type` 是中文展示用，`type_code` 是 `sales_outbound` / `sample_outbound` / `gift_outbound`。用 `code.ShouldCreateReceivable` 判断是否生成应收：销售、样品出库生成，赠品不生成。
- 其他状态字段：`price_status` 取值为 unpriced/partial_priced/fully_priced；`ar_status` 取值为 pending/posted/adjusted/not_applicable；`revision_no` 用作核价修订号和乐观锁。
- **revise（核价）**：已签收的单据修改价格后，按差额追加 `ar_adjustment` 流水，幂等键依赖 `revision_no`。
- **删除**：先预览，预览结果生成 `preview_token` 摘要；提交时在事务内重新核对，数据有变化则返回 409。删除时会移除该单本身产生的 `outbound_ar` 和 `ar_adjustment` 流水，**保留**独立回款、期初应收和手工调整；同时按剩余有效流水重建客户余额。详见 `api/README.md`。
- **极速出库**：一步完成建单到出库；库存不足时会自动补一张"生产入库"单。
- 单号格式为 `O-YYYYMMDD-HH-mm-ss-SSS`，由 `code` 唯一索引兜底。
- 出库时使用的价格按"物料 + 客户 + 价格"复用 `material_price` 记录，`created_at` 只在首次插入时写入。

## 4. 入库（`inbound_receipt` + `inbound_receipt_receive`）
- 状态码见 `pkg/code/inbound.go`：10 待审核、20 审核不通过、30 审核通过、40 未发货、60 部分入库、70 作废、80 入库完成。
- 入库单类型：采购入库、外协入库、生产入库、退货入库。
- `POST /inbound/receipt/receive` 按批次入库，在事务内写批次记录和 `inventory`（初始 `available = 实收数量`）。批次记录带 `idempotency_key`，有部分唯一索引。退货入库会通过 `PostTransaction` 生成 `return_credit` 流水，冲减应收。

## 5. 客户应收（`customer_transaction` + `customer` 上的余额缓存）
- 常量在 `pkg/code/customer_finance.go`，写入入口是 `internal/logic/customer/finance/posting.go` 的 `PostTransaction`。

| transaction_type | 方向 | 来源 |
|---|---|---|
| `opening_ar` 期初应收 | 增加 | opening |
| `outbound_ar` 应收账款 | 增加 | outbound_order（签收时生成） |
| `ar_adjustment` 应收调整 | 需显式指定 | 核价差额 |
| `payment` 回款 | 减少 | payment |
| `return_credit` 退货冲减 | 减少 | inbound_return |
| `manual_adjustment` 手工调整 | 需显式指定 | manual_adjustment |

- **方向由服务端决定**（`ResolveDirection`），客户端不能指定增减方向（调整类除外）。
- 只有 `status` 为空或 `confirmed` 的流水计入余额；`draft`、`reversed`、`voided` 不计入。
- **余额缓存**：净额 = Σ有效流水。净额为正时写入 `customer.receivable_balance`，为负时写入 `credit_balance`；每次变更 `balance_revision +1`，用作并发写冲突的门闸。金额低于 1e-6 的微小变动会触发全量重建（`RebuildCustomerBalance`）。
- 幂等：`idempotency_key` 有部分唯一索引，由 `code.IdempotencyKey(业务字段...)` 生成，**必须是确定性的**（⚠️ 现在的 `recountLogic.go` 用了 UnixNano，是已知缺陷）。
- `POST /customer/recount` 会对全部客户执行一次重算，开销大，不要在常规流程中调用。删除出库单后的余额计算只使用公共汇总函数。
- **承兑**（`customer_acceptance`）：登记承兑**不影响**应收，确认兑付到账（redeem）后才生成回款流水；可撤销兑付（reverse）或作废（void）。**开票**（`customer_invoice`）是独立台账，**不影响**应收。两者都有幂等键、版本号和请求指纹，金额以整数分保存。详见 `api/CUSTOMER_DOCUMENTS.md`。
- 附件统一走 `/images` 接口上传到腾讯 COS，按承兑、到账凭证、发票分子目录存放。

## 6. 物料、价格与报价
- `material`、`material_category`：物料基础信息，`model`（型号）是区分钢材的关键字段。
- `material_price`：客户维度的历史价格，带 `source_valid`、`source_quote_id`、`source_delivery_id` 等来源字段。
- `customer_material_delivery`：客户首次交付某物料的记录，(customer_id, material_id) 唯一，**由出库驱动生成**；出库单删除时会在同一事务内定向修复。
- `material_quote`：客户新增物料的报价单，流程为创建 → 提交 → 转定价，或作废；`quote_no` 唯一。若历史报价仍引用某个出库单号，该单号不能复用。
- `material_delivery_rebuild_task`：首次交付重建任务，运行在进程内 goroutine 中，进程重启后会被标记为 interrupted。

## 7. 权限与菜单
- casbin（RBAC，策略存在 Redis）：主体为 `user_<uid>` / `role_<id>`，对象为 path，动作为 method。超管有两套判断：`Config.Ids.Role`，以及 `rbac_model.conf` 中硬编码的 `role_1` / `user_1`。
- 登录与登出：JWT 无状态；登出时把该 token 的 SHA-256 写入 Redis 键 `token:revoked:<hash>`（保留到 token 过期），全局中间件（`main.go`）拒绝已吊销的 token。Redis 故障时放行并记录错误。
- `/auth/register` 只在系统**没有任何账号**时可用，在一个事务内创建企业、顶级部门、系统管理角色和根账号，**不删除任何数据**。
- 菜单（`menu`，`type` 为 1 时是菜单、2 时是按钮，`meta.perms` 是权限标识）通过 `/account/menu` 返回 `{menus, buttons}`，三端据此控制页面和按钮的显示。

## 8. 集合速查
系统类：`system_init` `company` `user` `role` `role_menu` `menu` `api` `department` `image`
伙伴类：`customer` `supplier` `carrier`，以及 `supplier_transaction` `carrier_transaction`
仓储类：`warehouse` → `warehouse_zone` → `warehouse_rack` → `warehouse_bin`
物料类：`material` `material_category` `material_price` `material_quote` `customer_material_delivery` `material_delivery_rebuild_task`
单据类：`inbound_receipt` `inbound_receipt_receive` `outbound_order` `outbound_material` `inventory` `plan`
财务类：`customer_transaction` `customer_acceptance` `customer_invoice`

关键唯一索引：
- `outbound_order.code`、`inbound_receipt.code`、`material_quote.quote_no`
- `customer` 在 `is_deleted=false` 时的 `code`、`unified_social_credit_identifier`、`name_fingerprint`
- `customer_transaction.idempotency_key`、`inbound_receipt_receive.idempotency_key`
- `customer_material_delivery` 的 (customer_id, material_id)

全部索引定义在 `api/internal/svc/serviceContext.go` 中。MongoDB **必须是副本集**，因为业务依赖多文档事务。
