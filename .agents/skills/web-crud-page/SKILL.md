---
name: web-crud-page
description: 正时 WMS 管理后台（web/，Vue 3 + Element Plus + TypeScript）的列表页、表单弹窗、接口封装和按钮权限的标准写法。在 web 中新增或修改业务页面、对接新的后端接口、配置菜单和按钮权限时使用。不适用于 App/ 或 WindowsApp/。
---

# Web 业务页面开发（web/）

技术栈：Vue 3.5（`<script setup lang="ts">`）、Element Plus（全局注册）、Pinia、axios、Vite。命令在 `web/` 下执行，包管理器用 pnpm。

## 1. 一个业务模块对应的文件（以承运商为例）

| 文件 | 职责 |
|---|---|
| `src/api/<模块>/types.ts` | 请求和响应的 TS 类型，**字段名与后端 `.api` 的 json tag 一一对应**（snake_case） |
| `src/api/<模块>/index.ts` | 接口函数，以 `req` 开头，路径集中写在 `enum API` 中 |
| `src/views/<目录>/<模块>/index.vue` | 列表页：查询表单、表格、分页、弹窗调度 |
| `src/views/<目录>/<模块>/components/Item.vue` | 新增和编辑表单 |
| `src/views/<目录>/<模块>/components/Status.vue` | 状态修改 |
| `src/enums/<模块>.ts` | 下拉选项等前端枚举 |

参考实现：`src/views/business_partner/carrier/`、`src/api/carrier/`。

## 2. 接口封装

```ts
import request from "@/utils/request.ts";
import {baseResponse} from "@/api/types.ts";

enum API {
  CARRIER_URL = '/carrier',
  CARRIER_STATUS_URL = '/carrier/status',
}
export const reqCarriers = (req: CarriersRequest) =>
  request.get<any, CarriersResponse>(API.CARRIER_URL, {params: req});
export const reqAddOrUpdateCarrier = (data: CarrierRequest) =>
  data.id.trim().length === 0
    ? request.post<any, baseResponse>(API.CARRIER_URL, data)
    : request.put<any, baseResponse>(API.CARRIER_URL, data);
```

- `request` 的响应拦截器已经返回了 `response.data`，所以得到的就是 `{code,msg,data}`。
- **后端 HTTP 状态码始终是 200**，成功与否要看 `res.code === 200`，失败时用 `ElMessage.error(res.msg)` 提示。拦截器只处理 HTTP 层的错误。
- 分页响应的结构是 `data: {total, list}`；分页参数 `page` ≥ 1，`size` 在 5 到 100 之间（与后端的 validate 规则一致）。
- 时间字段是 Unix 秒，显示时用 `TimeFormat`（`@/utils/time.ts`）。图片地址拼接 `import.meta.env.VITE_OSS_DOMAIN`。

## 3. 列表页骨架（index.vue）

```ts
const initQuery = () => <CarriersRequest>{page: 1, size: 10, name: ''}
const loading = ref(false)
const query = ref<CarriersRequest>(initQuery())
const list = ref<Carrier[]>([])
const total = ref(0)

const getList = async () => {
  loading.value = true
  try {
    const res = await reqCarriers(query.value)
    if (res.code === 200) { list.value = res.data.list ?? []; total.value = res.data.total }
    else { list.value = []; total.value = 0; ElMessage.error(res.msg) }
  } finally { loading.value = false }   // 新代码要加 try/finally，避免请求异常后 loading 一直不结束
}
// 弹窗调度：action = 'add' | 'edit' | 'status'，visible/title 控制 el-dialog
// 子组件 emit('success') 后执行 getList() 并关闭弹窗；emit('cancel') 只关闭弹窗
onMounted(getList)
```

模板结构：查询区 `el-card`（`v-auth` 控制整卡）→ 数据区 `el-card`（新增按钮 + `el-table border stripe` + `el-pagination`）→ `el-dialog`（`draggable`、`:close-on-click-modal="false"`，子组件用 `v-if="visible && action==='add'"` 保证每次打开都重新挂载）。

- 删除通常是"把状态改为删除"（PATCH `/status`），用 `el-popconfirm` 包住按钮做二次确认。
- 状态标签颜色用 `statusType()` 映射到 `el-tag` 的 type。

## 4. 表单组件（Item.vue）

- `const form = ref<Carrier>(JSON.parse(JSON.stringify(props.carrier)))`：深拷贝 props，避免编辑时直接改到表格中的行数据。
- `rules` 用 `reactive<FormRules>`，提交前执行 `await formRef.value?.validate()`。
- ⚠️ 历史代码中 trigger 写成了 `'blue'`，属于拼写错误。新代码一律写 `['blur', 'change']`。
- 前端校验规则要与后端 `.api` 中的 `validate` 一致（必填、长度、`oneof` 选项），以后端为准。
- 提交成功：`ElMessage.success(res.msg); emit('success')`；失败：`ElMessage.error(res.msg)`。提交期间给按钮设置 `loading`，防止重复提交。

## 5. 菜单、路由与按钮权限

- **页面路由**由后端菜单动态生成：在 Web「菜单管理」中新增菜单（`type=1`），`component` 填写相对 `src/views` 的路径且不带 `.vue`，例如 `/business_partner/carrier/index`。`dynamicRouter.ts` 会把它映射为 `/src/views${component}.vue`。
- **按钮权限**：在「菜单管理」中，在该菜单下新增按钮（`type=2`），并填写 `meta.perms`。命名规则为 `<一级目录>:<模块>:<动作>`，例如 `business_partner:carrier:add`，常用动作有 list/add/edit/status/delete。然后在「角色管理」中给角色分配这些菜单和按钮。
- 页面中的用法：
  - 按钮：`<perms-button perms="business_partner:carrier:add" :type="Types.primary" :size="Sizes.small" :plain="true" @click="add"/>`。不传 `text` 时，按钮文字和图标取自后端配置。
  - 区块：`v-auth="'business_partner:carrier:list'"`，无权限时会移除对应 DOM。
- 前端按钮权限只控制是否显示，真正的鉴权在后端 casbin，所以对应接口也要在「接口管理」中登记并授权。

## 6. 约束与已知问题

- 不要再新增 `index2.vue` 这种平行版本的页面，直接在原页面上迭代。
- 业务枚举优先放在 `src/enums/`，不要放进 `.env`。
- 新代码尽量少用 `any`；类型断言初始化（如 `<T>{}`）只能用于表单初始值。
- `src/utils/menu.ts` 中的 `pageTitles` 等内容是为了兼容旧菜单数据而加的，新增菜单不要依赖它，应该在后端把菜单数据配置正确。
- 改完要执行 `pnpm test` 和 `pnpm run build:prod`（其中包含 typecheck）。
- 如果改动的接口 WindowsApp 和 App 也在用，要提醒用户评估三端的兼容性。
