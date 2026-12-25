---
name: web-crud-page
description: 正时 WMS 管理后台（web/，Vue 3.5 + Element Plus 按需注册 + Pinia 4 + Vue Router 5 + TypeScript 7 / vue-typecheck + Vite 8 + ESLint 10 + Stylelint 17）的业务页面、三步向导、正时账簿双模 UI 体系、全局组件、接口拦截器、YYYY-MM-DD 日期与数值精度、经营主体接入、菜单按钮权限及 13 项契约测试规范。在 web 中新增或修改业务页面、样式、组件、接口封装、菜单权限时使用。不适用于 App/ 或 WindowsApp/。
---

# Web 管理后台开发（web/）

命令均在 `web/` 目录执行，强制使用 **pnpm 12**（`preinstall.js` 拦截 npm/yarn）与 Node 22/24/26+。

## 1. 当前技术栈与工具链红线
- **框架与构建**：Vue `3.5`（`<script setup lang="ts">`）、Element Plus `2.14`、Pinia `4.1`（`pinia-plugin-persistedstate` 用 `pick`）、Vue Router `5.4`（**导航守卫用返回值，不再调用 `next()`**）、Vite `8.3`（Rolldown 分包：`vendor-excel`、`vendor-ep`、`vendor-ep-icons`、`vendor-qrcode`、`vendor-vue`）、Sass（modern API，全局注入 `@use "@/styles/variable.scss" as *;`，新代码一律用 `@use`）。**未安装 Tailwind，已彻底移除 ECharts**。
- **TypeScript 7 隔离桥接**：根工程 `typescript@7.0.2`；通过 workspace 包 `@zhengshi/vue-typescript`（`tooling/vue-typescript/`）提供 `vue-typecheck`（`vue-tsc` + `typescript-native-bridge` tsgo）和 `@zhengshi/vue-typescript/eslint`。升级 TS7 时必须与 `typescript-native-bridge` 同步（`scripts/typecheck-toolchain.test.mjs` 强校验）。
- **Element Plus 按需显式注册（硬红线）**：`src/main.ts` 已移除全量引入，全部组件在 **`src/plugins/element-plus.ts`** 显式注册并导入 CSS。**在模板中使用任何新的 `<el-*>` 组件时，必须同步在该文件登记组件及样式**，否则 `pnpm test` 的 `element-plus-ondemand.test.mjs` 直接失败。图标在登录前仅注册 `Lock`/`User`，登录后通过 `ensureElementPlusIconsRegistered()` 按需全量加载。
- **重量级依赖按需懒加载**：导出 Excel 使用动态 `import("exceljs")`（见 `outbound/report/index.vue`、`inbound/report/index.vue`），避免打入入口首屏 chunk。

## 2. 目录布局与全局复用组件
| 位置 | 职责 |
|---|---|
| `src/api/<模块>/{index,types}.ts` | `enum API` + `req*` 函数 + 与后端 `.api` `snake_case` 一一对应的 TS 接口 |
| `src/views/<分组>/<模块>/index.vue` | 主业务页（推荐以 `views/acl/operating_entity/` 或新版 `views/business_partner/carrier/` 为标准 CRUD 参考） |
| `src/views/<分组>/<模块>/components/*.vue` | 弹窗表单、向导步骤、详情凭证；复杂规则可抽同级 `rules.ts` |
| `src/enums/<模块>.ts` | 与后端 `.api` `oneof` 严格对齐的枚举（受 `scripts/verify-contracts.mjs` 核验） |
| `src/utils/` | `request.ts`、`authSession.ts`、`time.ts`、`number.ts`、`rmb.ts`、`menu.ts`、`enum.ts`、`name_encrypt.ts` |

- **13 个全局注册组件**（`src/components/index.ts`，直接可用免 import）：
  - 页面与导航：`<ListPage>`（标准列表页壳，含 `#filter` / `#toolbar` / `#toolbar-right` / 默认表格槽 / `#pagination`）、`<Pagination>`
  - 权限按钮：`<PermsButton>`（表格行内操作优先加 `link` 轻量模式）、`<PermsLink>`
  - 业务控件：`<OperatingEntitySelect>`、`<QuantityInput>`、`<MoneyText>`、`<VoucherStamp>`、`<ImageUpload>`（支持 `fileMode` 与受控 `scope`，20MB 上限）、`<SvgIcon>`、`SupplierPageItem`、`SupplierListItem`、`CarrierPageItem`
- **常用局部共享组件**：`RecentFrequentCustomersCard`、`RecentFrequentSuppliersCard`、`MaterialSelectStep`、`MaterialModelRemoteSelect`、`MaterialPickerDialog`、`DocumentLockDialog`。
- **活跃 vs 退役模块**：已下线四级仓储、库存管理、产品占位、数据大屏、账户中心（密码修改迁至顶栏 `ChangePasswordDialog.vue`）及旧 `/outbound/{fast,order,receipt2}`。不要再新增 `index2.vue` 平行页面。

## 3. 接口封装与拦截器约定
```ts
import request from "@/utils/request.ts";
import type { baseResponse } from "@/api/types.ts";

enum API {
  LIST_URL = "/operating-entity",
  STATUS_URL = "/operating-entity/status",
}
export const reqList = (params: QueryReq) =>
  request.get<any, ListResp>(API.LIST_URL, { params });
```
- `request.ts` 响应拦截器返回 `response.data`（`{code, msg, data}`），且**已统一拦截 HTTP 401、HTTP 200 `{code: 401}` 及 JSON Blob 401**，调用 `handleSessionExpired()`（800ms 防抖清会话并带 `redirect` 跳登录，reject `axios.CanceledError("SESSION_EXPIRED")`）。
- HTTP 409 透传冲突提示；502/503/504/超时均提示「请核对操作结果」，高风险财务/单据写操作须配合 `submitting` 锁与幂等键（`document-utils.ts` 的 `operationKey`）防重复提交。
- 业务成功仍须检查 `res.code === 200`；长耗时或上传接口显式覆盖 `timeout`（如重算 `120000`、APK 上传 `300000` + `onUploadProgress`）；文件下载加 `{ responseType: "blob" }`。
- 图片地址拼接 `import.meta.env.VITE_OSS_DOMAIN`；PDF/OFD/文档等附件按原文件地址打开下载，不追加缩略图后缀。

## 4. 日期、数值精度与经营主体约定（强校验）
- **日期参数（`scripts/rmb.test.mjs` 强约束）**：
  - **所有业务自然日请求参数统一为 `YYYY-MM-DD` 字符串**；表单 `<el-date-picker type="date">` 一律写 `value-format="YYYY-MM-DD"`，**全库禁止对 `type="date"` 使用 `value-format="X"`**；区间筛选拆分为开始/结束两个独立日期框。
  - 后端返回的 Unix 秒统一经 `src/utils/time.ts` 按 **Asia/Shanghai（UTC+8）** 格式化和运算（`TimeFormat`、`DateFormat`、`beijingStartOfDayUnix`、`parseBeijingDateStartUnix` 等）。
- **数量与金额精度（`scripts/number-format.test.mjs` 强约束）**：
  - 数量展示用 `formatQuantity()`（整数省略小数点和尾 0，小数最多 3 位去尾 0）；录入统一用 `<QuantityInput>`（禁止对 `el-input-number` 设固定 `:precision`）。
  - **出入库新建明细行 `quantity` 必须初始化为 `undefined`**（严禁默认填 `1`），提交前显式校验空数量。
  - 金额运算用 `number-precision`（`NP.plus`/`NP.times`/`NP.round`）；黄联凭证/报表/核价统一 3 位小数（`formatDecimal3` / `formatMoney3` / `formatUnitPrice3`），金额展示用 `<MoneyText>`（`DIN` + `tabular-nums`，往来余额常用 `:precision="4"`），人民币大写用 `amountToChineseUppercase()`（`src/utils/rmb.ts`）。
- **经营主体接入**：统一使用全局 `<OperatingEntitySelect>`（带内存缓存与变更自动失效）：
  - 查询筛选区：传 `status="all"`、`placeholder="全部经营主体"`。
  - 表单新建/编辑：传 `:auto-select-default="!form.id"` 与 `:fallback-name="form.operating_entity_name || form.operating_entity_short_name"`，兼容展示已停用的历史主体。

## 5. 正时账簿双模 UI、列表页与三步向导
- **视觉设计系统（`src/styles/`）**：
  - 入口顺序：`reset.scss` → `tokens.scss` → `element-override.scss` → `voucher.scss` → `finance-voucher.scss` → `utilities.scss`。
  - **双模主题**：默认「日间案台」（深松墨绿侧栏 `#18342b` + 淡灰白案台 `#f3f5f4` + 账簿靛蓝主色 `#1b56a8`）与「护眼夜间」（`html.dark`，由 `useSettingStore` 管理）。新增样式**必须使用 `--zs-*` / `--el-*` CSS 变量**，严禁写死亮色背景/边框导致暗黑模式对比度失真。
  - **凭证样式**：出入库黄联凭证与对账报表复用 `voucher.scss`；承兑/销项/进项详情复用 `finance-voucher.scss`（`.zs-fv-sheet`）+ `<VoucherStamp>`；常用间距/布局/等宽数字 `.zs-num` 见 `utilities.scss`。
- **标准列表页骨架**：使用 `<ListPage>` + `<Pagination>`；表格操作列优先 `<perms-button link ... />`；删除确认用 `el-popconfirm`；弹窗 `el-dialog` 必加 `draggable`、`:close-on-click-modal="false"`，子组件用 `v-if="visible && action === '...'"` 保证每次重新挂载。
- **表单校验**：深拷贝 props 初始化表单；`rules` 使用 `reactive<FormRules>`，trigger 统一 `["blur", "change"]`；提交前 `await formRef.value?.validate().catch(() => false)` + `submitting` 防重入锁。
- **三步引导向导模式**：开单/签收/入库向导（`Dispatch.vue`、`FastOutbound.vue`、`QuickInbound.vue`、`FastInbound.vue`）遵循「选往来单位（含近 5 天高频卡片）→ `<MaterialSelectStep>` 选物料 → 填数量/单价/附件提交」三步流，状态标签页默认首项为「全部单据」（`all`）。

## 6. 菜单动态路由与按钮权限
- **页面路由**：在「菜单管理」配置 `type=1`，`component` 填相对 `src/views` 且不带 `.vue` 的路径（如 `/acl/operating_entity/index`）；`dynamicRouter.ts` 兜底挂载 `/home` 路由。`src/utils/menu.ts` 负责标题兜底、`/finance` 紧跟 `/business_partner` 排序、过滤退役菜单与历史路径归一化。
- **按钮权限**：`type=2` 配置 `meta.perms`（`<目录>:<模块>:<动作>`）。模板用 `<perms-button perms="..." link @click="..." />` 或 `v-auth="'...'"`（支持数组 AND）；复杂多权限页（如出/入库单）用 `authStore.authButtonListGet` 构造 `permSet` 计算组合能力（如价格列隔离）。前端仅控展示，后端须同步配置 Casbin API 授权。

## 7. 验证门禁（改完必跑）
```powershell
pnpm run lint            # ESLint 10 Flat Config（历史文件未全量格式化，重点核查本次改动文件零报错）
pnpm test                # 13 个 node:test 契约测试（含按需注册、TS7 工具链、日期、精度、权限、删单、财务票据）
pnpm run build:prod      # 先跑 vue-typecheck + tsc，再执行 Vite 8 生产打包
```
若改动了 `src/api/` 或 `src/enums/`，必须在仓库根目录补跑 `node scripts/verify-contracts.mjs`，并提醒用户核对 `App/` 与 `WindowsApp/` 兼容性。
