# 正时 WMS Windows 原生客户端（v3.7.1）

基于 **.NET 10 (LTS) + WPF + WPF-UI + CommunityToolkit.Mvvm** 打造的 Windows 原生桌面客户端，直连正时 WMS 线上 API（`https://wmsx.api.goexc.cn:1443`，支持 `ZHENGSHI_WMS_API_BASE_URL` 覆盖）。已完成与 Web 管理后台 9 大业务域、20 个业务页面的全量功能对齐。

> 旧版 Go + `lxn/walk` v2.2.0 已完整归档至 Git 标签 `windowsapp-v2-walk-final`。

## 已实现范围

- **A5 送货单打印列宽与表头优化（v3.7.1）**
  - **表头与列宽比例统一调整**：首列由「序」更名为「序号」，将「物料名称」由 `22%` 缩减至 `16%`、「单位」由 `7%` 缩短至 `5%`，节省的 `8%` 宽度补贴至「规格」列（`17% → 25%`），并收紧居中单元格水平内边距，确保 A5 横向（A5R）与 A5 纵向表头清晰完整且与 Web 端完全对齐
- **出入库纸单一体化重构与防变形窗口尺寸（v3.7.0）**
  - **出库单与入库单经典黄底蓝线一体化纸单流**：全面参照 Web 端 `outbound/receipt` 与 `inbound/receipt` 重构，移除旧版「主表 + 底部详情」拆分，直接呈现完整纸质黄联单据（含虚线撕边工具栏、逐单互斥操作按钮、三列抬头、倾斜印章、单号二维码、蓝线元数据区、内嵌 8/9 列物料明细表、现场改数/新增标记、未定价标红、合计与人民币大写行、备注与三列签认栏、回单附件缩略图点开定位大图及右侧竖排联次边注），并严格隔离无价格权限视图
  - **出库单默认「全部单据」置首位与 `/outbound/page2` 接入**：队列顺序调整为「全部单据 → 待签收（已出库）→ 待核价 → 已签收」，单次分页请求直接携带物料明细；顶部常驻快捷单选行与 4 列筛选栅格，保留 USB 扫码枪单号框回车定位连扫
  - **防变形主窗口尺寸策略**：设置默认启动尺寸 `1480 × 920`、最小尺寸 `1280 × 760`（小屏/高 DPI 缩放自动贴合 `WorkArea` 并居中，老版本过小窗口配置自动升级），纸单画布内设 `MinWidth="960"` 防挤压兜底
- **权限管理与系统配置全量闭环（v3.6.0 Phase 6）**
  - **用户管理（`/acl/user`）**：支持姓名/手机号检索与分页、账号新增/编辑（新增固定初始启用态，所属部门树形选择，多选启用角色去重防报错）、快捷角色分配（`PATCH /user/roles`）、管理员强制重置密码（`PATCH /user/password` 并踢下线）、启用/禁用切换与软删除（`PATCH /user/status`）
  - **角色管理（`/acl/role`）与三态权限树**：支持角色分页/增改/启停/软删，内置通用三态级联权限树引擎 `TriStateCheckTree<T>` 驱动「分配菜单与按钮权限（`/role/menus`）」与「分配后端 API 权限（`/role/apis`）」（回显仅勾选叶子防误勾兄弟项、提交自动包含全选叶子与半选父目录、支持关键词实时路径过滤）
  - **菜单管理（`/acl/menu`）、接口管理（`/acl/api`）与部门管理（`/acl/department`）**：统一复用 `TreeTableAdapter<T>` 实现树形展开/折叠与父子增删改；完整序列化 go-zero 非 `optional` 字段；接口树客户端自动按 `sort_id` 递归排序并严格限定 `GET/POST/PUT/PATCH/DELETE` 合法方法且删除前拦有子项模块；部门编辑自动防环过滤自身及子孙节点
  - **经营主体管理（`/acl/operating_entity`）**：支持关键词/状态/纳税人类型筛选、工商与开户行档案维护、原子切换默认主体（`PATCH /operating-entity/default`）、停用与软删保护（默认主体禁停禁删，停用主体禁设默认，8 张业务表引用拦截）
  - **客户端版本管理（`/acl/app_version`）**：支持 Android 移动端与 Windows 桌面端安装包维护、基于 `ProgressStreamContent` 的 **5 分钟流式大文件上传与实时百分比进度条**（`POST /app/version/upload?platform=`）、Android APK 自动解析 `package`/`versionName`/`versionCode` 与编辑态版本号防错拦、发布前服务端哈希复验上线与紧急下架、磁盘保留策略展示、浏览器直下校验与 **Android 扫码下载二维码弹窗**（支持复制链接、复制 SHA-256 与导出 PNG）
- **物料档案、客户新料报价、计划与素材图库（v3.5.0 Phase 5）**
  - **物料管理（`/material/list`）**：支持名称/型号/规格 + 折叠工艺属性精确筛选（材质/表面处理/强度等级）、选中行工艺元信息条、升级后的客户历史定价管理弹窗（支持删除客户参考单价并保护初始无客户单价）、新增/编辑弹窗（对接素材库选择与本地直传、仅新增态提供初始参考单价）
  - **客户新增物料报价（`/material/quote`）**：双视图支持「客户首次交付跟踪（`GET /material/new_delivery`）」与「报价单台账（`GET /material/quote`）」；报价核算弹窗内置 9 大成本分组 × 26 项默认明细（支持组内增删自定义项）、详细/简单双模式、销售利润率 `利润 ÷ (成本 + 利润)` 实时试算、税率快捷预设与最终覆盖价，完整闭环保存草稿 → 提交报价 → 转最终定价（同步客户参考单价）→ 作废，以及 UTF-8 BOM CSV 单张/批量导出（自动识别 HTTP 200 JSON 业务错误）与后台重建任务 3 秒防重入轮询 + 任务历史记录弹窗
  - **计划管理（`/plan`）**：支持执行状态筛选、采购/生产双类型（强制对应供应商/客户必填校验）与复用全库物料选择器、严格单向状态机（`执行中 → 已完成`，已完成只读归档）、适配 50 条分页上限与 `DELETE /plan` JSON Body 协议
  - **素材管理（`/image`）与通用图片选择器**：公共素材库卡片网格分页浏览与名称检索、多图逐张上传、原图高清预览、一键复制完整 COS URL（`IClipboardService`）与受 14 张业务集合引用保护的删除，以及可供物料与单据复用的 `ImageLibraryPickerWindow`（支持 `scope` 隔离与上传直选）
- **往来管理与客户财务全闭环（v3.4.0 Phase 4）**
  - **客户管理（`/business_partner/customer`）**：支持名称/编号/经营主体/负责人/手机/Email 筛选、4 位小数应收与贷项余额展示、工商档案新增/编辑（个人客户动态切换身份证号码、新增支持录入期初应收、默认计税与经营主体绑定）、状态变更与防误删校验、设置已对账截至日期（期间关账锁）、**120s 全量重算应收（`POST /customer/recount`）**、客户往来流水弹窗（手工回款/退货冲减 + 防重幂等锁 + 多图回单）以及一键带参跳转该客户承兑/销项发票台账
  - **供应商管理（`/business_partner/supplier`）与承运商管理（`/business_partner/carrier`）**：支持等级（一/二/三级）与经营主体筛选、4 位小数应付/预付余额展示、档案 CRUD、状态流转与删除保护、对账截至日设置（供应商）以及通用往来流水弹窗（`+应付` / `-结款` / `手工调账` 自选方向 + `IdempotentWriteCoordinator` 异常锁态防重复记账）
  - **客户承兑（`/finance/acceptance`）、销售开票记录（`/finance/invoice`）、进项发票记录（`/finance/supplier-invoice`）**：统一财务台账支持 5 格全筛集 KPI、高级日期/税率/到期状态筛选、登记与乐观锁 `version` 编辑、2 位小数整数分 half-up 税额试算与手动校正、关联出入库单号自动锁定提示、完整操作审计历史详情单、多格式附件管理（`acceptance`/`acceptance_redemption`/`invoice`/`supplier_invoice` 独立目录，支持图片高清缩放与 PDF/OFD/Word/Excel 缓存后调用系统默认程序打开）；承兑支持「生成新回款」与「关联既有等额人工回款」双模式到账及受控撤销到账，所有创建/到账/撤销/作废均受幂等防重保护
  - **发票差额对账（`/finance/invoice-reconciliation`）**：支持「采购 / 进项发票（供应商）」与「销售 / 销项发票（客户）」双视角切换、经营主体与快捷日期预设筛选、5 格 KPI 与未定价告警、上下联动展示选中伙伴的按月时间轴明细、权限门控设置历史期初差额（支持正/零/负与乐观锁）与对账关账截点，并支持 **ClosedXML 双工作表（汇总表 + 按月明细表）Excel 导出**
- **入库全生命周期与入库报表（v3.3.0 Phase 3）**
  - **入库单管理（`/inbound/receipt`，`GET /inbound/receipt`）**：全部单据 / 待财务核价（实时角标计数）/ 已核验入账三队列切换、扫码或单号速查、入库类型/定价状态/型号/供应商/客户/我方主体/入库起止日期筛选、严格价格权限隔离（无价格权限仓管完全隐藏单价/金额/入票池列与财务操作）、二维码放大与单号复制、送货单附件查看
  - **仓库一步入库（无价，`POST/PUT /inbound/receipt`）**：适老化大字三步引导（选往来单位 → 选实收货物 → 填数量传照片），内置近 5 天高频来货供应商一键速选（`GET /inbound/receipt/recent-suppliers`）、复制历史入库单、第 2 步左右分区内置「型号 / 名称 / 规格」三项细化全库搜索与常供/常退货物切换置顶（支持整行点击选上与分页浏览）、拖拽/多选上传送货单照片（`scope=inbound_receipt`），未核价单支持修改并高亮展示财务退回原因，异常网络错误自动锁定防止重复建单
  - **财务一步带价录单（`POST /inbound/receipt/fast`）**：三步带价直达已核验入账，选择往来单位自动同步默认计税方式与经营主体，第 2 步统一采用左右分区三项细化全库搜索与整行点选，第 3 步单价框初始留空不自动预填（支持鼠标悬停选用历史单价或手动一键带入往来参考价）、承运商/独立运费/其他费用录入与防重提交锁定
  - **财务左图右表核价入账（`POST /inbound/receipt/finance-approve`）与退回待改（`POST /inbound/receipt/finance-reject`）**：复用 `ImageZoomViewer`（50%–300% 缩放/拖拽/旋转/财务补传）对照右侧明细核价，展示往来历史参考价与历史均量但不自动预填单价，支持悬停单价框查看并点击选用历史单价、计算采购应付/退货冲减与入开票池总额，未定价二次提醒确认，支持填原因退回仓管修改
  - **调价与计税修正（`PATCH /inbound/receipt/revise`）、原单修正（`PATCH /inbound/receipt/correct`）、锁定/解锁（`PATCH /inbound/receipt/lock`）**：保留原单号修正往来单位/日期/计税/明细并写入审计原因；复用通用 `DocumentLockWindow` 实现已对账/已开票/已回款锁定与解锁
  - **安全删除预览（`GET /inbound/receipt/remove-preview` & `DELETE /inbound/receipt`）与历史分批旧单只读追溯（`GET /inbound/receipt/receive`）**：一次性 `preview_token` 遇 409 或网络异常强制清空绝不自动重试，展示供应商应付/预付或客户应收/贷项删前后余额；历史分批旧单支持只读追溯且严格按权限隔离价格
  - **入库报表（`/inbound/report`，`GET /inbound/receipt/summary`）**：支持「供应商采购/外协」与「客户退货入库」双方向切换、按物料/按单据双视图、6 个快捷日期预设、总数量/合计金额/入开票池/人民币大写汇总，并严格执行 `canViewPrice` 权限隔离（有价 15 列 / 无价 10 列 `ClosedXML` `.xlsx` 导出；有价 13 列 / 无价 9 列原生 Win32 GDI+ A4 横向多页报表预览与直打）
- **出库全生命周期与出库报表（v3.2.0 Phase 2）**
  - **财务左图右表核价入账（`POST /outbound/finance-approve`）与退回重签（`POST /outbound/finance-reject`）**：左侧内置高清 `ImageZoomViewer` 支持回单缩放/平移/旋转与财务补传，右侧实时展示原发 vs 实交差异、自动拉取客户最新参考价与来源、偏离 ≥20% 告警、高于历史均量 5 倍告警、逐行含税切换、现场取消原发物料追踪，以及退回重签原因填写
  - **调价与历史价管理（`PATCH /outbound/revise` & `DELETE /material/price`）**：支持一键带入未定价物料最新有效报价（报价单优先）、查看并点击采用客户历史价、二次确认永久删除非报价单历史价
  - **原单号修正（`PATCH /outbound/correct`）与单据锁定/解锁（`PATCH /outbound/lock`）**：原单修正支持保留原单号调整客户/主体/类型/计税/明细并写入审计原因；通用 `DocumentLockWindow` 支持已对账/已开票/已回款锁定与授权原因解锁
  - **安全删除预览（`GET /outbound/remove-preview` & `DELETE /outbound`）**：删除前展示应收/核价流水条数、删除前后应收与贷项余额、库存批次恢复明细，一次性 `preview_token` 遇 409 或网络异常强制清空禁止复用
  - **出库列表增强**：待签收/待核价实时队列角标计数、定价状态筛选、承运商与费用展示、锁定标记徽章、完整状态互斥操作条及严格的价格权限隔离
  - **出库报表页（`/outbound/report`，`GET /outbound/summary`）**：支持客户模糊检索、经营主体与 6 个快捷日期预设筛选、按物料/按单据双视图切换、多单位汇总与人民币大写、未定价告警、`ClosedXML` 1:1 复刻 Web 样式 `.xlsx` 导出（黄底表头/组纵合并/汇总大写行）以及原生 Win32 GDI+ A4 横向多页报表打印预览与直打
- **动态菜单壳层、首页工作台与基础能力（v3.1.0 Phase 1）**
  - 动态二级可折叠侧边栏：与 Web 端 `GET /account/menu` 保持同一权限真源（完整对齐退役菜单清洗、排序与 `/finance` 紧跟 `/business_partner` 规则、单子项提升），支持 256px/74px 折叠持久化
  - 登录后默认进入「首页工作台 (`/home`)」（支持一键切换为默认进发货单列表），提供北京时间问候、高频作业直达（极速开单/极速签收/出库单管理）、「刚刚开单」会话回执补打条与动态授权常用账簿卡片
  - 侧栏常驻仓管高频快捷入口与快捷键（`Ctrl+H` 首页、`Ctrl+1` 发货单、`Ctrl+2` 极速开单、`Ctrl+3` 极速签收、`Ctrl+K` 全局菜单检索、`F5` 刷新）
  - 个人修改密码弹窗（`PATCH /account/password`，成功后安全注销重登）与 Windows 客户端版本自检更新（`GET /app/version/check`，SHA-256 校验下载安装）
  - 复用公共底座：`WmsHttpTransport` 分级超时传输、`IdempotentWriteCoordinator` 幂等写协调器、`MoneyPrecision` 高精度与人民币大写、`TreeTableAdapter`、`ClosedXML` 无 Office 报表导出引擎、`PaginationBar`/`FilterPanel`/`ImageZoomViewer`（滚轮缩放/拖拽/90°旋转）/`AttachmentManagerControl`
- **账号认证与会话安全**
  - 线上账号登录、记住手机号（绝不保存明文密码）、密码可见切换、线上环境醒目标识
  - Windows DPAPI（`CurrentUser`）加密保持登录（`%APPDATA%\ZhengshiWMS\session.dat`），带原子写入与 `.bak` 损坏自愈
  - 启动在线复核身份与权限菜单；HTTP/业务 `401` 自动清会话返回登录窗口
  - 安全退出（调用 `POST /auth/logout` 吊销服务端令牌，并强制清理本地缓存无缝切回登录页）
  - 单实例保护（`Local\ZhengshiWMS.WindowsApp`）与重复启动自动唤醒前置主窗口
  - **任务栏系统托盘常驻**：点击主窗口右上角「×」收起到右下角托盘继续运行（首次收起弹温和气泡提示）；左键单击或双击托盘图标均可随时打开；右键菜单提供「打开主界面」「极速开单」「极速签收」「退出登录」「彻底退出程序」，退出或系统关机时彻底清理托盘图标不留残影
  - 本地脱敏滚动日志（5 MB × 3）与全局未处理异常捕获
- **发货单工作台**
  - 支持 USB HID 扫码枪直接扫描 A5 送货单二维码回车精准查单
  - 支持待签收（已出库）/ 待财务核价 / 已签收 / 全部队列切换、客户/类型/型号/日期筛选、10/20/50 分页与主从表明细联动
  - 权限驱动展示价格列与操作入口
- **发货单 · 极速开单（`POST /outbound/dispatch` & `PATCH /outbound/dispatch`）**
  - 无单价、不扣库存不记应收，保存直达【待签收（已出库）】，未签收前随时可修改
  - 客户名称/编码模糊搜索、近 5 天高频客户一键速选、第 2 步「选货物」左右分区内置「型号 / 名称 / 规格」三项细化全库搜索与客户常拿切换/置顶、支持整行点击直接选上/取消及分页浏览、复制历史单据
  - `DataGrid` 行内直接编辑发货数量，实时汇总
  - **A5 激光带二维码送货单 1:1 预览与直打**：Win32 `winspool.drv` `DEVMODE` 纸型精准匹配（优先命中小米 K200 `A5R 210×148mm` 横放直出，支持 A5 竖放横打自动 90° 旋转兜底、A5 纵向、A4 一页两联、1/2/3 联及记住打印机偏好），以及独立单号二维码弹窗
- **发货单 · 确认签收与极速签收闭环**
  - **确认签收（`PATCH /outbound/receipt`）**：针对待签收送货单，行内核对实交数量与原单差异、现场增删料、勾选纸单涂改标记、多选/拖拽上传回单照片（`POST /images`, `scope=outbound_receipt`）、`revision_no` 乐观锁提交并流转财务待核价
  - **极速签收（`POST /outbound/fast_departure`）**：过渡期手写纸单一步补录（含客户默认含税/未税联动、批量拉取最新参考价 `POST /material/price/latest`、历史价格弹窗、简化与高级作业日期链校验、回单照片上传、`decimal` 精确汇总、提交前二次确认、绝不自动重试 + 异常按单号回读复核 + 防重提交锁定）

## 开发与验证

```powershell
# 编译与单元测试（包含 api/main.api 路由契约、DPAPI、A5R 打印与防重回读测试）
dotnet test WindowsApp\ZhengshiWMS.sln

# 全四端契约校检
node scripts\verify-contracts.mjs

# 一键发布验证（默认 amd64，可加 -PackageInstaller 生成 Inno Setup 6 安装包）
.\WindowsApp\scripts\verify-release.ps1 -PackageInstaller
```

## 打包与安装

- 构建脚本输出自包含（Self-Contained）64 位客户端（`amd64` / `arm64`），目标仓库电脑无需预装 .NET Runtime。
- Inno Setup 6 安装包沿用既有 `AppId={{D67042A1-E59C-4EE2-95C4-42A5074B1D67}}`，以当前用户低权限（`PrivilegesRequired=lowest`）安装到 `%LOCALAPPDATA%\Programs\ZhengshiWMS`，支持无管理员权限原位升级并保留用户配置。
