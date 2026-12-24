import NP from "number-precision";

/**
 * 规整数量值：允许最多 maxDecimals 位小数（默认 3 位），
 * 通过 number-precision 消除浮点尾差；JS 数值本身不保留无意义的尾部 0。
 */
export function normalizeQuantity(
  value: number | string | null | undefined,
  maxDecimals = 3,
): number | undefined {
  if (value === null || value === undefined || value === "") {
    return undefined;
  }
  const num = Number(value);
  if (!Number.isFinite(num)) {
    return undefined;
  }
  const rounded = NP.round(num, maxDecimals);
  return Object.is(rounded, -0) ? 0 : rounded;
}

/**
 * 格式化数量展示文本：若不含小数部分，则不显示小数点和尾部 0；
 * 若含小数部分，最多保留 maxDecimals 位且去掉末尾多余的 0。
 */
export function formatQuantity(
  value: number | string | null | undefined,
  maxDecimals = 3,
): string {
  const normalized = normalizeQuantity(value, maxDecimals);
  return normalized === undefined ? "" : String(normalized);
}

/**
 * 格式化金额/单价为固定 3 位小数（不带千分位，适用于弹窗内金额/单价文本）。
 */
export function formatDecimal3(
  value: number | string | null | undefined,
): string {
  const num = Number(value ?? 0);
  if (!Number.isFinite(num)) {
    return "0.000";
  }
  const rounded = NP.round(num, 3);
  return (Object.is(rounded, -0) ? 0 : rounded).toFixed(3);
}

/**
 * 格式化金额为带千分位的固定 3 位小数（适用于黄联单据等正式凭证展示）。
 */
export function formatMoney3(
  value: number | string | null | undefined,
): string {
  const num = Number(value ?? 0);
  if (!Number.isFinite(num)) {
    return "0.000";
  }
  const rounded = NP.round(num, 3);
  const safe = Object.is(rounded, -0) ? 0 : rounded;
  return safe.toLocaleString("zh-CN", {
    minimumFractionDigits: 3,
    maximumFractionDigits: 3,
  });
}

/**
 * 格式化单价为至少 3 位小数（超过 3 位则原样展示有效小数，防止截断高精度单价）。
 */
export function formatUnitPrice3(
  value: number | string | null | undefined,
): string {
  const num = Number(value ?? 0);
  if (!Number.isFinite(num)) {
    return "0.000";
  }
  const stripped = NP.strip(num);
  const safe = Object.is(stripped, -0) ? 0 : stripped;
  const str = String(safe);
  const dot = str.indexOf(".");
  if (dot >= 0 && str.length - dot - 1 > 3) {
    return str;
  }
  return safe.toFixed(3);
}
