export type DeliveryPaperPreset =
  | "a5_landscape_rotated"
  | "a5_landscape_a5r"
  | "a5_portrait"
  | "a4_two_up";

export type DeliveryCopyPreset = 1 | 2 | 3;

export interface DeliveryPaperSpec {
  key: DeliveryPaperPreset;
  label: string;
  shortLabel: string;
  contentWidthMm: number;
  contentHeightMm: number;
  pageWidthMm: number;
  pageHeightMm: number;
  rowsPerPage: number;
  rotatedOnPrint: boolean;
  twoUpOnA4: boolean;
  browserHint: string;
}

export interface DeliveryTableColumnSpec {
  key:
    | "index"
    | "name"
    | "model"
    | "specification"
    | "unit"
    | "quantity"
    | "actual_quantity"
    | "remark";
  label: string;
  widthPct: number;
}

export const DELIVERY_DATE_LABELS = {
  outbound: "出库日期",
  receipt: "签收日期",
} as const;

export interface DeliverySignLayoutSpec {
  rightColWidthMm: number;
  columnGapMm: number;
  yearBlankMinMm: number;
  monthDayBlankMinMm: number;
  yearBlankWeight: number;
  monthDayBlankWeight: number;
}

export const DELIVERY_SIGN_LAYOUT: Record<"landscape" | "portrait", DeliverySignLayoutSpec> = {
  landscape: {
    rightColWidthMm: 80,
    columnGapMm: 10,
    yearBlankMinMm: 18,
    monthDayBlankMinMm: 12,
    yearBlankWeight: 1.5,
    monthDayBlankWeight: 1,
  },
  portrait: {
    rightColWidthMm: 68,
    columnGapMm: 6,
    yearBlankMinMm: 16,
    monthDayBlankMinMm: 11,
    yearBlankWeight: 1.5,
    monthDayBlankWeight: 1,
  },
};

export const DELIVERY_TABLE_COLUMNS: readonly DeliveryTableColumnSpec[] = [
  { key: "index", label: "序号", widthPct: 6 },
  { key: "name", label: "物料名称", widthPct: 16 },
  { key: "model", label: "型号", widthPct: 19 },
  { key: "specification", label: "规格", widthPct: 25 },
  { key: "unit", label: "单位", widthPct: 5 },
  { key: "quantity", label: "发货数量", widthPct: 10 },
  { key: "actual_quantity", label: "实收(改)", widthPct: 10 },
  { key: "remark", label: "备注", widthPct: 9 },
];

export interface DeliveryPrintPreferences {
  paperPreset: DeliveryPaperPreset;
  copyPreset: DeliveryCopyPreset;
}

export interface DeliveryMaterialPage<T> {
  items: T[];
  startIndex: number;
  pageNumber: number;
  totalPages: number;
  isLastPage: boolean;
}

export interface DeliveryCopySheet<T> {
  copyIndex: number;
  copyLabel: string;
  page: DeliveryMaterialPage<T>;
}

export interface DeliveryA4TwoUpPage<T> {
  top: DeliveryCopySheet<T>;
  bottom?: DeliveryCopySheet<T>;
  sheetNumber: number;
  totalSheets: number;
}

export const DELIVERY_PRINT_STORAGE_KEY = "wms_delivery_print_prefs_v1";

export const DELIVERY_PAPER_PRESETS: DeliveryPaperPreset[] = [
  "a5_landscape_rotated",
  "a5_landscape_a5r",
  "a5_portrait",
  "a4_two_up",
];

export const DELIVERY_PAPER_SPECS: Record<DeliveryPaperPreset, DeliveryPaperSpec> = {
  a5_landscape_rotated: {
    key: "a5_landscape_rotated",
    label: "A5 横向 · 竖放进纸（推荐 Web）",
    shortLabel: "A5 横向（竖放 148×210 旋转）",
    contentWidthMm: 210,
    contentHeightMm: 148,
    pageWidthMm: 148,
    pageHeightMm: 210,
    rowsPerPage: 8,
    rotatedOnPrint: true,
    twoUpOnA4: false,
    browserHint:
      "适配纸盒竖放 A5（小米 K200 标准 A5 进纸）：弹窗「纸张尺寸」选 A5、保持默认纵向即可，页面会自动旋转 90° 输出满幅 A5 横向送货单。",
  },
  a5_landscape_a5r: {
    key: "a5_landscape_a5r",
    label: "A5 横向 · 横放进纸（A5R）",
    shortLabel: "A5 横向（横放 A5R 210×148）",
    contentWidthMm: 210,
    contentHeightMm: 148,
    pageWidthMm: 210,
    pageHeightMm: 148,
    rowsPerPage: 8,
    rotatedOnPrint: false,
    twoUpOnA4: false,
    browserHint:
      "适配纸盒横放 A5（小米 K200 A5R 长边进纸）：已解除浏览器方向锁定，弹窗「纸张尺寸」优先选 A5R；若驱动无 A5R，可选 A5 并手动将「布局」切为横向。",
  },
  a5_portrait: {
    key: "a5_portrait",
    label: "A5 纵向 (148×210mm)",
    shortLabel: "A5 纵向 (148×210)",
    contentWidthMm: 148,
    contentHeightMm: 210,
    pageWidthMm: 148,
    pageHeightMm: 210,
    rowsPerPage: 16,
    rotatedOnPrint: false,
    twoUpOnA4: false,
    browserHint: "适配纸盒竖放 A5 纸：弹窗「纸张尺寸」选 A5、「布局」选纵向即可。",
  },
  a4_two_up: {
    key: "a4_two_up",
    label: "A4 一页两联（对半裁开）",
    shortLabel: "A4 一页两联 (210×297)",
    contentWidthMm: 210,
    contentHeightMm: 148,
    pageWidthMm: 210,
    pageHeightMm: 297,
    rowsPerPage: 8,
    rotatedOnPrint: false,
    twoUpOnA4: true,
    browserHint:
      "直接使用 A4 纸盒免换纸：弹窗「纸张尺寸」选 A4、「布局」选纵向，单张 A4 上下各排一联 A5 横向送货单，沿中线裁开即可。",
  },
};

export const DELIVERY_COPY_LABELS: Record<DeliveryCopyPreset, string[]> = {
  1: ["无价联"],
  2: ["第一联：仓库存根", "第二联：随货签收联"],
  3: ["第一联：仓库存根", "第二联：随货同行", "第三联：客户签收回执"],
};

export function resolveDeliveryCompanyName(
  order?: {
    operating_entity_name?: string;
    operating_entity_short_name?: string;
  } | null,
  fallbackCompanyName?: string,
): string {
  const orderFull = (order?.operating_entity_name || "").trim();
  if (orderFull) return orderFull;
  const orderShort = (order?.operating_entity_short_name || "").trim();
  if (orderShort) return orderShort;
  return (fallbackCompanyName || "").trim();
}

export function normalizeDeliveryPrintPreferences(
  raw: unknown,
): DeliveryPrintPreferences {
  const defaults: DeliveryPrintPreferences = {
    paperPreset: "a5_landscape_rotated",
    copyPreset: 2,
  };
  if (!raw || typeof raw !== "object") {
    return defaults;
  }
  const obj = raw as Record<string, unknown>;
  const preset = obj.paperPreset;
  const copy = Number(obj.copyPreset);
  return {
    paperPreset:
      typeof preset === "string" && preset in DELIVERY_PAPER_SPECS
        ? (preset as DeliveryPaperPreset)
        : defaults.paperPreset,
    copyPreset: copy === 1 || copy === 2 || copy === 3 ? copy : defaults.copyPreset,
  };
}

export function loadDeliveryPrintPreferences(
  storage?: Pick<Storage, "getItem">,
): DeliveryPrintPreferences {
  try {
    const raw = storage?.getItem(DELIVERY_PRINT_STORAGE_KEY);
    if (!raw) return normalizeDeliveryPrintPreferences(null);
    return normalizeDeliveryPrintPreferences(JSON.parse(raw));
  } catch {
    return normalizeDeliveryPrintPreferences(null);
  }
}

export function saveDeliveryPrintPreferences(
  prefs: DeliveryPrintPreferences,
  storage?: Pick<Storage, "setItem">,
): void {
  try {
    storage?.setItem(
      DELIVERY_PRINT_STORAGE_KEY,
      JSON.stringify(normalizeDeliveryPrintPreferences(prefs)),
    );
  } catch {
    // 忽略隐私模式或存储配额异常，不影响打印主流程
  }
}

export function paginateDeliveryMaterials<T>(
  materials: readonly T[],
  rowsPerPage: number,
): DeliveryMaterialPage<T>[] {
  const safeRows = Math.max(1, Math.floor(rowsPerPage));
  if (materials.length === 0) {
    return [
      {
        items: [],
        startIndex: 1,
        pageNumber: 1,
        totalPages: 1,
        isLastPage: true,
      },
    ];
  }
  const totalPages = Math.ceil(materials.length / safeRows);
  const pages: DeliveryMaterialPage<T>[] = [];
  for (let i = 0; i < totalPages; i++) {
    const start = i * safeRows;
    pages.push({
      items: materials.slice(start, start + safeRows),
      startIndex: start + 1,
      pageNumber: i + 1,
      totalPages,
      isLastPage: i === totalPages - 1,
    });
  }
  return pages;
}

export function buildDeliveryCopySheets<T>(
  materials: readonly T[],
  copyPreset: DeliveryCopyPreset,
  rowsPerPage: number,
): DeliveryCopySheet<T>[] {
  const copyLabels = DELIVERY_COPY_LABELS[copyPreset];
  const pages = paginateDeliveryMaterials(materials, rowsPerPage);
  const sheets: DeliveryCopySheet<T>[] = [];
  copyLabels.forEach((copyLabel, copyIndex) => {
    pages.forEach((page) => {
      sheets.push({
        copyIndex,
        copyLabel,
        page,
      });
    });
  });
  return sheets;
}

export function groupSheetsForA4TwoUp<T>(
  sheets: readonly DeliveryCopySheet<T>[],
): DeliveryA4TwoUpPage<T>[] {
  const totalSheets = Math.max(1, Math.ceil(sheets.length / 2));
  const grouped: DeliveryA4TwoUpPage<T>[] = [];
  for (let i = 0; i < sheets.length; i += 2) {
    grouped.push({
      top: sheets[i],
      bottom: sheets[i + 1],
      sheetNumber: Math.floor(i / 2) + 1,
      totalSheets,
    });
  }
  return grouped;
}

export function buildDeliveryPageCss(preset: DeliveryPaperPreset): string {
  switch (preset) {
    case "a5_landscape_rotated":
      return `
  @page { size: 148mm 210mm; margin: 0; }
  .print-page.is-rotated { position: relative; width: 148mm; height: 210mm; overflow: hidden; page-break-after: always; break-after: page; }
  .print-page.is-rotated.is-last { page-break-after: auto; break-after: auto; }
  .rotated-inner { position: absolute; top: 0; left: 148mm; width: 210mm; height: 148mm; padding: 6mm 7mm; transform: rotate(90deg); transform-origin: top left; }`;
    case "a5_landscape_a5r":
      return `
  @page { size: auto; margin: 0; }
  .print-page { width: 100%; max-width: 210mm; min-height: 142mm; padding: 6mm 7mm; page-break-after: always; break-after: page; }
  .print-page.is-last { page-break-after: auto; break-after: auto; }`;
    case "a5_portrait":
      return `
  @page { size: auto; margin: 0; }
  .print-page { width: 100%; max-width: 148mm; min-height: 202mm; padding: 6mm 7mm; page-break-after: always; break-after: page; }
  .print-page.is-last { page-break-after: auto; break-after: auto; }`;
    case "a4_two_up":
      return `
  @page { size: A4 portrait; margin: 0; }
  .a4-page { width: 210mm; height: 297mm; overflow: hidden; page-break-after: always; break-after: page; display: flex; flex-direction: column; }
  .a4-page.is-last { page-break-after: auto; break-after: auto; }
  .a4-slot { width: 210mm; height: 148mm; padding: 5.5mm 7mm; overflow: hidden; }
  .a4-cut-line { height: 1mm; border-top: 1px dashed #6b7280; position: relative; }
  .a4-cut-line span { position: absolute; right: 8mm; top: -7px; background: #fff; padding: 0 4px; font-size: 9px; color: #6b7280; }`;
  }
}

export function buildDeliveryPrintHtml(params: {
  title: string;
  preset: DeliveryPaperPreset;
  sheetsHtml: string;
}): string {
  const pageCss = buildDeliveryPageCss(params.preset);
  return `<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8" />
<title>${params.title}</title>
<style>${pageCss}
  * { box-sizing: border-box; -webkit-print-color-adjust: exact; print-color-adjust: exact; }
  html, body { margin: 0; padding: 0; color: #111827; background: #fff; font-family: "Microsoft YaHei", "PingFang SC", "SimHei", sans-serif; font-size: 11px; line-height: 1.35; }
  .sheet { width: 100%; height: 100%; display: flex; flex-direction: column; }
  .header { display: flex; justify-content: space-between; align-items: flex-start; border-bottom: 1.5px solid #111827; padding-bottom: 4px; margin-bottom: 5px; }
  .title-block { flex: 1; min-width: 0; }
  .company-name { font-size: 14px; font-weight: 700; color: #111827; letter-spacing: 0.6px; line-height: 1.25; margin-bottom: 2px; }
  .title-line { display: flex; align-items: baseline; flex-wrap: wrap; gap: 8px; margin-bottom: 2px; }
  .title { font-size: 18px; font-weight: 700; letter-spacing: 5px; }
  .copy-tag { font-size: 10.5px; font-weight: 600; border: 1px solid #374151; padding: 1px 6px; border-radius: 3px; }
  .page-tag { font-size: 10px; color: #374151; font-weight: 600; }
  .tip { font-size: 9.5px; color: #374151; margin-bottom: 4px; }
  .meta-grid { display: flex; flex-wrap: wrap; gap: 3px 14px; font-size: 11px; }
  .meta-customer { flex-basis: 100%; }
  .qr-box { width: 26mm; text-align: center; margin-left: 8px; flex-shrink: 0; }
  .qr-box img { width: 20mm; height: 20mm; display: block; margin: 0 auto; image-rendering: pixelated; }
  .qr-hint { font-size: 8px; font-weight: 600; margin-top: 1px; color: #111827; }
  .qr-code-text { font-size: 8px; word-break: break-all; color: #374151; }
  table { width: 100%; border-collapse: collapse; margin-top: 2px; table-layout: fixed; }
  thead { display: table-header-group; }
  tr { page-break-inside: avoid; }
  th, td { border: 1px solid #1f2937; padding: 3px 4px; font-size: 10.5px; word-break: break-all; line-height: 1.28; }
  th { font-weight: 700; text-align: center; background: #f3f4f6; padding: 3px 1.5px; }
  td.col-compact { padding: 3px 2px; }
  .c { text-align: center; }
  .r { text-align: right; }
  .b { font-weight: 700; }
  .summary-row td { font-weight: 700; background: #f9fafb; }
  .sign-area { margin-top: auto; padding-top: 6px; font-size: 10.5px; }
  .sign-note { border-bottom: 1px solid #374151; padding-bottom: 3px; margin-bottom: 7px; }
  .sign-grid { display: flex; flex-direction: column; gap: 8px; }
  .sign-row { display: grid; grid-template-columns: minmax(0, 1fr) ${DELIVERY_SIGN_LAYOUT.landscape.rightColWidthMm}mm; gap: ${DELIVERY_SIGN_LAYOUT.landscape.columnGapMm}mm; align-items: end; }
  .sheet.is-portrait .sign-row { grid-template-columns: minmax(0, 1fr) ${DELIVERY_SIGN_LAYOUT.portrait.rightColWidthMm}mm; gap: ${DELIVERY_SIGN_LAYOUT.portrait.columnGapMm}mm; }
  .sign-field { display: flex; align-items: flex-end; min-width: 0; font-weight: 600; line-height: 1.3; white-space: nowrap; }
  .sign-label { flex-shrink: 0; }
  .sign-line { flex: 1; min-width: 18mm; height: 1em; margin-bottom: 1.5px; border-bottom: 1px solid #111827; }
  .sign-date-blank { display: inline-block; height: 1em; margin-bottom: 1.5px; border-bottom: 1px solid #111827; }
  .sign-date-year { flex: ${DELIVERY_SIGN_LAYOUT.landscape.yearBlankWeight} 1 ${DELIVERY_SIGN_LAYOUT.landscape.yearBlankMinMm}mm; min-width: ${DELIVERY_SIGN_LAYOUT.landscape.yearBlankMinMm}mm; }
  .sign-date-md { flex: ${DELIVERY_SIGN_LAYOUT.landscape.monthDayBlankWeight} 1 ${DELIVERY_SIGN_LAYOUT.landscape.monthDayBlankMinMm}mm; min-width: ${DELIVERY_SIGN_LAYOUT.landscape.monthDayBlankMinMm}mm; }
  .sheet.is-portrait .sign-date-year { flex: ${DELIVERY_SIGN_LAYOUT.portrait.yearBlankWeight} 1 ${DELIVERY_SIGN_LAYOUT.portrait.yearBlankMinMm}mm; min-width: ${DELIVERY_SIGN_LAYOUT.portrait.yearBlankMinMm}mm; }
  .sheet.is-portrait .sign-date-md { flex: ${DELIVERY_SIGN_LAYOUT.portrait.monthDayBlankWeight} 1 ${DELIVERY_SIGN_LAYOUT.portrait.monthDayBlankMinMm}mm; min-width: ${DELIVERY_SIGN_LAYOUT.portrait.monthDayBlankMinMm}mm; }
  .sign-date-unit { flex-shrink: 0; padding: 0 2px; }
  .sign-date-unit:last-child { padding-right: 0; }
</style>
</head>
<body>
${params.sheetsHtml}
</body>
</html>`;
}
