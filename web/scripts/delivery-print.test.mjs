import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";
import { buildSync } from "esbuild";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, "..");

async function loadDeliveryPrintHelpers() {
  const entry = path.join(
    webRoot,
    "src/views/outbound/receipt/components/deliveryPrintHelpers.ts",
  );
  const result = buildSync({
    entryPoints: [entry],
    bundle: true,
    format: "esm",
    platform: "node",
    write: false,
  });
  const encoded = Buffer.from(result.outputFiles[0].text, "utf8").toString("base64");
  return import(`data:text/javascript;base64,${encoded}`);
}

test("paginateDeliveryMaterials splits long orders cleanly and preserves 1-based row indices", async () => {
  const { paginateDeliveryMaterials } = await loadDeliveryPrintHelpers();

  const empty = paginateDeliveryMaterials([], 8);
  assert.equal(empty.length, 1);
  assert.equal(empty[0].pageNumber, 1);
  assert.equal(empty[0].totalPages, 1);
  assert.equal(empty[0].isLastPage, true);

  const items = Array.from({ length: 19 }, (_, i) => ({ id: i + 1 }));
  const pages = paginateDeliveryMaterials(items, 8);
  assert.equal(pages.length, 3);
  assert.deepEqual(
    pages.map((p) => [p.startIndex, p.items.length, p.pageNumber, p.totalPages, p.isLastPage]),
    [
      [1, 8, 1, 3, false],
      [9, 8, 2, 3, false],
      [17, 3, 3, 3, true],
    ],
  );
});

test("buildDeliveryCopySheets and groupSheetsForA4TwoUp pair two copies onto one A4 sheet", async () => {
  const { buildDeliveryCopySheets, groupSheetsForA4TwoUp } = await loadDeliveryPrintHelpers();

  const items = Array.from({ length: 5 }, (_, i) => ({ id: i + 1 }));
  const twoCopies = buildDeliveryCopySheets(items, 2, 8);
  assert.equal(twoCopies.length, 2);
  assert.equal(twoCopies[0].copyLabel, "第一联：仓库存根");
  assert.equal(twoCopies[1].copyLabel, "第二联：随货签收联");

  const a4Pages = groupSheetsForA4TwoUp(twoCopies);
  assert.equal(a4Pages.length, 1);
  assert.equal(a4Pages[0].top.copyLabel, "第一联：仓库存根");
  assert.equal(a4Pages[0].bottom.copyLabel, "第二联：随货签收联");

  const threeCopies = buildDeliveryCopySheets(items, 3, 8);
  const a4Three = groupSheetsForA4TwoUp(threeCopies);
  assert.equal(a4Three.length, 2);
  assert.equal(a4Three[1].top.copyLabel, "第三联：客户签收回执");
  assert.equal(a4Three[1].bottom, undefined);
});

test("buildDeliveryPageCss generates rotated A5 portrait CSS, unlocked A5R CSS and A4 two-up CSS", async () => {
  const { buildDeliveryPageCss } = await loadDeliveryPrintHelpers();

  const rotated = buildDeliveryPageCss("a5_landscape_rotated");
  assert.match(rotated, /@page\s*\{\s*size:\s*148mm 210mm;\s*margin:\s*0;\s*\}/);
  assert.match(rotated, /transform:\s*rotate\(90deg\)/);
  assert.match(rotated, /left:\s*148mm/);

  const a5r = buildDeliveryPageCss("a5_landscape_a5r");
  assert.match(a5r, /@page\s*\{\s*size:\s*auto;\s*margin:\s*0;\s*\}/);
  assert.doesNotMatch(a5r, /size:\s*A5 landscape/);

  const a4TwoUp = buildDeliveryPageCss("a4_two_up");
  assert.match(a4TwoUp, /@page\s*\{\s*size:\s*A4 portrait;\s*margin:\s*0;\s*\}/);
  assert.match(a4TwoUp, /\.a4-cut-line/);
});

test("delivery print preference storage normalizes invalid values and persists valid selections", async () => {
  const {
    loadDeliveryPrintPreferences,
    saveDeliveryPrintPreferences,
    DELIVERY_PRINT_STORAGE_KEY,
  } = await loadDeliveryPrintHelpers();

  const mem = new Map();
  const storage = {
    getItem: (k) => (mem.has(k) ? mem.get(k) : null),
    setItem: (k, v) => mem.set(k, v),
  };

  assert.deepEqual(loadDeliveryPrintPreferences(storage), {
    paperPreset: "a5_landscape_rotated",
    copyPreset: 2,
  });

  saveDeliveryPrintPreferences({ paperPreset: "a5_landscape_a5r", copyPreset: 3 }, storage);
  assert.deepEqual(loadDeliveryPrintPreferences(storage), {
    paperPreset: "a5_landscape_a5r",
    copyPreset: 3,
  });

  mem.set(DELIVERY_PRINT_STORAGE_KEY, JSON.stringify({ paperPreset: "legacy", copyPreset: 99 }));
  assert.deepEqual(loadDeliveryPrintPreferences(storage), {
    paperPreset: "a5_landscape_rotated",
    copyPreset: 2,
  });
});

test("resolveDeliveryCompanyName prefers order operating entity full name, then short name, then fallback", async () => {
  const { resolveDeliveryCompanyName } = await loadDeliveryPrintHelpers();

  assert.equal(
    resolveDeliveryCompanyName(
      { operating_entity_name: " 正时机械有限公司 ", operating_entity_short_name: "正时机械" },
      "默认主体公司",
    ),
    "正时机械有限公司",
  );
  assert.equal(
    resolveDeliveryCompanyName(
      { operating_entity_name: "  ", operating_entity_short_name: " 正时贸易 " },
      "默认主体公司",
    ),
    "正时贸易",
  );
  assert.equal(
    resolveDeliveryCompanyName({}, " 默认主体公司 "),
    "默认主体公司",
  );
  assert.equal(resolveDeliveryCompanyName(null, ""), "");
});

test("DELIVERY_TABLE_COLUMNS keeps 100% total width with widened specification and renamed index header", async () => {
  const { DELIVERY_TABLE_COLUMNS } = await loadDeliveryPrintHelpers();
  assert.deepEqual(
    DELIVERY_TABLE_COLUMNS.map((c) => [c.key, c.label, c.widthPct]),
    [
      ["index", "序号", 6],
      ["name", "物料名称", 16],
      ["model", "型号", 19],
      ["specification", "规格", 25],
      ["unit", "单位", 5],
      ["quantity", "发货数量", 10],
      ["actual_quantity", "实收(改)", 10],
      ["remark", "备注", 9],
    ],
  );
  const sum = DELIVERY_TABLE_COLUMNS.reduce((acc, c) => acc + c.widthPct, 0);
  assert.equal(sum, 100);
});

test("DeliveryPrint.vue uses srcdoc + afterprint lifecycle instead of post-close onload and 1000ms timeout removal", () => {
  const vueSource = fs.readFileSync(
    path.join(webRoot, "src/views/outbound/receipt/components/DeliveryPrint.vue"),
    "utf8",
  );
  assert.match(vueSource, /iframe\.onload\s*=\s*runPrint/);
  assert.match(vueSource, /iframe\.srcdoc\s*=\s*html/);
  assert.match(vueSource, /afterprint/);
  assert.doesNotMatch(vueSource, /doc\.write\(html\)/);
  assert.match(vueSource, /DELIVERY_TABLE_COLUMNS/);
  assert.doesNotMatch(vueSource, /<th[^>]*>\s*序\s*<\/th>/);
  assert.doesNotMatch(vueSource, /另存 A5 横向 PDF/);
  assert.doesNotMatch(vueSource, /exportA5Pdf/);
  assert.doesNotMatch(vueSource, /emit\(['"]close['"]\)/);
  assert.match(
    vueSource,
    /<div class="toolbar-row toolbar-row-between">[\s\S]*v-model="copyPreset"[\s\S]*打印送货单[\s\S]*<\/div>/,
  );
});

test("delivery print explicitly labels outbound date and receipt date with generous handwriting blanks", async () => {
  const {
    DELIVERY_DATE_LABELS,
    DELIVERY_SIGN_LAYOUT,
    buildDeliveryPrintHtml,
  } = await loadDeliveryPrintHelpers();

  assert.equal(DELIVERY_DATE_LABELS.outbound, "出库日期");
  assert.equal(DELIVERY_DATE_LABELS.receipt, "签收日期");

  assert.ok(DELIVERY_SIGN_LAYOUT.landscape.yearBlankMinMm >= 20);
  assert.ok(DELIVERY_SIGN_LAYOUT.landscape.monthDayBlankMinMm >= 14);
  assert.ok(DELIVERY_SIGN_LAYOUT.portrait.yearBlankMinMm >= 16);
  assert.ok(DELIVERY_SIGN_LAYOUT.portrait.monthDayBlankMinMm >= 11);

  const html = buildDeliveryPrintHtml({
    title: "测试送货单",
    preset: "a5_landscape_rotated",
    sheetsHtml: '<div class="sheet"></div>',
  });
  assert.match(html, /\.header\s*\{[^}]*\}/);
  assert.doesNotMatch(html, /\.header\s*\{[^}]*border-bottom/);
  assert.match(html, /\.sign-date-year\s*\{[^}]*min-width:\s*20mm/);
  assert.match(html, /\.sign-date-md\s*\{[^}]*min-width:\s*14mm/);
  assert.match(html, /\.sheet\.is-portrait\s+\.sign-date-year\s*\{[^}]*min-width:\s*16mm/);
  assert.match(html, /\.sheet\.is-portrait\s+\.sign-date-md\s*\{[^}]*min-width:\s*11mm/);

  const vueSource = fs.readFileSync(
    path.join(webRoot, "src/views/outbound/receipt/components/DeliveryPrint.vue"),
    "utf8",
  );
  assert.equal((vueSource.match(/DELIVERY_DATE_LABELS\.outbound/g) || []).length, 3);
  assert.equal((vueSource.match(/DELIVERY_DATE_LABELS\.receipt/g) || []).length, 3);
  assert.doesNotMatch(vueSource, /<b>日期：<\/b>/);
  assert.doesNotMatch(vueSource, /日期：_+年_+月_+日/);
  assert.doesNotMatch(vueSource, /发货人/);
  assert.doesNotMatch(vueSource, /送货人/);
  assert.doesNotMatch(vueSource, /\.sheet-header\s*\{[^}]*border-bottom/);
  assert.match(vueSource, /sheet-date-year/);
  assert.match(vueSource, /sign-date-year/);
});
