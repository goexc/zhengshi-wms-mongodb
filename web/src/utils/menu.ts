import type { Menu, MenuOptions } from "@/api/acl/menu/types.ts";

// Fallbacks for older menus whose title is blank or still a route identifier.
// Keep configured Chinese titles and route names/permissions intact.
const pageTitles: Record<string, string> = {
  "/home": "首页",
  "/login": "登录",
  "/acl": "权限管理",
  "/acl/menu": "菜单管理",
  "/acl/api": "接口管理",
  "/acl/department": "部门管理",
  "/acl/role": "角色管理",
  "/acl/user": "用户管理",
  "/acl/operating_entity": "经营主体",
  "/acl/app_version": "移动端版本管理",
  "/business_partner": "合作伙伴",
  "/business_partner/customer": "客户管理",
  "/business_partner/supplier": "供应商管理",
  "/business_partner/supplier/flow": "供应商流水",
  "/business_partner/supplier/order": "采购订单管理",
  "/business_partner/carrier": "承运商管理",
  "/finance": "客户财务",
  "/finance/acceptance": "客户承兑",
  "/finance/invoice": "销售开票记录",
  "/finance/supplier-invoice": "进项发票记录",
  "/finance/invoice-reconciliation": "发票差额对账",
  "/material": "物料管理",
  "/material/list": "物料管理",
  "/material/quote": "客户新增物料报价",
  "/inbound": "入库管理",
  "/inbound/receipt": "入库单管理",
  "/inbound/report": "入库报表",
  "/outbound": "出库管理",
  "/outbound/receipt": "出库单管理",
  "/outbound/report": "出库报表",
  "/plan": "计划管理",
  "/image": "素材管理",
  "/403": "无权访问",
  "/404": "页面不存在",
  "/500": "服务器错误",
};

interface NavigationItem {
  path?: string;
  name?: unknown;
  component?: unknown;
  meta?: { title?: unknown } | Record<string, unknown>;
}

const textValue = (value: unknown): string => typeof value === "string" ? value.trim() : "";
const hasChinese = (value: string) => /[\u3400-\u9fff]/.test(value);
const navigationPath = (value: unknown) => {
  const path = textValue(value).replace(/^\/?src\/views\//, "").replace(/\.vue$/, "").replace(/\/index2?$/, "");
  return path ? `/${path.replace(/^\/+|\/+$/g, "")}` : "";
};

/** One display rule for the sidebar, breadcrumbs and browser title. */
export function getNavigationTitle(item: NavigationItem): string {
  const title = textValue(item.meta?.title);
  const name = textValue(item.name);
  if (hasChinese(title)) return title;
  if (hasChinese(name)) return name;
  return pageTitles[navigationPath(item.path)] || pageTitles[navigationPath(item.component)] || title || name;
}

/** Normalize only the authorized menu tree; finance remains a sibling group. */
export function prepareNavigationMenus(menuList: Menu[]): Menu[] {
  const result = filterRetiredOutboundMenus(filterRetiredMenus(menuList));
  const prepare = (items: Menu[]): Menu[] => {
    const sorted = items.map((item) => ({
      ...item,
      meta: { ...item.meta, title: getNavigationTitle(item) },
      ...(item.children ? { children: prepare(item.children) } : {}),
    })).sort((a, b) => a.sort_id - b.sort_id);
    const isGroup = (item: Menu, path: string) => !item.meta.hidden &&
      (navigationPath(item.path) === path || item.meta.perms === path.slice(1));
    const financeIndex = sorted.findIndex((item) => isGroup(item, "/finance"));
    if (financeIndex >= 0 && sorted.some((item) => isGroup(item, "/business_partner"))) {
      const [finance] = sorted.splice(financeIndex, 1);
      const partnerIndex = sorted.findIndex((item) => isGroup(item, "/business_partner"));
      sorted.splice(partnerIndex + 1, 0, finance);
    }
    return sorted;
  };
  return prepare(result);
}

const RETIRED_MODULE_PATH_RE =
  /^\/(?:supplier|warehouse(?:_(?:zone|rack|bin))?|inventory|product|screen|material\/category|account(?:[-_]?center)?|acl\/account|profile|personal|user[-_]?center)(?:\/|$)/i;
const RETIRED_MODULE_COMPONENT_RE =
  /^\/?(?:src\/views\/)?(?:supplier|warehouse(?:_(?:zone|rack|bin))?|inventory|product|screen|material\/category|account(?:[-_]?center)?|acl\/account|profile|personal|user[-_]?center)(?:\/|$)/i;
const RETIRED_MODULE_PERMS_RE =
  /^(?:material:category|account(?:[-_]?center)?|profile|personal|user[-_]?center)(?::|$)/i;
const RETIRED_ACCOUNT_CENTER_LABELS = new Set([
  "账户中心",
  "账号中心",
  "个人中心",
]);
const RETIRED_ACCOUNT_CENTER_NAME_RE =
  /^(?:account(?:[-_]?center)?|profile|personal(?:[-_]?center)?|user[-_]?center)$/i;

/** 过滤已退役页面入口（旧供应商、仓储管理、库存管理、产品管理、数据大屏、物料分类、账户中心），兼容数据库中尚未清理的动态菜单。 */
export function filterRetiredMenus(menuList: Menu[]): Menu[] {
  const isRetiredPath = (value: string) => RETIRED_MODULE_PATH_RE.test(value.trim());
  const isRetiredComponent = (value: string) => RETIRED_MODULE_COMPONENT_RE.test(value.trim());
  const isRetiredAccountCenter = (item: Menu) => {
    const title = textValue(item.meta?.title);
    const name = textValue(item.name);
    const perms = textValue(item.meta?.perms);
    return (
      RETIRED_ACCOUNT_CENTER_LABELS.has(title) ||
      RETIRED_ACCOUNT_CENTER_LABELS.has(name) ||
      RETIRED_ACCOUNT_CENTER_NAME_RE.test(name) ||
      RETIRED_MODULE_PERMS_RE.test(perms)
    );
  };

  return menuList
    .filter(
      (item) =>
        !isRetiredPath(item.path) &&
        !isRetiredComponent(item.component) &&
        !isRetiredAccountCenter(item),
    )
    .map((item) => ({
      ...item,
      ...(item.children ? { children: filterRetiredMenus(item.children) } : {}),
    }));
}

/** 删除旧供应商及退役模块入口，兼容既有调用与单测。 */
export function filterRetiredSupplierMenus(menuList: Menu[]): Menu[] {
  return filterRetiredMenus(menuList);
}

const LEGACY_COMPONENT_ALIASES: Record<string, string> = {
  "/outbound/receipt/index2": "/outbound/receipt/index",
};

/** 标准化动态菜单的视图组件路径，并将历史 /outbound/receipt/index2 安全映射到现行 /outbound/receipt/index。 */
export function normalizeMenuComponentPath(component?: string): string {
  const trimmed = textValue(component)
    .replace(/^\/?src\/views\//, "/")
    .replace(/\.vue$/i, "")
    .replace(/\/+$/, "");
  if (!trimmed) return "";
  const normalized = trimmed.startsWith("/") ? trimmed : `/${trimmed}`;
  return LEGACY_COMPONENT_ALIASES[normalized] || normalized;
}

/** 删除已物理移除的旧版出库子菜单（/outbound/fast、/outbound/order）及重复的“出库单2”（/outbound/receipt2），兼容旧库数据。 */
export function filterRetiredOutboundMenus(menuList: Menu[]): Menu[] {
  const isRetiredPath = (value: string) =>
    /^\/outbound\/(?:fast|order|receipt[-_]?2|order[-_]?2)(?:\/|$)/i.test(value.trim());
  const isRetiredComponent = (value: string) =>
    /^\/?(?:src\/views\/)?outbound\/(?:fast|order)(?:\/|$)/i.test(value.trim());
  const isDuplicateReceiptLabel = (item: Menu) => {
    const title = textValue(item.meta?.title);
    const name = textValue(item.name);
    return (
      title === "出库单2" ||
      /^Outbound_?receipt2$/i.test(name) ||
      name === "出库单2"
    );
  };
  const isCanonicalReceiptTarget = (item: Menu) =>
    normalizeMenuComponentPath(item.component) === "/outbound/receipt/index";

  const filtered = menuList
    .filter(
      (item) =>
        !isRetiredPath(item.path) &&
        !isRetiredComponent(item.component) &&
        !isDuplicateReceiptLabel(item),
    )
    .map((item) => ({
      ...item,
      ...(item.children ? { children: filterRetiredOutboundMenus(item.children) } : {}),
    }));

  // 同一层级下若仍存在多个指向出库单页的重复菜单，仅保留规范路径 /outbound/receipt（或首项）
  const receiptMenus = filtered.filter(isCanonicalReceiptTarget);
  if (receiptMenus.length <= 1) {
    return filtered;
  }
  const preferred =
    receiptMenus.find((item) => textValue(item.path) === "/outbound/receipt") ||
    receiptMenus[0];
  return filtered.filter(
    (item) => !isCanonicalReceiptTarget(item) || item === preferred,
  );
}

/**
 * @description 使用递归扁平化菜单，方便添加动态路由
 * @param {Array} menuList 菜单列表
 * @returns {Array}
 */
export function getFlatMenuList(menuList: MenuOptions[]): MenuOptions[] {
  const newMenuList: MenuOptions[] = JSON.parse(JSON.stringify(menuList));
  return newMenuList.flatMap((item) => [
    item,
    ...(item.children ? getFlatMenuList(item.children) : []),
  ]);
}
