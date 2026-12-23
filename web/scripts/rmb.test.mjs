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

test("outbound index2 preserves yellow-paper blue-grid black-ink voucher layout and workflow actions", () => {
  const index2Path = path.join(webRoot, "src/views/outbound/receipt/index2.vue");
  const source = fs.readFileSync(index2Path, "utf8");

  assert.match(source, /voucher-sheet/, "index2.vue should render voucher paper cards");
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
});
