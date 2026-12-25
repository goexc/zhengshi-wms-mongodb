import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, "..");

test("material list view displays all customer prices directly without popover collapse", () => {
  const listPath = path.join(webRoot, "src/views/material/list/index.vue");
  const source = fs.readFileSync(listPath, "utf8");

  const columnMatch = source.match(
    /<el-table-column[^>]*label="客户定价"[\s\S]*?<\/el-table-column>/,
  );
  assert.ok(columnMatch, "material list table must define a 客户定价 column");
  const columnBlock = columnMatch[0];

  assert.doesNotMatch(
    columnBlock,
    /<el-popover\b/,
    "客户定价 column must render all customer prices directly instead of hiding them in an el-popover",
  );
  assert.match(
    columnBlock,
    /v-for="[^"]*in sortedPrices\(row\)"/,
    "客户定价 column must iterate directly over sortedPrices(row)",
  );
  assert.match(
    columnBlock,
    /removeMaterialPrice\(/,
    "客户定价 column must preserve inline deletion for each customer price",
  );
});

test("material list table shows detail columns directly without row expand", () => {
  const listPath = path.join(webRoot, "src/views/material/list/index.vue");
  const source = fs.readFileSync(listPath, "utf8");

  assert.doesNotMatch(
    source,
    /<el-table-column[^>]*type="expand"/,
    "material list table must not render an expand column",
  );

  for (const label of [
    "材质",
    "表面处理",
    "强度等级",
    "安全库存",
    "创建人",
    "创建时间",
    "修改时间",
  ]) {
    assert.match(
      source,
      new RegExp(`<el-table-column[^>]*label="${label}"`),
      `material list table must directly render the ${label} column`,
    );
  }
});
