import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { buildSync } from "esbuild";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, "..");

async function loadMaterialQrModule() {
  const entry = path.join(webRoot, "src/utils/materialQr.ts");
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

test("canGenerateMaterialModelQrCode accepts non-Chinese models", async () => {
  const { canGenerateMaterialModelQrCode, normalizeMaterialModelForQr } =
    await loadMaterialQrModule();

  const validModels = [
    "RGV4102030035",
    "M10*50",
    "M10x50",
    "M10×50",
    "GB/T 5783-2016",
    "Q235B_8.8(A)",
    "[A-01] #2 / +3.5",
    "Φ25*3",
    "Ø20-304",
    "  RGV4102030035  ",
  ];

  for (const model of validModels) {
    assert.equal(
      canGenerateMaterialModelQrCode(model),
      true,
      `expected "${model}" to be eligible for QR generation`,
    );
  }

  assert.equal(normalizeMaterialModelForQr("  RGV4102030035  "), "RGV4102030035");
});

test("canGenerateMaterialModelQrCode rejects empty models, Chinese characters, and Chinese punctuation", async () => {
  const { canGenerateMaterialModelQrCode } = await loadMaterialQrModule();

  const invalidModels = [
    "",
    "   ",
    null,
    undefined,
    "螺栓",
    "RGV4102030035螺栓",
    "M10不锈钢",
    "螺絲",
    "𠮷A01",
    "【RGV4102030035】",
    "【A01",
    "A01】",
    "A01、A02",
    "M10（加长）",
    "M10（A）",
    "M10，M12",
    "M10。",
    "M10：A",
    "M10；A",
    "M10！",
    "M10？",
    "《GB5783》",
    "「A01」",
    "『A01』",
    "〔A01〕",
    "“A01”",
    "‘A01’",
    "M10——A",
    "M10……",
    "M10～20",
    "M10·A",
    "M10　A",
    "Ｍ１０",
  ];

  for (const model of invalidModels) {
    assert.equal(
      canGenerateMaterialModelQrCode(model),
      false,
      `expected ${JSON.stringify(model)} to be rejected for QR generation`,
    );
  }
});

test("buildMaterialQrFilename sanitizes filesystem characters", async () => {
  const { buildMaterialQrFilename } = await loadMaterialQrModule();
  assert.equal(
    buildMaterialQrFilename("GB/T 5783-2016*M10"),
    "material-qr-GB_T_5783-2016_M10.png",
  );
  assert.equal(buildMaterialQrFilename("   "), "material-qr-model.png");
});

test("material list view includes QR column guarded by non-Chinese model check", () => {
  const listPath = path.join(webRoot, "src/views/material/list/index.vue");
  const listSource = fs.readFileSync(listPath, "utf8");

  assert.match(
    listSource,
    /<el-table-column[^>]*label="二维码"/,
    "material list table must define a 二维码 column",
  );
  assert.match(
    listSource,
    /canGenerateMaterialModelQrCode\(row\.model\)/,
    "material list table must guard QR rendering with canGenerateMaterialModelQrCode(row.model)",
  );
  assert.match(
    listSource,
    /<MaterialModelQrCode\b/,
    "material list view must render MaterialModelQrCode for eligible models",
  );

  const compPath = path.join(
    webRoot,
    "src/views/material/list/components/MaterialModelQrCode.vue",
  );
  const compSource = fs.readFileSync(compPath, "utf8");
  assert.match(
    compSource,
    /canGenerateMaterialModelQrCode/,
    "MaterialModelQrCode must double-check model eligibility before generating QR",
  );
});
