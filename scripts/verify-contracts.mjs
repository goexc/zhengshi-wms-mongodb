#!/usr/bin/env node
/**
 * 正时 WMS 跨端契约校检器（单一真相源：api/main.api + api/apis/*.api）
 *
 * 校检范围：
 * 1. 后端 .api 结构卫生（防 struct tag 错引号、防无效 lowercase required_if）
 * 2. Web 管理后台（web/src/api/**）路由与核心 DTO/枚举对齐
 * 3. 移动端 App（App/services/**、App/types/**）路由与核心 DTO 对齐
 * 4. Windows 桌面端（WindowsApp/internal/api/**）核心 DTO JSON tag 对齐
 */

import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, "..");

const errors = [];
const stats = {
  backendRoutes: 0,
  backendStructs: 0,
  webRoutesChecked: 0,
  webLegacyAllowed: 0,
  appRoutesChecked: 0,
  dtoChecks: 0,
  enumChecks: 0,
};

function fail(msg) {
  errors.push(msg);
}

function readUtf8(relPath) {
  return fs.readFileSync(path.join(repoRoot, relPath), "utf8").replace(/\r\n/g, "\n");
}

function walkFiles(dirRel, extFilter) {
  const result = [];
  const rootAbs = path.join(repoRoot, dirRel);
  if (!fs.existsSync(rootAbs)) return result;
  const stack = [rootAbs];
  while (stack.length > 0) {
    const current = stack.pop();
    for (const entry of fs.readdirSync(current, { withFileTypes: true })) {
      const full = path.join(current, entry.name);
      if (entry.isDirectory()) {
        stack.push(full);
      } else if (!extFilter || extFilter(entry.name)) {
        result.push(path.relative(repoRoot, full).replace(/\\/g, "/"));
      }
    }
  }
  return result.sort();
}

function normalizeRoutePath(prefix, routePath) {
  const cleanPrefix = (prefix || "").trim().replace(/^\/+|\/+$/g, "");
  const cleanPath = (routePath || "").trim().replace(/^\/+|\/+$/g, "");
  const parts = [];
  if (cleanPrefix) parts.push(cleanPrefix);
  if (cleanPath) parts.push(cleanPath);
  return "/" + parts.join("/");
}

// ---------------------------------------------------------------------------
// 1. 解析后端单一真相源：api/main.api + api/apis/*.api
// ---------------------------------------------------------------------------
function parseBackendRoutes() {
  const content = readUtf8("api/main.api");
  const routes = new Set();

  let inServer = false;
  let inService = false;
  let currentPrefix = "";

  for (const rawLine of content.split("\n")) {
    const line = rawLine.replace(/\/\/.*$/, "").trim();
    if (!line) continue;

    if (line.startsWith("@server")) {
      inServer = true;
      currentPrefix = "";
      if (line.includes(")")) inServer = false;
      continue;
    }
    if (inServer) {
      const prefixMatch = line.match(/^prefix\s*:\s*([^\s,)]+)/);
      if (prefixMatch) {
        currentPrefix = prefixMatch[1].replace(/^["']|["']$/g, "");
      }
      if (line.includes(")")) {
        inServer = false;
      }
      continue;
    }

    if (/^service\s+\w+\s*\{/.test(line)) {
      inService = true;
      continue;
    }
    if (inService && line === "}") {
      inService = false;
      currentPrefix = "";
      continue;
    }

    if (inService) {
      const m = line.match(/^(get|post|put|delete|patch)\s+([^\s(]+)/i);
      if (m) {
        const method = m[1].toUpperCase();
        const fullPath = normalizeRoutePath(currentPrefix, m[2]);
        routes.add(`${method} ${fullPath}`);
      }
    }
  }

  // 补充在 api/main.go 与 app_version/router.go 中手工注册的非 goctl 端点
  routes.add("POST /app/version/upload");
  routes.add("GET /app/version/download");

  return routes;
}

function parseBackendStructs() {
  const apiFiles = walkFiles("api/apis", (name) => name.endsWith(".api"));
  const structs = new Map();

  for (const rel of apiFiles) {
    const content = readUtf8(rel);
    const lines = content.split("\n");

    // 卫生检查：不允许 struct tag 出现 comment:"..."" 双引号错误，不允许小写 required_if=type
    lines.forEach((line, idx) => {
      if (/comment:"[^"]*""/.test(line)) {
        fail(`[API Hygiene] ${rel}:${idx + 1} 存在多余双引号 struct tag: ${line.trim()}`);
      }
      if (/(required_if|excluded_if)=type\b/.test(line)) {
        fail(`[API Hygiene] ${rel}:${idx + 1} 使用了小写字段名 type（validator 需使用 Go 字段名 Type）`);
      }
    });

    let currentType = null;
    for (const rawLine of lines) {
      const line = rawLine.replace(/\/\/.*$/, "").trim();
      if (!line) continue;

      const typeMatch = line.match(/^type\s+([A-Za-z0-9_]+)\s*\{/);
      if (typeMatch) {
        currentType = {
          file: rel,
          fields: new Map(), // tagKey -> { fieldName, goType, oneof: string[] }
        };
        structs.set(typeMatch[1], currentType);
        continue;
      }
      if (currentType && line === "}") {
        currentType = null;
        continue;
      }
      if (currentType) {
        const fieldMatch = line.match(/^([A-Za-z0-9_]+)\s+([^\s`]+)\s+`([^`]+)`/);
        if (fieldMatch) {
          const [, fieldName, goType, tagStr] = fieldMatch;
          const jsonMatch = tagStr.match(/(?:json|form):"([^",]+)/);
          const oneofMatch = tagStr.match(/oneof=([^",]+)/);
          if (jsonMatch) {
            currentType.fields.set(jsonMatch[1], {
              fieldName,
              goType,
              oneof: oneofMatch ? oneofMatch[1].trim().split(/\s+/) : [],
            });
          }
        }
      }
    }
  }

  return structs;
}

// ---------------------------------------------------------------------------
// 2. 审计 Web API 路由与核心 DTO/枚举
// ---------------------------------------------------------------------------
const KNOWN_WEB_LEGACY_ROUTES = new Set([
  // 用户明确要求暂不下线的 Web 活跃/历史接口封装
  "PUT /outbound",
  "PATCH /outbound/check",
  // 历史遗留未调用的接口封装
  "POST /logout",
  "GET /carrier/list",
  "GET /inbound/receipt/list",
  "PATCH /inbound/receipt/material",
  "GET /material/list",
  "GET /supplier/orders",
  "DELETE /supplier/orders",
]);

function auditWebRoutes(backendRoutes) {
  const webApiFiles = walkFiles("web/src/api", (name) => name === "index.ts");

  for (const rel of webApiFiles) {
    const content = readUtf8(rel);
    const enumMap = new Map();

    // 提取 enum API { KEY = "/path", ... }
    const enumRegex = /enum\s+API\s*\{([\s\S]*?)\}/g;
    let em;
    while ((em = enumRegex.exec(content)) !== null) {
      const body = em[1];
      const itemRegex = /([A-Z0-9_]+)\s*=\s*["'`]([^"'`]+)["'`]/g;
      let im;
      while ((im = itemRegex.exec(body)) !== null) {
        enumMap.set(im[1], im[2].trim().replace(/\/+$/, "") || "/");
      }
    }

    // 提取 request.(get|post|put|patch|delete)<...>(API.XXX | "/path")
    const reqRegex = /request\.(get|post|put|patch|delete)\s*(?:<[^>]*>)?\s*\(\s*(?:API\.([A-Z0-9_]+)|["']([^"']+)["'])/g;
    let rm;
    while ((rm = reqRegex.exec(content)) !== null) {
      const method = rm[1].toUpperCase();
      const rawPath = rm[2] ? enumMap.get(rm[2]) : rm[3];
      if (!rawPath || !rawPath.startsWith("/")) continue;
      const normalizedPath = rawPath.replace(/\/+$/, "") || "/";
      const contract = `${method} ${normalizedPath}`;
      stats.webRoutesChecked++;

      if (!backendRoutes.has(contract)) {
        if (KNOWN_WEB_LEGACY_ROUTES.has(contract)) {
          stats.webLegacyAllowed++;
        } else {
          fail(`[Web Route Drift] ${rel} 调用了后端未注册接口: ${contract}`);
        }
      }
    }
  }
}

function parseTsInterfaces(relPath) {
  const content = readUtf8(relPath);
  const interfaces = new Map();
  const ifaceRegex = /export\s+interface\s+([A-Za-z0-9_]+)\s*\{([\s\S]*?)\n\}/g;
  let m;
  while ((m = ifaceRegex.exec(content)) !== null) {
    const fields = new Set();
    for (const rawLine of m[2].split("\n")) {
      const line = rawLine.replace(/\/\/.*$/, "").trim();
      const fm = line.match(/^([A-Za-z0-9_]+)\??\s*:/);
      if (fm) fields.add(fm[1]);
    }
    interfaces.set(m[1], fields);
  }
  return interfaces;
}

function assertDtoFieldsMatch(label, backendStructs, backendType, clientFields, requiredFields) {
  const bStruct = backendStructs.get(backendType);
  if (!bStruct) {
    fail(`[DTO Check] 后端未找到类型 ${backendType} (${label})`);
    return;
  }
  for (const field of requiredFields) {
    stats.dtoChecks++;
    if (!bStruct.fields.has(field)) {
      fail(`[DTO Check] 后端 ${backendType} 缺少预期字段 '${field}' (${label})`);
    }
    if (!clientFields.has(field)) {
      fail(`[DTO Check] ${label} 缺少后端字段 '${field}' (对比 ${backendType})`);
    }
  }
}

function auditWebDtosAndEnums(backendStructs) {
  const checks = [
    {
      file: "web/src/api/customer/types.ts",
      tsType: "Customer",
      backendType: "Customer",
      fields: ["id", "name", "code", "receivable_balance", "credit_balance", "status"],
    },
    {
      file: "web/src/api/supplier/types.ts",
      tsType: "Supplier",
      backendType: "Supplier",
      fields: ["id", "name", "code", "payable_balance", "prepaid_balance", "status"],
    },
    {
      file: "web/src/api/supplier/types.ts",
      tsType: "PartnerTransaction",
      backendType: "PartnerTransaction",
      fields: ["id", "code", "partner_id", "transaction_type", "direction", "status", "source_code", "time", "amount", "remark", "annex"],
    },
    {
      file: "web/src/api/supplier/types.ts",
      tsType: "PartnerTransactionPaginate",
      backendType: "PartnerTransactionPaginate",
      fields: ["total", "payable_balance", "prepaid_balance", "list"],
    },
    {
      file: "web/src/api/carrier/types.ts",
      tsType: "Carrier",
      backendType: "Carrier",
      fields: ["id", "name", "code", "payable_balance", "prepaid_balance", "status"],
    },
    {
      file: "web/src/api/plan/types.ts",
      tsType: "Plan",
      backendType: "Plan",
      fields: ["id", "type", "status", "supplier_id", "customer_id", "material_id", "material_quantity", "deadline"],
    },
    {
      file: "web/src/api/app_version/types.ts",
      tsType: "AppVersionItem",
      backendType: "AppVersionItem",
      fields: ["id", "platform", "app_id", "version_name", "version_code", "force_update", "status", "download_url", "download_count", "sha256"],
    },
    {
      file: "web/src/api/app_version/types.ts",
      tsType: "AppVersionUploadData",
      backendType: "AppVersionUploadData",
      fields: ["file_name", "original_file_name", "file_size", "sha256", "parsed_package_name", "parsed_version_name", "parsed_version_code"],
    },
  ];

  const cache = new Map();
  for (const item of checks) {
    if (!cache.has(item.file)) {
      cache.set(item.file, parseTsInterfaces(item.file));
    }
    const ifaceFields = cache.get(item.file).get(item.tsType);
    if (!ifaceFields) {
      fail(`[Web DTO] ${item.file} 中未找到 interface ${item.tsType}`);
      continue;
    }
    assertDtoFieldsMatch(`Web ${item.tsType}`, backendStructs, item.backendType, ifaceFields, item.fields);
  }

  // 校检关键枚举值与后端 .api oneof 一致
  const appVersionCheck = backendStructs.get("AppVersionCheckRequest");
  const platforms = appVersionCheck?.fields.get("platform")?.oneof || [];
  stats.enumChecks++;
  for (const p of ["android", "windows"]) {
    if (!platforms.includes(p)) {
      fail(`[Enum Check] 后端 AppVersionCheckRequest.platform 缺少 '${p}'`);
    }
  }
  const webAppVersionEnum = readUtf8("web/src/enums/app_version.ts");
  for (const p of ["android", "windows"]) {
    stats.enumChecks++;
    if (!webAppVersionEnum.includes(`"${p}"`) && !webAppVersionEnum.includes(`'${p}'`)) {
      fail(`[Enum Check] web/src/enums/app_version.ts 缺少平台枚举 '${p}'`);
    }
  }

  const planAdd = backendStructs.get("PlanAddRequest");
  const planTypes = planAdd?.fields.get("type")?.oneof || [];
  const webPlanEnum = readUtf8("web/src/enums/plan.ts");
  for (const t of planTypes) {
    stats.enumChecks++;
    if (!webPlanEnum.includes(t)) {
      fail(`[Enum Check] web/src/enums/plan.ts 缺少计划类型 '${t}'`);
    }
  }
}

// ---------------------------------------------------------------------------
// 3. 审计移动端 App 路由与核心 DTO
// ---------------------------------------------------------------------------
function auditAppRoutesAndDtos(backendRoutes, backendStructs) {
  const serviceFiles = walkFiles("App/services", (name) => name.endsWith(".ts"));

  for (const rel of serviceFiles) {
    const content = readUtf8(rel);
    // 匹配 request({ url: "/xxx", method: "GET" }) 及 url: cond ? "/a" : "/b"
    const callRegex = /request\s*(?:<[^>]*>)?\s*\(\s*\{([\s\S]*?)\}\s*\)/g;
    let m;
    while ((m = callRegex.exec(content)) !== null) {
      const objBody = m[1];
      const methodMatch = objBody.match(/method\s*:\s*["'](GET|POST|PUT|PATCH|DELETE)["']/i);
      const method = (methodMatch ? methodMatch[1] : "GET").toUpperCase();
      const urlBlockMatch = objBody.match(/url\s*:\s*([^,\n}]+)/);
      if (!urlBlockMatch) continue;
      const urlExpr = urlBlockMatch[1];
      const literals = [...urlExpr.matchAll(/["'](\/[a-zA-Z0-9_/-]+)["']/g)].map((x) => x[1]);
      for (const literal of literals) {
        if (literal.startsWith("/pages/")) continue;
        const normalized = literal.replace(/\/+$/, "") || "/";
        const contract = `${method} ${normalized}`;
        stats.appRoutesChecked++;
        if (!backendRoutes.has(contract)) {
          fail(`[App Route Drift] ${rel} 调用了后端未注册接口: ${contract}`);
        }
      }
    }
  }

  // 校检 App/types/update.ts 包含核心版本检测字段
  const updateTypes = readUtf8("App/types/update.ts");
  const appCheckBackend = backendStructs.get("AppVersionCheckData");
  for (const field of ["has_update", "update_mode", "latest_version_name", "latest_version_code", "download_url", "sha256"]) {
    stats.dtoChecks++;
    if (!appCheckBackend?.fields.has(field)) {
      fail(`[DTO Check] 后端 AppVersionCheckData 缺少 '${field}'`);
    }
    if (!updateTypes.includes(field)) {
      fail(`[App DTO] App/types/update.ts 缺少字段 '${field}'`);
    }
  }
}

// ---------------------------------------------------------------------------
// 4. 审计 WindowsApp 核心 DTO JSON Tags
// ---------------------------------------------------------------------------
function auditWindowsDtos(backendStructs) {
  const goFiles = walkFiles("WindowsApp/internal/api", (name) => name.endsWith(".go") && !name.endsWith("_test.go"));
  const allGoContent = goFiles.map((f) => readUtf8(f)).join("\n");

  const requiredGoJsonTags = [
    { backendType: "Customer", fields: ["receivable_balance", "credit_balance"] },
    { backendType: "OutboundOrderItem", fields: ["id", "code", "status", "total_amount", "annex"] },
    { backendType: "AppVersionCheckData", fields: ["has_update", "update_mode", "latest_version_name", "latest_version_code", "download_url", "sha256"] },
    { backendType: "OutboundRemovePreview", fields: ["preview_token", "allowed", "block_reason", "receivable_reduction", "credit_after"] },
  ];

  for (const group of requiredGoJsonTags) {
    const bStruct = backendStructs.get(group.backendType);
    if (!bStruct) {
      fail(`[Windows DTO] 后端未找到类型 ${group.backendType}`);
      continue;
    }
    for (const field of group.fields) {
      stats.dtoChecks++;
      if (!bStruct.fields.has(field)) {
        fail(`[Windows DTO] 后端 ${group.backendType} 缺少字段 '${field}'`);
      }
      if (!allGoContent.includes(`json:"${field}`)) {
        fail(`[Windows DTO] WindowsApp/internal/api 缺少 JSON tag '${field}' (对比 ${group.backendType})`);
      }
    }
  }
}

// ---------------------------------------------------------------------------
// 执行全量审计
// ---------------------------------------------------------------------------
const backendRoutes = parseBackendRoutes();
const backendStructs = parseBackendStructs();
stats.backendRoutes = backendRoutes.size;
stats.backendStructs = backendStructs.size;

if (stats.backendRoutes < 80) {
  fail(`后端路由解析数量异常偏低 (${stats.backendRoutes})，请检查 api/main.api 解析器`);
}

auditWebRoutes(backendRoutes);
auditWebDtosAndEnums(backendStructs);
auditAppRoutesAndDtos(backendRoutes, backendStructs);
auditWindowsDtos(backendStructs);

console.log("=== 正时 WMS 跨端契约校检报告 ===");
console.log(`后端单一真相源: ${stats.backendRoutes} 条路由, ${stats.backendStructs} 个 .api 结构体`);
console.log(`Web 端路由核验: ${stats.webRoutesChecked} 条 (其中已登记历史保留 ${stats.webLegacyAllowed} 条)`);
console.log(`App 端路由核验: ${stats.appRoutesChecked} 条`);
console.log(`跨端 DTO 字段核验: ${stats.dtoChecks} 项 | 枚举核验: ${stats.enumChecks} 项`);

if (errors.length > 0) {
  console.error(`\n[FAIL] 发现 ${errors.length} 项契约漂移或卫生错误:`);
  for (const err of errors) {
    console.error(`  - ${err}`);
  }
  process.exit(1);
}

console.log("[PASS] 四端路由、DTO 与枚举契约校检全部通过。");
