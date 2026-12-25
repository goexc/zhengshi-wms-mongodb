---
name: uniappx-mobile-dev
description: 正时 WMS 移动端（App/，uni-app x VDOM + .uvue/UTS + Vue 3.5 + @cool-vue/unix + Tailwind 3.4）及 Android 离线原生打包（android/ + pack-android.ps1）的开发架构、UTS/uvue/Android 避坑红线、4-Tab 主壳、扫码与整包 APK 升级、四道静态与单测门禁及发版流程。在 App/ 或 android/ 中开发页面/服务/组件、排查 UTS 编译或 Android 真机问题、升级移动端版本或执行 Android 离线打包时使用。优先级高于全局 uniapp-x skill；不适用于 web/、api/ 或 WindowsApp/。
---

# 移动端开发与 Android 离线打包（App/ + android/）

命令默认在 `App/` 目录执行（离线打包脚本在仓库根目录）。本 Skill 与全局 `uniapp-x` 冲突时，**一律以本 Skill 为准**。

## 1. 技术栈与配置真源
- **核心栈**：`uni-app x`（VDOM 模式，主目标 `APP-ANDROID`，`.uvue` + UTS）、Vue `3.5`、Vite `6.3`、`@cool-vue/unix`（Cool UI）、Tailwind CSS `3.4`（`preflight: false`，`blocklist: ["block", "grid", "transition", "resize"]`，因原生仅支持 `flex`/`none`）、Sass `1.77.8`、`pnpm@10.15`、Node `22`（单测依赖 `stripTypeScriptTypes`）。
- **视觉与样式隔离**：`App/manifest.json` 启用 `styleIsolationVersion: "2"`；`App/App.uvue` 强制浅色主题（`setTheme("light")`），全局样式在 `App/styles/wms.scss`（「青岚山谷」主色 `#00a86b`，大字模式由根节点 `.wms-large` 切换）。
- **版本与身份唯一真源**：`App/manifest.json`（`appid: "__UNI__F188260"`、Android 包名 `uni.app.UNIF188260`、`versionName`、`versionCode`），同时同步 `App/package.json` 的 `version`。
  - `App/config/index.ts` 使用占位符，由 `App/vite.config.ts` 的 `wms-manifest-meta-inject` 在编译期自动从 `manifest.json` 注入，**不要手写版本号到 `config/index.ts`**。
  - API 基地址在 `App/config/endpoints.ts`（`https://wmsx.api.goexc.cn:1443`，无 `/api` 前缀）；打包期可通过 `wms-target-env-inject` 非侵入注入测试环境地址。

## 2. 目录架构与 4-Tab 主壳模式
| 目录/文件 | 职责 |
|---|---|
| `App/.cool/{service,store,router}/index.ts` | WMS 深度定制的请求、登录态/权限/会话修订号 `revision`、路由核心（虽 `.gitignore` 忽略 `.cool/` 新文件，但这批核心文件已入库，修改需谨慎） |
| `App/services/*.ts` | 纯 TS 业务服务层（请求调用、UTS 类型安全归一化、纯逻辑，便于 Node 单测直接回归） |
| `App/types/*.ts` | 具名 `type`/`interface` 定义 |
| `App/components/wms/*.uvue` | 统一页面壳 `Page.uvue`、`TabPanel.uvue`、4 个主面板（`HomePanel`/`OutboundOrderPanel`/`MaterialPanel`/`MyPanel`）与弹窗选择器 |
| `App/pages/` | 22 个页面（全部 `navigationStyle: "custom"`，无分包）；`pages/index/home.uvue` 以 `<swiper :duration="0">` 承载 4 主面板并按权限动态过滤、懒挂载 |
| `App/utils/` | `wms-format.ts`（UTC+8/金额/数量/客户简称）、`material-image.ts`、`main-tabs.ts`（安全回跳白名单）、`popup-back.ts`、`app-version.ts`、`file-sha256.ts`、`android-install.ts`、`wms-display.ts` |

- **弹窗提升（Hoisted Pickers）**：`home.uvue` 将 `CustomerPicker`、`MaterialModelSelect` 提升到 `<swiper>` 外（`:popup-only="true"`）防裁切，弹窗打开时通过 `subscribePopupBack` 禁用 swiper 滑动并隐藏悬浮底栏。
- **下拉刷新条件编译**：`pages.json` 中的 `"enablePullDownRefresh": true` 必须包在 `// #ifndef APP` 中（APP 端由 `cl-page`/`scroll-view` 内置 refresher 处理）。

## 3. 请求、鉴权、日期、经营主体与权限约定
- **请求封装（`App/.cool/service/index.ts`）**：
  - `Authorization` 传**原始 JWT（不带 `Bearer ` 前缀）**；公开路径仅 `/auth/login`（`/app/version/check` 由 `services/update.ts` 独立调 `uni.request` 发起）。
  - 强校验 `HTTP 2xx` 且 `body.code == 200`；仅 `/account/menu` 将 `204` 映射为空权限；非登录接口遇到 HTTP 或业务 `401` 触发 `user.logout()`。
  - **会话与查询竞态防护**：请求层捕获 `token` + `user.revision.value`，回调时会话已变更即丢弃；列表页维护递增 `sequence` 丢弃慢响应；监听 `wms.session.changed` 全局事件清空全部状态（其他事件：`wms.permissions.ready`、`wms.outbound.changed`、`wms.material.changed`、`afterLogin`）。
- **图片上传与预览**：统一用 `services/upload.ts` 的 `uploadScopedImage(filePath, scope)` 上传到 `/images`（`files` 字段，如 `scope = "outbound_receipt"`，最多 10 张，超时 60s）；列表缩略图后缀 `_148x148`（SVG 除外），预览与保存相册用原图。
- **日期与经营主体**：
  - 所有日期展示和计算强制按 **UTC+8（`+8*3600` 秒）**（`utils/wms-format.ts`）；`cl-select-date` 统一 `value-format="YYYY-MM-DD" label-format="YYYY-MM-DD"`；出库报表直接传 `YYYY-MM-DD` 并用 `outboundDateTimestamp` 防无效日期回滚。
  - 经营主体通过 `services/operating-entity.ts`（`GET /operating-entity/options?status=active`）拉取，展示优先 `short_name` 否则 `name`。
- **权限与价格隔离**：
  - 模块级 `user.canAccess(feature)` + 按钮级 `user.hasPermission(code)`，页面壳 `WmsPage` 支持 `:required-permission`。
  - 价格可见权受 `outbound:price:view` / `outbound:order:finance_approve` / `outbound:order:revise` / `outbound:order:fast` 严格控制；**仓管/送货角色隐藏所有单价与金额，签收页不出现价格字段**；签收与改单新增物料**默认留空不预填 `1`**。
  - 401 回跳仅允许命中 `SAFE_RETURN_ROUTES` 白名单且二次验权。

## 4. UTS / uvue / Android 必守红线（由校验脚本与 15 套测试硬锁）
1. **禁止内联对象数组类型**：`{ id: string }[]` 必须提取为具名 `type`/`interface`（`validate:uts` 拦截）。
2. **页面生命周期写法**：禁止从 `@dcloudio/uni-app` 导入 `onLoad`（全局函数直接使用）；`onLoad` 参数**必须**声明类型为 `UTSJSONObject`。
3. **UTS Kotlin 空安全**：`charCodeAt()` 参与运算前必须 `?? 0`；`Promise.catch` 回调参数必须声明为 `any | null`（严禁裸写 `any`）；接口响应统一走 `parseToObject()` + 强类型字段 helper，空数组显式断言 `[] as T[]`。
4. **Style Isolation v2**：所有自定义组件（`components/wms/*.uvue`、`PartnerList.uvue`）必须声明 `defineOptions({ styleIsolation: "app" })` 才能复用 `wms.scss` 类。
5. **页面壳与滚动红线**：业务页必须包在 `WmsPage`（或 `PartnerList`/4 主面板，dialogPage 除外）内；**业务页和 `WmsPage` 禁止手写 `<scroll-view>`**，页面禁止 `disableScroll: true`。
6. **弹窗返回键契约**：模板含 `cl-popup`/`cl-select`/`cl-select-date`/`cl-action-sheet`/`cl-confirm`/`cl-cascader`/`cl-calendar-select`/`CustomerPicker`/`MaterialModelSelect` 的页面，**必须**实现 `onBackPress(() => dismissActivePopup(route))` 并在 `onUnload` 调用 `clearPopupBackForPage(route)`。
7. **Android 触摸事件陷阱**：在非 `/* #ifdef H5 */` 区域**严禁**对祖先容器写 `pointer-events: none`（uni-app x Android `UniView.dispatchTouchEvent` 会直接吞掉子按钮点击）。
8. **Cool UI props 与 Storage 陷阱**：`cl-button` 警示色为 `type="warn"`（非 `"warning"`）且不支持 `plain`（改用 `text border` 或 `type="light"`）；`uni.getStorageSync` 缺失键返回 `""` 而非 `null`，读对象参数前必须用 `isObject()` 校验。
9. **Android SHA-256 校验陷阱**：uni-app x Android 的 `getFileInfo` 不支持 `sha256`（报 `1300022`），文件验签统一走 `utils/file-sha256.ts`（Android 原生 `java.security.MessageDigest("SHA-256")` 在 `UTSAndroid.getDispatcher("io")` 流式计算并切回 `"main"` 线程）。
10. **禁止引用已退役仓储路由**：源码和 `pages.json` 严禁出现 `/pages/inventory/task/`、`/pages/inventory/container/`。

## 5. 扫码查单与整包 APK 升级
- **扫码查单**：`OutboundOrderPanel.uvue` 调 `uni.scanCode`（`qrCode`/`barCode`），经 `extractScanOrderCode` 解析 JSON/URL/文本并走 `getExactOutboundOrder` 分页精确匹配；权限被拒时引导 `uni.openAppAuthorizeSetting({})`。
- **整包 APK 升级（`services/update.ts`，VDOM 不支持 wgt 热更）**：
  - `onLaunch` 恢复本地强更门禁 `wms.update.forceGate` 防离线绕过；`onShow` 自动续装与节流检测（30min 节流，可选更新点暂不更新 24h 冷却）。
  - 仅信任同源 HTTPS `/app/version/download` 链接，先验服务器 64 位 `sha256`；下载到 `${uni.env.CACHE_PATH}/wms-update-v<versionCode>.apk` 后校验精确字节大小与原生 `SHA-256`；校验 API 26+「安装未知应用」权限后调 `uni.installApk`，失败提供 `openWeb()` 系统浏览器兜底。

## 6. 校验门禁、Android 离线打包与发版
### 6.1 开发验证（改完必跑）
```powershell
# 在 App/ 目录执行全部 4 道门禁
pnpm run validate:uts
pnpm run validate:sfc
pnpm run validate:integration
pnpm test
# 若改动 services/ 或 types/，在仓库根目录运行跨端契约校检
node scripts/verify-contracts.mjs
```

### 6.2 Android 离线打包与上线（仓库根目录）
- 原生工程在 `android/uniappxnativepackage/`（Gradle 8.14.3 / AGP 8.12 / Kotlin 2.2 / `compileSdk 36` / `minSdk 21` / `arm64-v8a` + `armeabi-v7a`）。`uniappx/src/main/{java,assets/apps}` 与插件 `src/main/java` 由脚本 `robocopy /MIR` 覆盖生成，**不要手改生成目录**。
- 签名证书保存在 `.gitignore` 忽略的 `certs/App/`（DPAPI 加密凭据）；严禁把密钥库或密码提交到 git。
- 打包命令（交互向导直接运行 `pack-android.bat`；CLI 非交互如下）：
  ```powershell
  .\pack-android.bat --target-env prod --env release --use-cert --validate --no-pause
  ```
  脚本内置 7 阶段流程与 3 道安全门禁（ZIP/DEX 完整性、`apksigner` 证书 SHA-256 与密钥库逐字节一致、`aapt2` 包名/版本/`debuggable`/ABI 核对），以及 Windows 低虚拟内存自动降级保护；最终产出 `App/unpackage/release/apk/ShuangxiWMS-Android-<ver>-build<code>.apk` 与清单 `.json`。
- **上线发布**：按 `AGENTS.md` 升级 `App/manifest.json` + `App/package.json` 版本号 → 打包产出同签名 APK → 在 Web 管理后台「移动端版本管理」（`/acl/app_version`）上传 APK 并发布为 `published`（异常可一键 `disabled` 下架）。
