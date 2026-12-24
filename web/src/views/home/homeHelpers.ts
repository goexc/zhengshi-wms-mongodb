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
