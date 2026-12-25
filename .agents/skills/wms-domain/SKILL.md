---
name: wms-domain
description: 正时 WMS 的业务领域真源，覆盖出入库无库存新主线、出库两态与财务核价流、入库单表与按月编号、我方经营主体绑定与快照、客户/供应商/承运商应收应付流水与余额、二态计税、承兑与进销项发票差额对账、三道单据轻锁、物料参考价/报价/首次交付、客户端版本管理、权限会话与全部 34 个 MongoDB 集合索引。在修改或排查任何业务规则、状态机、财务账务、单据锁或数据一致性问题时使用。
---

# 正时 WMS 业务领域

这是一个钢材/紧固件类贸易与仓储业务管理系统。**现行出入库已彻底与四级仓储和库存解耦**，业务主线为：
**仓库无价极速开单 / 一步入库 → 现场签收 / 财务核价审核入账（生成客户应收或供应商应付）→ 回款/承兑/付款结算 + 进销项发票差额对账**。

## 1. 四端共用契约与门禁
- 后端唯一真源：`api/`（`api/main.api` + `api/apis/*.api`）。Web（`web/`）、移动端（`App/`，uni-app x）、桌面端（`WindowsApp/`，.NET 10 WPF）三端共用同一套 REST 接口并各自维护 DTO。
- **修改任意接口路径、DTO 字段或枚举时，必须同步检查三端并运行**：`node scripts/verify-contracts.mjs`（同时校验后端 `.api` 卫生、Web TS 接口/枚举、App 服务/类型、WindowsApp `ApiRoutes.cs` 与 C# Contracts）。
- 已物理退役模块（启动由 `EnsureRetiredModulesCleanup` 自动清理遗留菜单/API）：四级仓储（`warehouse`/`warehouse_{zone,rack,bin}`）、`inventory` CRUD、产品占位（`product`/`spu`/`sku`）、物料分类（`material_category` 及 `material` 文档遗留的 `category_id`/`category_name` 属性与索引）、旧 `/supplier/orders`、旧 `GET /customer/recount`、数据大屏 `screen`、旧「账户中心/个人中心」。

## 2. 出库业务（`outbound_order` + `outbound_material`）
常量见 `api/pkg/code/outbound.go`，核心状态已精简为两态 + 财务核验维度（`finance_status`: `pending_review` 待核价 / `approved` 已核验，空值兼容历史老单）：

```
[入口1] POST /outbound/dispatch (仓库极速开单, 无价, 可 PATCH /outbound/dispatch 修改)
        ──▶ 已出库 (pending_review)
        ──PATCH /outbound/receipt (现场核对实交/增删料/传回单)──▶ 已签收 (pending_review)
        ├──POST /outbound/finance-approve (财务左图右表核价入账)──▶ 已签收 (approved, 记应收)
        └──POST /outbound/finance-reject (退回重签, 清签收时间与首次交付)──▶ 已出库 (pending_review)

[入口2] POST /outbound/fast_departure (极速签收补录, 一步带价) ──▶ 已签收 (approved, 记应收)
```

- **彻底不触碰库存**：新出库单 `inventory_deducted = false`，不再锁/扣库存，也不再自动补"生产入库"单。**唯一保留库存处理**：删除历史扣库存老单（`inventory_deducted=true` 或 `outbound_material.inventorys` 非空）时按原批次恢复；新单删除完全跳过库存校验。
- **单号规则**：`POST /outbound/dispatch` 单号留空时按北京时间自然日递增生成 **`D-YYYYMMDD-001`**（区分历史时间戳单号 `O-YYYYMMDD-HH-mm-ss-SSS`），由 `outbound_order.code` 唯一索引兜底。
- **出库类型**：`type`（中文）+ `type_code`（`sales_outbound`/`sample_outbound`/`gift_outbound`）。`code.ShouldCreateReceivable` 决定是否记应收（销售/样品记，赠品不记）。
- **定价与首次交付联动**：`price_status`（`unpriced`/`partial_priced`/`fully_priced`）、`ar_status`（`pending`/`posted`/`adjusted`/`not_applicable`）、`revision_no`（乐观锁+核价修订号）。核价允许首次交付新物料暂填 0 先审核通过（`ar_status=pending`）；全定价后按 `material_id + customer_id + price` 复用 `material_price`（`created_at` 仅首次写入）并写 `outbound_ar` 或差额 `ar_adjustment`。
- **售后修正与删除**：
  - `PATCH /outbound/revise`（调价/计税写差额流水）、`PATCH /outbound/correct`（保留原 `_id`/`code` 修正客户/主体/类型/物料，**禁止用于锁定单或历史扣库存单**）、`PATCH /outbound/lock`（批量加/解人工锁）。
  - `GET /outbound/remove-preview` + `DELETE /outbound`：先校验三道轻锁，生成一次性 `preview_token`，删除时在事务内复核（变化返回 409），直接移除该单专属 `outbound_ar`/`ar_adjustment` 流水（保留独立回款/期初/手工调整）、定向修复首次交付并重建客户余额。
- **高频辅助接口**：`GET /outbound/recent-customers`（近 N 天高频客户，复用 `GET /customer/list` 权限）、`GET /outbound/customer-materials`（常购物料无价格，复用 `GET /material` 权限）、`GET /outbound/summary`（签收对账汇总，支持 `YYYY-MM-DD`）。

## 3. 入库业务（`inbound_receipt`）
常量见 `api/pkg/code/inbound.go`。已取消计划审核流（10–80 仅留历史只读兼容）、分批收货与写库存；现行统一为单表闭环：`status = "已入库"`，辅以 `finance_status`（`pending_review`/`approved`）与 `ledger_status`（`pending`/`posted`/`adjusted`/`not_applicable`）。
- **允许的新单类型**：`采购入库`、`外协入库`、`退货入库`（已移除 `生产入库`）。
- **按月自动单号**：单号留空时按 `receiving_date` 北京时间自然月递增生成 **`I-YYMM-001`**（如 `I-2612-001`）。
- **双录入入口**：
  - 仓管一步入库 `POST /inbound/receipt`（无价无仓位直达 `已入库 + pending_review`，未核价可 `PUT /inbound/receipt` 修改）→ 财务 `POST /inbound/receipt/finance-approve` 核价入账，或 `POST /inbound/receipt/finance-reject`（保持 `pending_review` 并记录 `reject_reason`）。
  - 财务一步带价录单 `POST /inbound/receipt/fast`：校验期间关账锁后直达 `已入库 + approved` 并原子入账。
- **账务联动**：
  - `采购入库`/`外协入库`：全定价后原子写入 `supplier_transaction`（首笔 `purchase_ap`，改价/修正按差额写 `ap_adjustment`；仅计物料实收金额，不含运费/杂费）。
  - `退货入库`：`total_amount` 与 `taxable_amount_minor` 为负值，全定价后原子写入 `customer_transaction`（`return_credit` / `ar_adjustment`）。
- **售后与辅助**：`PATCH /inbound/receipt/{revise,correct,lock}`、`GET /inbound/receipt/remove-preview` + `DELETE /inbound/receipt`（`correct`/`delete` 禁止 `AUTO_IN_` 和历史分批旧单；`revise` 对历史分批旧单不自动补全额应付以防与期初重复）、`GET /inbound/receipt/{partner-materials,recent-suppliers,summary,receive}`、`POST /inbound/receipt/latest-prices`。

## 4. 我方经营主体（`operating_entity`）
多法人/多开票主体管理（`api/pkg/code/operating_entity.go`、`api/internal/svc/operating_entity.go`）：
- 空库启动时 `EnsureDefaultOperatingEntity` 自动从 `company`/顶级部门初始化 `OE-001` 默认启用主体。
- **绑定与快照规则**：
  - 客户/供应商/承运商档案绑定默认经营主体（新建或切换禁选 `disabled` 主体；编辑保持原已停用主体放行）。
  - 出库单、入库单、客户承兑、销售开票、进项发票均持久化 **`operating_entity_id/name/short_name` 不可变快照**；请求未传时：编辑且伙伴未变保留原快照，新建或更换伙伴按「伙伴默认主体 → 系统默认启用主体」回退。
  - 删除限制：默认主体不可删；被任意往来单位/出入库单/票据引用时返回 409，仅允许停用。

## 5. 财务账务、二态计税、票据与三道单据轻锁
### 5.1 应收应付流水与余额缓存
| 集合 | 主体与流水类型 | 方向与余额缓存字段 |
|---|---|---|
| `customer_transaction` | 客户：`opening_ar`、`outbound_ar`、`ar_adjustment`、`payment`、`return_credit`、`manual_adjustment` | 服务端 `ResolveDirection` 决定；缓存 `receivable_balance` / `credit_balance` + `balance_revision` |
| `supplier_transaction`（`ST-...`） / `carrier_transaction`（`FT-...`） | 供应商/承运商：`opening_ap`、`purchase_ap`、`ap_adjustment`、`freight_ap`、`payment`、`return_debit`、`manual_adjustment` | 方向 `payable_increase` / `payable_decrease`；缓存 `payable_balance` / `prepaid_balance` + `balance_revision` |

- 仅 `status` 为空或 `confirmed` 的流水计入余额；`draft`/`reversed`/`voided` 不计入。
- 统一入口：`internal/logic/customer/finance/`（`PostTransaction`、`PostPartnerTransaction`、`RebuildCustomerBalance`）。`idempotency_key` 必须由业务字段确定性生成（`recountLogic.go` 已修复为确定性键+事务执行），并校验 `request_hash` 防同键异参。
- `POST /customer/recount` 仅作应急重算，常规删单/核价只调用公共余额汇总函数。

### 5.2 二态计税、票据与发票差额对账
- **二态计税**（`api/pkg/code/tax_and_lock.go`）：`tax_included`（含税需开票，空值兼容视同含税）与 `tax_excluded`（未税不开票）。两者均全量计入应收/应付，但仅含税行计入整数分 `billable_amount_minor` / `taxable_amount_minor`（开票池）。
- **客户承兑（`customer_acceptance`）**：登记不改应收；整票确认兑付（`redeem`）生成回款或关联等额已有人工回款；支持 `reverse`（撤销到账）与 `void`（作废）。
- **销项发票（`customer_invoice`）与进项发票（`supplier_invoice`）**：均为独立台账，**不影响应收应付**；金额保留整数分 `*_minor`；支持 `related_codes` 关联单号与经营主体快照。详见 `api/CUSTOMER_DOCUMENTS.md`。
- **发票差额对账（`invoice_opening_balance`）**：按 `(partner_type, partner_id)` 唯一维护期初截点 `as_of_date` 与期初差额 `amount_minor`；`GET /finance/invoice/reconciliation` 严格跳过 `<= as_of_date`（北京时间自然日）的单据与发票。
- **附件上传（`/images`）**：支持 6 种受控 `scope`：`acceptance`、`acceptance_redemption`、`invoice`、`supplier_invoice`、`outbound_receipt`、`inbound_receipt`（魔数校验 + 对应业务 API 鉴权，不可跨目录混用）。

### 5.3 三道单据轻锁与审计（`internal/logic/customer/finance/lock.go`）
任何修改（`revise`/`correct`/`finance-approve`）或删除单据前，必须通过 `CheckDocumentLock`（命中任一即返回 409）：
1. **人工锁**：单据 `lock_flags` 包含 `reconciled`/`invoiced`/`paid`（由 `PATCH /*/lock` 管理，解锁必填原因）。
2. **自动引用锁**：单号被有效销项/进项发票的 `related_codes` 或有效回款/付款流水的 `source_code` 引用。
3. **期间关账锁**：单据业务日期 `<= invoice_opening_balance.as_of_date` 或伙伴 `reconciled_until_date`（`PATCH /{customer,supplier}/reconciled-date`）。
- 所有开单、签收、核价、退回、调价、修正、锁/解锁均写入 `order_revision_log` 审计表。

## 6. 物料、参考价、报价与首次交付
- `material`：`model`（型号）为关键区分字段（已取消物料分类设计，不再包含 `category_id`/`category_name`）；`material_price` 记录客户维度历史价（`source_valid`、`source_quote_id`、`source_delivery_id`）。
- `POST /material/price/latest`：批量返回客户最优参考价（有效报价单优先，次取最新有效历史价）及已签收历史发货均量/交付次数，复用 `GET /material/price` 权限。
- `customer_material_delivery`：`(customer_id, material_id)` 唯一，随签收/核价/退回/删单在事务内定向维护。
- `material_quote`：创建 → 提交 → 转定价 / 作废，`quote_no` 唯一；历史报价仍引用的出库单号不可复用。
- `material_delivery_rebuild_task`：状态仅 `queued`/`running`/`success`/`failed`（**无 `interrupted`**），采用 **3 分钟 MongoDB 租约 + 30 秒心跳** + 进程优雅退出释放，超时回收为 `failed`。

## 7. 客户端版本管理（`app_version`）
- 支撑 **`android`**（`.apk`）与 **`windows`**（`.exe`/`.msi`/`.zip`）双端更新检测与分发。
- 状态 `draft`/`published`/`disabled`，升级模式 `none`/`optional`/`force`（联动 `min_supported_version_code`）。
- 安装包存储于本地 `AppRelease.Dir`（非 COS）；`POST /app/version/upload` 校验魔数与 APK 包名/版本，`GET /app/version/download` 支持 Range/ETag 与并发/IP 限流，并自动裁剪旧包（默认保留最近 3 个且保护最高已发布版）。

## 8. 权限、会话与目录自愈
- **Casbin RBAC**（策略存 Redis）：主体 `user_<uid>` / `role_<id>`，对象 `path`，动作 `method`。**已移除 `rbac_model.conf` 中 `role_1`/`user_1` 硬编码**；超管仅以 `Config.Ids.Role`（且角色为启用态）为准，鉴权统一走 `ctx.EnforceEnabledRoles`（过滤禁用角色）。
- **实时会话强校验**（`api/main.go`）：JWT 无状态，但每次受保护请求均校验 Redis `token:revoked:<sha256>` 黑名单 + 实时查库核对 `user.status == "启用"` 与 `token_version`（JWT `tv` claim），禁用/软删/改密/改角色即时失效。
- **公开白名单**：`/auth/login`、`/auth/register`、`GET/HEAD {/healthz,/readyz,/app/version/check}`。
- **自助放行**（已登录启用用户免单独配 Casbin）：`POST /auth/logout`、`GET /account/profile`、`GET /operating-entity/options`、`PATCH|POST /account/password`。
- **8 条权限复用映射**（`api/pkg/permissionx/target.go`）：`remove-preview` → `DELETE`、`customer-materials`/`partner-materials` → `GET /material`、`recent-customers` → `GET /customer/list`、`recent-suppliers` → `GET /supplier/list`、`material/price/latest` → `GET /material/price`、`inbound/receipt/latest-prices` → `GET /inbound/receipt`。
- **启动目录自愈**：`api` 启动自动幂等建索引、补齐缺失菜单与 API 目录、初始化默认经营主体、清理退役模块残留（支持 `-migrate-only` 与 `-skip-init-indexes`）。

## 9. MongoDB 集合速查（现行共 33 个，含 2 个历史兼容集合）
- **系统类（10）**：`system_init` `company` `operating_entity` `user` `role` `role_menu` `menu` `api` `department` `image`
- **伙伴与版本（6）**：`customer` `supplier` `carrier` `supplier_transaction` `carrier_transaction` `app_version`
- **物料类（5）**：`material` `material_price` `material_quote` `customer_material_delivery` `material_delivery_rebuild_task`
- **单据与审计（7）**：`inbound_receipt` `outbound_order` `outbound_material` `plan` `order_revision_log`；历史只读/删老单兼容保留 `inbound_receipt_receive` `inventory`
- **财务票据（5）**：`customer_transaction` `customer_acceptance` `customer_invoice` `supplier_invoice` `invoice_opening_balance`
- *(已物理移除 5 个集合：`warehouse`、`warehouse_zone`、`warehouse_rack`、`warehouse_bin`、`material_category`。)*

索引分布在 `api/internal/svc/{serviceContext,indexes,customer_documents,operating_entity,app_version}.go`。MongoDB **必须是副本集**（强依赖多文档事务）。
