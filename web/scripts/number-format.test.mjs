import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { buildSync } from "esbuild";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, "..");

async function loadNumberModule() {
  const entry = path.join(webRoot, "src/utils/number.ts");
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

test("normalizeQuantity and formatQuantity preserve decimals up to 3 places without showing decimals on integers", async () => {
  const { normalizeQuantity, formatQuantity } = await loadNumberModule();

  assert.equal(normalizeQuantity(1), 1);
  assert.equal(formatQuantity(1), "1");
  assert.equal(formatQuantity(1.0), "1");
  assert.equal(formatQuantity("50.000"), "50");

  assert.equal(normalizeQuantity(1.5), 1.5);
  assert.equal(formatQuantity("1.500"), "1.5");
  assert.equal(formatQuantity(2.25), "2.25");
  assert.equal(formatQuantity(0.001), "0.001");
  assert.equal(formatQuantity(1.125), "1.125");

  assert.equal(normalizeQuantity(1.2345), 1.235);
  assert.equal(formatQuantity(1.2345), "1.235");
  assert.equal(normalizeQuantity(1.9999), 2);
  assert.equal(formatQuantity(1.9999), "2");

  assert.equal(normalizeQuantity(-0), 0);
  assert.equal(formatQuantity(-0), "0");
  assert.equal(normalizeQuantity(null), undefined);
  assert.equal(normalizeQuantity(undefined), undefined);
  assert.equal(normalizeQuantity(""), undefined);
  assert.equal(formatQuantity(undefined), "");
});

test("formatDecimal3, formatMoney3, and formatUnitPrice3 always display at least 3 decimal places", async () => {
  const { formatDecimal3, formatMoney3, formatUnitPrice3 } =
    await loadNumberModule();

  assert.equal(formatDecimal3(0), "0.000");
  assert.equal(formatDecimal3(12), "12.000");
  assert.equal(formatDecimal3(12.5), "12.500");
  assert.equal(formatDecimal3(12.345), "12.345");
  assert.equal(formatDecimal3(12.3456), "12.346");

  assert.equal(formatMoney3(0), "0.000");
  assert.equal(formatMoney3(1234.5), "1,234.500");
  assert.equal(formatMoney3(1234.567), "1,234.567");

  assert.equal(formatUnitPrice3(12), "12.000");
  assert.equal(formatUnitPrice3(12.5), "12.500");
  assert.equal(formatUnitPrice3(12.345), "12.345");
  assert.equal(formatUnitPrice3(1.2345), "1.2345");
});

test("QuantityInput omits fixed precision and all receipt/plan quantity inputs use QuantityInput", () => {
  const quantityInputSrc = fs.readFileSync(
    path.join(webRoot, "src/components/Common/QuantityInput.vue"),
    "utf8",
  );
  assert.doesNotMatch(
    quantityInputSrc,
    /:precision=/,
    "QuantityInput must not force fixed decimal precision on el-input-number",
  );
  assert.match(quantityInputSrc, /inputmode="decimal"/);
  assert.match(quantityInputSrc, /normalizeQuantity/);

  const quantityFormFiles = [
    "src/views/outbound/receipt/components/Dispatch.vue",
    "src/components/Outbound/FastOutbound.vue",
    "src/views/outbound/receipt/components/Receipt.vue",
    "src/views/outbound/receipt/components/FinanceApprove.vue",
    "src/views/outbound/receipt/components/Correct.vue",
    "src/views/inbound/receipt/components/QuickInbound.vue",
    "src/views/inbound/receipt/components/FastInbound.vue",
    "src/views/inbound/receipt/components/FinanceApprove.vue",
    "src/views/inbound/receipt/components/Correct.vue",
    "src/views/plan/components/Item.vue",
  ];

  for (const rel of quantityFormFiles) {
    const src = fs.readFileSync(path.join(webRoot, rel), "utf8");
    assert.match(
      src,
      /<QuantityInput\b/,
      `${rel} should use QuantityInput for quantity fields`,
    );
  }

  assert.match(
    quantityInputSrc,
    /placeholder:\s*"请输入"/,
    "QuantityInput should provide a default placeholder when empty",
  );
  assert.match(
    quantityInputSrc,
    /valueOnClear:\s*null/,
    "QuantityInput should keep cleared inputs empty",
  );

  const receiptFormFiles = quantityFormFiles.filter(
    (rel) => !rel.startsWith("src/views/plan/"),
  );
  for (const rel of receiptFormFiles) {
    const src = fs.readFileSync(path.join(webRoot, rel), "utf8");
    assert.doesNotMatch(
      src,
      /\bquantity:\s*1\b/,
      `${rel} must not prefill new inbound/outbound line quantities with 1`,
    );
    assert.match(
      src,
      /\bquantity:\s*undefined\b/,
      `${rel} should initialize new inbound/outbound line quantities as empty (undefined)`,
    );
  }
});

test("outbound and inbound yellow vouchers and reports format unit price and money with 3 decimal places", () => {
  for (const rel of [
    "src/views/outbound/receipt/index.vue",
    "src/views/inbound/receipt/index.vue",
  ]) {
    const src = fs.readFileSync(path.join(webRoot, rel), "utf8");
    assert.match(src, /minimumFractionDigits:\s*3/, `${rel} money should use 3 decimals`);
    assert.match(src, /maximumFractionDigits:\s*3/, `${rel} money should use 3 decimals`);
    assert.match(src, /safe\.toFixed\(3\)/, `${rel} unit price should default to 3 decimals`);
  }

  for (const rel of [
    "src/views/outbound/report/index.vue",
    "src/views/inbound/report/index.vue",
  ]) {
    const src = fs.readFileSync(path.join(webRoot, rel), "utf8");
    assert.match(src, /minimumFractionDigits:\s*3/, `${rel} report money should use 3 decimals`);
    assert.doesNotMatch(src, /numFmt\s*=\s*"#,##0\.00"/, `${rel} Excel export should not truncate totals to 2 decimals`);
  }
});

test("Dispatch and FastOutbound convert date pickers via YYYY-MM-DD + parseBeijingDateStartUnix (no local-TZ value-format=X)", () => {
  for (const rel of [
    "src/views/outbound/receipt/components/Dispatch.vue",
    "src/components/Outbound/FastOutbound.vue",
  ]) {
    const src = fs.readFileSync(path.join(webRoot, rel), "utf8");
    assert.doesNotMatch(src, /value-format="X"/, `${rel} must not emit browser-local Unix seconds via value-format="X"`);
    assert.match(src, /value-format="YYYY-MM-DD"/, `${rel} should bind date pickers as YYYY-MM-DD`);
    assert.match(src, /parseBeijingDateStartUnix/, `${rel} should convert selected date to Beijing midnight Unix seconds`);
  }
});
