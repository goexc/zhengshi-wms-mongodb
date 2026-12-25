import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { buildSync } from "esbuild";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, "..");

async function loadRmbModule() {
  const entry = path.join(webRoot, "src/utils/rmb.ts");
  const result = buildSync({
    entryPoints: [entry],
    bundle: true,
    format: "esm",
    platform: "node",
    write: false,
  });
  const code = result.outputFiles[0].text;
  const encoded = Buffer.from(code, "utf8").toString("base64");
  return import(`data:text/javascript;base64,${encoded}`);
}

test("amountToChineseUppercase formats integer, decimal, zero and negative amounts", async () => {
  const { amountToChineseUppercase } = await loadRmbModule();
  assert.equal(amountToChineseUppercase(0), "零元整");
  assert.equal(amountToChineseUppercase(100), "壹佰元整");
  assert.equal(amountToChineseUppercase(10005), "壹万零伍元整");
  assert.equal(amountToChineseUppercase(100000), "壹拾万元整");
  assert.equal(amountToChineseUppercase(1234.56), "壹仟贰佰叁拾肆元伍角陆分");
  assert.equal(amountToChineseUppercase(100.5), "壹佰元伍角整");
  assert.equal(amountToChineseUppercase(100.05), "壹佰元零伍分");
  assert.equal(amountToChineseUppercase(0.08), "捌分");
  assert.equal(amountToChineseUppercase(0.5), "伍角整");
  assert.equal(amountToChineseUppercase(-50.2), "负伍拾元贰角整");
  assert.equal(amountToChineseUppercase(Number.NaN), "-");
});

test("outbound receipt index preserves yellow-paper voucher layout, wrapping search form, and split date pickers", () => {
  const indexPath = path.join(webRoot, "src/views/outbound/receipt/index.vue");
  const legacyIndex2Path = path.join(webRoot, "src/views/outbound/receipt/index2.vue");
  assert.equal(fs.existsSync(legacyIndex2Path), false, "duplicate index2.vue must be removed");
  const source = fs.readFileSync(indexPath, "utf8");

  assert.match(source, /voucher-sheet/, "index.vue should render voucher paper cards");
  assert.match(source, /--voucher-paper:\s*#fdf6d3/i, "should keep warm yellow voucher background");
  assert.match(source, /--voucher-blue:\s*#1b56a8/i, "should keep classic blue ledger border color");
  assert.match(source, /--voucher-ink:\s*#111827/i, "should keep dark black ink text color");
  assert.match(source, /OrderQrCode/, "should display inline order QR code on each voucher");
  assert.match(source, /openDispatchCreate/, "should support fast dispatch creation");
  assert.match(source, /openDispatchEdit/, "should support editing unsigned orders");
  assert.match(source, /openReceipt/, "should support receipt confirmation");
  assert.match(source, /openFinanceApprove/, "should support finance price review");
  assert.match(source, /openPrint/, "should support A5 laser delivery slip printing");
  assert.match(source, /canViewPrice/, "should respect price visibility permissions");
  assert.match(source, /white-space:\s*normal/, "outbound page must reset layout nowrap");
  assert.match(source, /class="search-quick-row"/, "outbound search form must separate quick radio filters into a dedicated row");
  assert.match(source, /class="search-grid"/, "outbound search form must use a fixed-column grid to prevent button drift");
  assert.match(source, /class="search-actions"/, "outbound search form must anchor query/reset actions in a dedicated trailing grid cell");
  assert.doesNotMatch(source, /type="(?:date|datetime)range"/, "outbound search form must not use date/datetime range picker");
  assert.equal((source.match(/<el-date-picker[\s\S]*?type="date"/g) || []).length, 2, "outbound search form should have two date pickers");
});

test("inbound receipt voucher and edit wizard display order code QR aligned with outbound style", () => {
  const inboundIndexPath = path.join(webRoot, "src/views/inbound/receipt/index.vue");
  const inboundSource = fs.readFileSync(inboundIndexPath, "utf8");
  assert.match(inboundSource, /OrderQrCode/, "inbound receipt page should reuse OrderQrCode component");
  assert.match(inboundSource, /class="voucher-qr-btn"/, "inbound voucher masthead should display inline clickable QR button");
  assert.match(inboundSource, /openQrCode/, "inbound receipt page should support enlarging receipt QR code");
  assert.match(inboundSource, /放大二维码/, "inbound voucher toolbar should include enlarge QR action");
  assert.match(inboundSource, /action === 'qrcode'/, "inbound receipt dialog should render enlarged QR code view");

  const quickInboundPath = path.join(webRoot, "src/views/inbound/receipt/components/QuickInbound.vue");
  const quickInboundSource = fs.readFileSync(quickInboundPath, "utf8");
  assert.match(quickInboundSource, /OrderQrCode/, "QuickInbound should display receipt QR code when editing");
  assert.match(quickInboundSource, /class="summary-qr"/, "QuickInbound step 3 summary card should align QR layout with Dispatch");

  const qrCompPath = path.join(webRoot, "src/views/outbound/receipt/components/OrderQrCode.vue");
  const qrCompSource = fs.readFileSync(qrCompPath, "utf8");
  assert.match(qrCompSource, /altPrefix\?:/, "OrderQrCode should accept custom altPrefix for inbound/outbound");
  assert.match(qrCompSource, /hint\?:/, "OrderQrCode should accept custom hint text");
  assert.match(qrCompSource, /subtitle\?:/, "OrderQrCode should accept custom subtitle");
});

test("material quote page splits first delivery filter into two date pickers (not datetimerange)", () => {
  const quotePath = path.join(webRoot, "src/views/material/quote/index.vue");
  const source = fs.readFileSync(quotePath, "utf8");

  assert.doesNotMatch(source, /type="(?:date|datetime)range"/, "material quote search form must not use range picker");
  assert.doesNotMatch(source, /type="datetime"/, "material quote search form must use date pickers rather than datetime pickers");
  assert.equal((source.match(/<el-date-picker[\s\S]*?type="date"/g) || []).length, 2, "material quote search form should have two date pickers");
  assert.match(source, /label="首次交付开始"/, "should render start date form item");
  assert.match(source, /label="首次交付结束"/, "should render end date form item");
  assert.equal((source.match(/value-format="YYYY-MM-DD"/g) || []).length, 2, "date pickers should submit YYYY-MM-DD directly");
});

test("no type=date el-date-picker across web/src uses value-format=X", () => {
  const walk = (dir) => {
    const out = [];
    for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
      const full = path.join(dir, entry.name);
      if (entry.isDirectory()) out.push(...walk(full));
      else if (entry.name.endsWith(".vue")) out.push(full);
    }
    return out;
  };
  const violations = [];
  for (const file of walk(path.join(webRoot, "src"))) {
    const text = fs.readFileSync(file, "utf8");
    const tags = text.match(/<el-date-picker\b[^>]*>/g) || [];
    for (const tag of tags) {
      if (/\btype="date(?:range)?"/.test(tag) && /\bvalue-format="X"/.test(tag)) {
        violations.push(`${path.relative(webRoot, file)}: ${tag.replace(/\s+/g, " ")}`);
      }
    }
  }
  assert.deepEqual(violations, [], `Found date pickers still using value-format="X":\n${violations.join("\n")}`);
});

test("outbound report preserves yellow-paper blue-grid black-ink statement layout with dual grouping and print", () => {
  const reportPath = path.join(webRoot, "src/views/outbound/report/index.vue");
  const source = fs.readFileSync(reportPath, "utf8");

  assert.match(source, /report-sheet/, "report page should render paper statement container");
  assert.match(source, /--voucher-paper:\s*#fdf6d3/i, "should share warm yellow paper palette");
  assert.match(source, /--voucher-blue:\s*#1b56a8/i, "should share classic blue ledger grid color");
  assert.match(source, /--voucher-ink:\s*#111827/i, "should share dark carbon ink text color");
  assert.match(source, /amountToChineseUppercase/, "should show Chinese uppercase total amount");
  assert.match(source, /viewMode/, "should support material/order dual grouping preview");
  assert.match(source, /exportByOrder/, "should preserve order Excel export");
  assert.match(source, /exportByMaterial/, "should preserve material Excel export");
  assert.match(source, /printReport/, "should support A4 landscape statement printing");
  assert.match(source, /border-collapse:\s*separate/, "sticky ledger table must use separate borders to avoid footer bleed-through");
  assert.match(source, /border-spacing:\s*0/, "separate border ledger table must have zero border spacing");
  assert.match(source, /&::-webkit-scrollbar\s*\{[\s\S]*?width:\s*0;/, "table wrapper must remove invisible vertical scrollbar gutter so rightmost column aligns with frame");
  assert.match(source, /\.voucher-sign-strip\s*\{[\s\S]*?border-top:/, "sign strip must own the crisp bottom border beneath sticky summary row");
});

test("inbound and outbound voucher meta-grids close the bottom row without unbordered blank columns", () => {
  const voucherCss = fs.readFileSync(path.join(webRoot, "src/styles/voucher.scss"), "utf8");
  assert.match(
    voucherCss,
    /\.meta-cell-full\s*\{[\s\S]*?grid-column:\s*1\s*\/\s*-1;[\s\S]*?border-right:\s*none;/,
    "voucher.scss must define .meta-cell-full spanning all columns with no right border",
  );

  for (const relPath of [
    "src/views/inbound/receipt/index.vue",
    "src/views/outbound/receipt/index.vue",
  ]) {
    const source = fs.readFileSync(path.join(webRoot, relPath), "utf8");
    assert.match(
      source,
      /:class="\{\s*'meta-cell-full':\s*canViewPrice\s*\}"/,
      `${relPath} should span the trailing meta cell across the full row when canViewPrice is true`,
    );
    assert.doesNotMatch(
      source,
      /meta-cell-span2/,
      `${relPath} must not keep stale meta-cell-span2 now that the 6-cell !canViewPrice grid fills 2 full rows`,
    );
  }
});

test("outbound and inbound search forms use fixed-column grid layout and bounded select widths to prevent query button drift", () => {
  const voucherCss = fs.readFileSync(path.join(webRoot, "src/styles/voucher.scss"), "utf8");
  assert.match(
    voucherCss,
    /\.search-quick-row\s*\{[\s\S]*?display:\s*flex;[\s\S]*?flex-wrap:\s*wrap;/,
    "voucher.scss must wrap quick radio filters without horizontal overflow",
  );
  assert.match(
    voucherCss,
    /\.search-grid\s*\{[\s\S]*?display:\s*grid;[\s\S]*?grid-template-columns:\s*repeat\(4,\s*minmax\(0,\s*1fr\)\);/,
    "voucher.scss must define a 4-column fixed-track grid using minmax(0, 1fr)",
  );
  assert.match(
    voucherCss,
    /\.search-actions\s*\{[\s\S]*?grid-column:\s*-2\s*\/\s*-1;/,
    "voucher.scss must anchor .search-actions in the trailing grid column",
  );
  assert.match(
    voucherCss,
    /--el-select-width:\s*100%;[\s\S]*?--el-date-editor-width:\s*100%;/,
    "voucher.scss must constrain select and date picker controls to 100% of their grid cell",
  );

  for (const relPath of [
    "src/views/outbound/receipt/index.vue",
    "src/views/inbound/receipt/index.vue",
  ]) {
    const source = fs.readFileSync(path.join(webRoot, relPath), "utf8");
    assert.match(source, /class="search-quick-row"/, `${relPath} must use .search-quick-row`);
    assert.match(source, /class="search-grid"/, `${relPath} must use .search-grid`);
    assert.match(source, /class="search-actions"/, `${relPath} must use .search-actions`);
    assert.doesNotMatch(
      source,
      /<el-form\b[^>]*\binline\b[^>]*class="search-form"|<el-form\b[^>]*class="search-form"[^>]*\binline\b/,
      `${relPath} search form must not rely on el-form inline flex flow`,
    );
  }

  const elementOverrideCss = fs.readFileSync(
    path.join(webRoot, "src/styles/element-override.scss"),
    "utf8",
  );
  assert.match(
    elementOverrideCss,
    /\.el-form--inline[\s\S]*?\.el-select\s*\{[\s\S]*?--el-select-width:\s*var\(--el-form-inline-content-width\);/,
    "element-override.scss must give inline form selects a fixed default width to avoid drift",
  );

  for (const relPath of [
    "src/components/Customer/CustomerPageItem.vue",
    "src/components/Supplier/SupplierPageItem.vue",
  ]) {
    const source = fs.readFileSync(path.join(webRoot, relPath), "utf8");
    assert.match(source, /:placeholder="placeholder"/, `${relPath} must bind placeholder`);
    assert.match(source, /:title=/, `${relPath} must expose full selected name on hover`);
    assert.match(source, /width\?:\s*string/, `${relPath} must support optional width prop`);
  }
});
