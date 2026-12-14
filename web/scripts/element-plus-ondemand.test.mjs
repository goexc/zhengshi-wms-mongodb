import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";

const scriptsDir = path.dirname(fileURLToPath(import.meta.url));
const webSrcDir = path.resolve(scriptsDir, "../src");

function walkSourceFiles(dir) {
  const files = [];
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) {
      files.push(...walkSourceFiles(full));
    } else if (entry.name.endsWith(".vue") || entry.name.endsWith(".ts")) {
      files.push(full);
    }
  }
  return files;
}

function kebabToPascal(tag) {
  return tag
    .split("-")
    .map((part) => part.charAt(0).toUpperCase() + part.slice(1))
    .join("");
}

test("Element Plus on-demand registry covers every <el-*> tag used across web/src", () => {
  const pluginPath = path.join(webSrcDir, "plugins/element-plus.ts");
  const pluginSource = fs.readFileSync(pluginPath, "utf8");

  const listMatch = pluginSource.match(
    /const ELEMENT_PLUS_COMPONENTS[\s\S]*?=\s*\[([\s\S]*?)\];/,
  );
  assert.ok(listMatch, "ELEMENT_PLUS_COMPONENTS array must exist in plugins/element-plus.ts");

  const registered = new Set(
    [...listMatch[1].matchAll(/\b(El[A-Z][A-Za-z0-9]+)\b/g)].map((m) => m[1]),
  );

  const missing = [];
  for (const file of walkSourceFiles(webSrcDir)) {
    const content = fs.readFileSync(file, "utf8");
    // Match actual Vue template opening tags like <el-button> or <el-date-picker
    for (const m of content.matchAll(/<(el-[a-z][a-z0-9-]*)(?=[\s/>])/gi)) {
      const tag = m[1].toLowerCase();
      if (tag.endsWith("--")) continue;
      const pascal = kebabToPascal(tag);
      if (!registered.has(pascal)) {
        missing.push(`${path.relative(webSrcDir, file)} -> <${tag}> (${pascal})`);
      }
    }
  }

  assert.deepEqual(
    missing,
    [],
    `Found unregistered Element Plus components:\n${missing.join("\n")}`,
  );
});

test("main.ts uses on-demand Element Plus plugin instead of full eager bundle or icons", () => {
  const mainSource = fs.readFileSync(path.join(webSrcDir, "main.ts"), "utf8");
  assert.doesNotMatch(mainSource, /import\s+ElementPlus\s+from\s+["']element-plus["']/);
  assert.doesNotMatch(mainSource, /element-plus\/dist\/index\.css/);
  assert.doesNotMatch(mainSource, /@element-plus\/icons-vue/);
  assert.match(mainSource, /setupElementPlus/);
});
