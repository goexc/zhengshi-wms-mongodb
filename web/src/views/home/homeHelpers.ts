import type { Menu } from "@/api/acl/menu/types.ts";
import type {
  OutboundOrder,
  OutboundOrderMaterial,
} from "@/api/outbound/types.ts";
import { beijingStartOfDayUnix } from "@/utils/time.ts";

const BEIJING_OFFSET_MS = 8 * 3600 * 1000;
const WEEKDAY_NAMES = [
  "星期日",
  "星期一",
  "星期二",
  "星期三",
  "星期四",
  "星期五",
  "星期六",
];

export interface DispatchOrderSnapshot {
  id: string;
  code: string;
  type: string;
  customer_id: string;
  customer_name: string;
  operating_entity_id?: string;
  operating_entity_name?: string;
  operating_entity_short_name?: string;
  departure_time: number;
  remark: string;
  item_count: number;
  materials?: OutboundOrderMaterial[];
}

export interface DispatchSuccessInput {
  code: string;
  print: boolean;
  order?: DispatchOrderSnapshot;
}

export interface BeijingGreetingInfo {
  greeting: string;
  dateLabel: string;
  weekdayLabel: string;
}

// 与出库单 RBAC 矩阵对齐：仅具备极速开单或兼容旧建单按钮权限的角色可发起开单，
// 避免仅持有只读 outbound:order:list 的财务/查看角色误入后遇到 403。
const DISPATCH_REQUIRED_PERMS = [
  "outbound:order:dispatch",
  "outbound:order:add",
] as const;

export function hasDispatchPermission(perms: Iterable<string>): boolean {
  const permSet = perms instanceof Set ? perms : new Set(perms);
  return DISPATCH_REQUIRED_PERMS.some((perm) => permSet.has(perm));
}

export function getBeijingGreeting(nowMs = Date.now()): BeijingGreetingInfo {
  const shifted = new Date(nowMs + BEIJING_OFFSET_MS);
  const year = shifted.getUTCFullYear();
  const month = shifted.getUTCMonth() + 1;
  const day = shifted.getUTCDate();
  const hour = shifted.getUTCHours();
  const weekdayLabel = WEEKDAY_NAMES[shifted.getUTCDay()] || "";

  let greeting: string;
  if (hour >= 5 && hour < 12) {
    greeting = "上午好";
  } else if (hour >= 12 && hour < 14) {
    greeting = "中午好";
  } else if (hour >= 14 && hour < 18) {
    greeting = "下午好";
  } else if (hour >= 18) {
    greeting = "晚上好";
  } else {
    greeting = "夜深了";
  }

  return {
    greeting,
    dateLabel: `${year}年${String(month).padStart(2, "0")}月${String(day).padStart(2, "0")}日`,
    weekdayLabel,
  };
}

export function getAvatarMonogram(name?: string): string {
  const trimmed = (name || "").trim();
  if (!trimmed) return "仓";
  return trimmed.charAt(0).toUpperCase();
}

const normalizeComponent = (component?: string): string =>
  (component || "")
    .trim()
    .replace(/^\/?src\/views\//, "/")
    .replace(/\.vue$/, "")
    .replace(/\/+$/, "");

export function findOutboundReceiptPath(menus: Menu[]): string {
  const stack: Menu[] = [...menus];
  while (stack.length > 0) {
    const current = stack.shift();
    if (!current) continue;
    if (current.children && current.children.length > 0) {
      stack.unshift(...current.children);
    }
    if (current.meta?.hidden) continue;

    const path = (current.path || "").trim();
    if (/^\/outbound\/(?:receipt[-_]?2|order[-_]?2)(?:\/|$)/i.test(path)) {
      continue;
    }
    const comp = normalizeComponent(current.component);
    if (
      comp === "/outbound/receipt/index" ||
      comp === "/outbound/receipt/index2" ||
      path === "/outbound/receipt"
    ) {
      if (path) return path;
    }
  }
  return "";
}

export interface QuickLedgerEntry {
  path: string;
  title: string;
  desc: string;
  badge: string;
  tone: "voucher" | "finance" | "partner" | "ops";
}

interface QuickEntryTemplate {
  matchPaths: string[];
  matchComponents: string[];
  fallbackTitle: string;
  desc: string;
  badge: string;
  tone: QuickLedgerEntry["tone"];
}

const QUICK_ENTRY_TEMPLATES: QuickEntryTemplate[] = [
  {
    matchPaths: ["/outbound/receipt"],
    matchComponents: ["/outbound/receipt/index", "/outbound/receipt/index2"],
    fallbackTitle: "出库单管理",
    desc: "黄联纸单 · 签收与财务核价",
    badge: "黄联凭证",
    tone: "voucher",
  },
  {
    matchPaths: ["/inbound/receipt"],
    matchComponents: ["/inbound/receipt/index"],
    fallbackTitle: "入库单管理",
    desc: "一步录单 · 入库核价归档",
    badge: "黄联凭证",
    tone: "voucher",
  },
  {
    matchPaths: ["/outbound/report"],
    matchComponents: ["/outbound/report/index"],
    fallbackTitle: "出库报表",
    desc: "客户对账汇总 · A4 横向打印",
    badge: "对账报表",
    tone: "voucher",
  },
  {
    matchPaths: ["/inbound/report"],
    matchComponents: ["/inbound/report/index"],
    fallbackTitle: "入库报表",
    desc: "供货对账汇总 · 进项票池",
    badge: "对账报表",
    tone: "voucher",
  },
  {
    matchPaths: ["/finance/invoice-reconciliation"],
    matchComponents: ["/finance/invoice-reconciliation/index"],
    fallbackTitle: "发票差额对账",
    desc: "进销项实时差额与月度流水",
    badge: "财务核算",
    tone: "finance",
  },
  {
    matchPaths: ["/finance/invoice"],
    matchComponents: ["/finance/invoice/index"],
    fallbackTitle: "销售开票记录",
    desc: "客户销项发票凭证留档",
    badge: "财务台账",
    tone: "finance",
  },
  {
    matchPaths: ["/finance/supplier-invoice"],
    matchComponents: ["/finance/supplier-invoice/index"],
    fallbackTitle: "进项发票记录",
    desc: "采购进项发票登记与核查",
    badge: "财务台账",
    tone: "finance",
  },
  {
    matchPaths: ["/finance/acceptance"],
    matchComponents: ["/finance/acceptance/index"],
    fallbackTitle: "客户承兑",
    desc: "承兑汇票到期提醒与到账核销",
    badge: "财务台账",
    tone: "finance",
  },
  {
    matchPaths: ["/material/quote"],
    matchComponents: ["/material/quote/index"],
    fallbackTitle: "客户新增物料报价",
    desc: "首次交付成本核算与报价导出",
    badge: "报价核算",
    tone: "ops",
  },
  {
    matchPaths: ["/business_partner/customer"],
    matchComponents: ["/business_partner/customer/index"],
    fallbackTitle: "客户管理",
    desc: "客户档案、应收账款与流水",
    badge: "往来档案",
    tone: "partner",
  },
  {
    matchPaths: ["/business_partner/supplier"],
    matchComponents: ["/business_partner/supplier/index"],
    fallbackTitle: "供应商管理",
    desc: "供应商档案、应付余额与结款",
    badge: "往来档案",
    tone: "partner",
  },
  {
    matchPaths: ["/plan"],
    matchComponents: ["/plan/index"],
    fallbackTitle: "计划管理",
    desc: "采购与生产执行计划跟踪",
    badge: "业务计划",
    tone: "ops",
  },
];

export function collectQuickEntries(menus: Menu[], limit = 6): QuickLedgerEntry[] {
  const flat: Menu[] = [];
  const stack: Menu[] = [...menus];
  while (stack.length > 0) {
    const current = stack.shift();
    if (!current || current.meta?.hidden) continue;
    if (current.children && current.children.length > 0) {
      stack.unshift(...current.children);
    } else if ((current.path || "").trim()) {
      flat.push(current);
    }
  }

  const results: QuickLedgerEntry[] = [];
  const usedPaths = new Set<string>();
  for (const tpl of QUICK_ENTRY_TEMPLATES) {
    if (results.length >= limit) break;
    const matched = flat.find((m) => {
      const p = (m.path || "").trim();
      const c = normalizeComponent(m.component);
      return tpl.matchPaths.includes(p) || tpl.matchComponents.includes(c);
    });
    if (!matched) continue;
    const resolvedPath = (matched.path || "").trim();
    if (!resolvedPath || usedPaths.has(resolvedPath)) continue;
    usedPaths.add(resolvedPath);
    const title =
      (typeof matched.meta?.title === "string" && matched.meta.title.trim()) ||
      tpl.fallbackTitle;
    results.push({
      path: resolvedPath,
      title,
      desc: tpl.desc,
      badge: tpl.badge,
      tone: tpl.tone,
    });
  }
  return results;
}

export function buildFallbackDispatchedOrder(
  payload: DispatchSuccessInput,
): OutboundOrder {
  const snap = payload.order;
  const departureTime = snap?.departure_time || beijingStartOfDayUnix();
  return {
    id: snap?.id || "",
    code: payload.code,
    type: snap?.type || "销售出库",
    status: "已出库",
    total_amount: 0,
    customer_id: snap?.customer_id || "",
    customer_name: snap?.customer_name || "",
    operating_entity_id: snap?.operating_entity_id || "",
    operating_entity_name: snap?.operating_entity_name || "",
    operating_entity_short_name: snap?.operating_entity_short_name || "",
    carrier_cost: 0,
    other_cost: 0,
    departure_time: departureTime,
    receipt_time: 0,
    created_at: Math.floor(Date.now() / 1000),
    materials: snap?.materials ? [...snap.materials] : [],
    annex: [],
    remark: snap?.remark || "",
  };
}
