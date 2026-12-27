#!/usr/bin/env node
/**
 * 正时 WMS 跨端契约校检器（单一真相源：api/main.api + api/apis/*.api）
 *
 * 校检范围：
 * 1. 后端 .api 结构卫生与可观测性门禁（防 struct tag 错引号、防无效 lowercase required_if、
 *    防 validate:"omitempty" 缺 ,optional、防 handler 出现 fmt.Print*、校验 /healthz & /readyz）
 * 2. Web 管理后台（web/src/api/** 全部 .ts，含非 index.ts 与动态路由）路由、DTO 字段及原始类型、枚举对齐
 * 3. 移动端 App（App/services/**、App/types/**）路由与核心 DTO 对齐
 * 4. Windows 桌面端（WindowsApp/src/ZhengshiWMS.Core/**）C# 路由注册表与 DTO 字段及类型对齐
 *
 * 可选参数：
 *   --export-schema <filepath>  导出基于 .api 单一真相源的结构化 JSON 契约清单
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
  winRoutesChecked: 0,
  dtoChecks: 0,
  typeChecks: 0,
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

function goTypeCategory(goType) {
  const clean = (goType || "").trim().replace(/^\*/, "");
  if (clean.startsWith("[]")) return "array";
  if (clean === "string") return "string";
  if (clean === "bool") return "boolean";
  if (/^(u?int(8|16|32|64)?|float(32|64))$/.test(clean)) return "number";
  return "object";
}

function tsTypeCategory(tsType) {
  const clean = (tsType || "")
    .replace(/\/\/.*$/, "")
    .replace(/;.*$/, "")
    .trim();
  if (!clean) return "unknown";
  if (clean.endsWith("[]") || /^Array</.test(clean)) return "array";
  if (/^string(\s*\|\s*(null|undefined))?$/.test(clean) || /^["'][^"']+["'](\s*\|\s*["'][^"']+["'])*$/.test(clean)) {
    return "string";
  }
  if (/^number(\s*\|\s*(null|undefined))?$/.test(clean)) return "number";
  if (/^boolean(\s*\|\s*(null|undefined))?$/.test(clean)) return "boolean";
  return "other";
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
  routes.add("GET /healthz");
  routes.add("GET /readyz");

  return routes;
}

function parseBackendStructs() {
  const apiFiles = walkFiles("api/apis", (name) => name.endsWith(".api"));
  const structs = new Map();

  for (const rel of apiFiles) {
    const content = readUtf8(rel);
    const lines = content.split("\n");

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
          fields: new Map(), // tagKey -> { fieldName, goType, optional, oneof: string[] }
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
          const bindMatch = tagStr.match(/(?:json|form):"([^"]+)"/);
          const oneofMatch = tagStr.match(/oneof=([^",]+)/);
          if (bindMatch) {
            const parts = bindMatch[1].split(",");
            const key = parts[0];
            const optional = parts.some((p) => p === "optional" || p.startsWith("default="));
            currentType.fields.set(key, {
              fieldName,
              goType,
              optional,
              oneof: oneofMatch ? oneofMatch[1].trim().split(/\s+/).filter(Boolean) : [],
            });
          }
        }
      }
    }
  }

  return structs;
}

// ---------------------------------------------------------------------------
// 2. 审计 Web API 路由（全量 .ts 文件 + 模板字符串 + 动态 endpoint）与 DTO/类型/枚举
// ---------------------------------------------------------------------------
const KNOWN_WEB_LEGACY_ROUTES = new Set([
  // 用户明确要求暂不下线的 Web 活跃/历史接口封装
  "PUT /outbound",
  "PATCH /outbound/check",
  // 历史遗留未调用的接口封装
  "GET /carrier/list",
  "GET /material/list",
  "GET /supplier/orders",
  "DELETE /supplier/orders",
]);

function stripJsComments(source) {
  return source
    .replace(/\/\*[\s\S]*?\*\//g, "")
    .replace(/(^|[^:\\])\/\/.*$/gm, "$1");
}

function expandWebUrlExpr(expr, enumMap) {
  const trimmed = (expr || "").trim();
  if (!trimmed) return [];

  const apiEnum = trimmed.match(/^API\.([A-Z0-9_]+)$/);
  if (apiEnum) {
    const val = enumMap.get(apiEnum[1]);
    return val ? [val] : [];
  }

  // 直接字符串或模板字面量（不含 ${...}）
  const literal = trimmed.match(/^["'`]([^"'`${}]+)["'`]$/);
  if (literal) {
    return [literal[1]];
  }

  // 模板字符串中的 endpoint(kind) 动态展开（customer_documents/index.ts）
  if (/^endpoint\s*\(\s*kind\s*\)$/.test(trimmed)) {
    return ["/customer/acceptance", "/customer/invoice"];
  }
  const tplEndpoint = trimmed.match(/^`\$\{endpoint\(kind\)\}(\/[a-zA-Z0-9_/-]+)`$/);
  if (tplEndpoint) {
    return [
      `/customer/acceptance${tplEndpoint[1]}`,
      `/customer/invoice${tplEndpoint[1]}`,
    ];
  }

  // 模板字符串包含 ${API.XXX} 或字面量前缀
  const tplApi = trimmed.match(/^`\$\{API\.([A-Z0-9_]+)\}([^$`]*)`$/);
  if (tplApi && enumMap.has(tplApi[1])) {
    const suffix = tplApi[2].split("?")[0];
    return [`${enumMap.get(tplApi[1])}${suffix}`];
  }

  return [];
}

function auditWebRoutes(backendRoutes) {
  const webApiFiles = walkFiles(
    "web/src/api",
    (name) => name.endsWith(".ts") && name !== "types.ts",
  );

  for (const rel of webApiFiles) {
    const content = stripJsComments(readUtf8(rel));
    const enumMap = new Map();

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

    const reqRegex = /request\.(get|post|put|patch|delete)\s*(?:<[\s\S]*?>)?\s*\(\s*([^,)\n]+)/g;
    let rm;
    while ((rm = reqRegex.exec(content)) !== null) {
      const method = rm[1].toUpperCase();
      const paths = expandWebUrlExpr(rm[2], enumMap);
      for (const rawPath of paths) {
        if (!rawPath || !rawPath.startsWith("/")) continue;
        const normalizedPath = rawPath.split("?")[0].replace(/\/+$/, "") || "/";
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
}

function parseTsInterfaces(relPath) {
  const content = stripJsComments(readUtf8(relPath));
  const interfaces = new Map(); // ifaceName -> Map<fieldName, tsTypeString>
  const ifaceRegex = /export\s+interface\s+([A-Za-z0-9_]+)(?:\s+extends\s+[^{]+)?\s*\{([\s\S]*?)\n\}/g;
  let m;
  while ((m = ifaceRegex.exec(content)) !== null) {
    const fields = new Map();
    for (const rawLine of m[2].split("\n")) {
      const line = rawLine.replace(/\/\/.*$/, "").trim();
      const fm = line.match(/^([A-Za-z0-9_]+)\??\s*:\s*([^;]+)/);
      if (fm) fields.set(fm[1], fm[2].trim());
    }
    interfaces.set(m[1], fields);
  }
  return interfaces;
}

function assertWebDtoMatches(label, backendStructs, backendType, clientFields, requiredFields) {
  const bStruct = backendStructs.get(backendType);
  if (!bStruct) {
    fail(`[DTO Check] 后端未找到类型 ${backendType} (${label})`);
    return;
  }
  for (const field of requiredFields) {
    stats.dtoChecks++;
    const bField = bStruct.fields.get(field);
    if (!bField) {
      fail(`[DTO Check] 后端 ${backendType} 缺少预期字段 '${field}' (${label})`);
      continue;
    }
    if (!clientFields.has(field)) {
      fail(`[DTO Check] ${label} 缺少后端字段 '${field}' (对比 ${backendType})`);
      continue;
    }
    const goCat = goTypeCategory(bField.goType);
    const tsCat = tsTypeCategory(clientFields.get(field));
    if (goCat !== "object" && tsCat !== "other" && tsCat !== "unknown") {
      stats.typeChecks++;
      if (goCat !== tsCat) {
        fail(
          `[Type Drift] ${label}.${field} 类型不匹配: Web 为 '${clientFields.get(field)}' (${tsCat}), 后端 ${backendType}.${bField.fieldName} 为 '${bField.goType}' (${goCat})`,
        );
      }
    }
  }
}

function auditWebDtosAndEnums(backendStructs) {
  const checks = [
    {
      file: "web/src/api/operating_entity/types.ts",
      tsType: "OperatingEntity",
      backendType: "OperatingEntity",
      fields: ["id", "code", "name", "short_name", "taxpayer_type", "taxpayer_type_label", "unified_social_credit_identifier", "legal_representative", "address", "contact", "bank_name", "bank_account", "is_default", "status", "status_label", "sort_id", "remark"],
    },
    {
      file: "web/src/api/operating_entity/types.ts",
      tsType: "OperatingEntityOption",
      backendType: "OperatingEntityOption",
      fields: ["id", "code", "name", "short_name", "taxpayer_type", "is_default", "status", "sort_id"],
    },
    {
      file: "web/src/api/customer/types.ts",
      tsType: "Customer",
      backendType: "Customer",
      fields: ["id", "name", "code", "receivable_balance", "credit_balance", "status", "operating_entity_id", "operating_entity_name", "operating_entity_short_name"],
    },
    {
      file: "web/src/api/supplier/types.ts",
      tsType: "Supplier",
      backendType: "Supplier",
      fields: ["id", "name", "code", "payable_balance", "prepaid_balance", "status", "operating_entity_id", "operating_entity_name", "operating_entity_short_name"],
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
      fields: ["id", "name", "code", "payable_balance", "prepaid_balance", "status", "operating_entity_id", "operating_entity_name", "operating_entity_short_name"],
    },
    {
      file: "web/src/api/outbound/types.ts",
      tsType: "OutboundOrder",
      backendType: "OutboundOrderItem",
      fields: ["id", "code", "type", "status", "customer_id", "customer_name", "operating_entity_id", "operating_entity_name", "operating_entity_short_name"],
    },
    {
      file: "web/src/api/inbound/types.ts",
      tsType: "InboundReceipt",
      backendType: "InboundReceipt",
      fields: ["id", "code", "status", "type", "supplier_id", "customer_id", "operating_entity_id", "operating_entity_name", "operating_entity_short_name"],
    },
    {
      file: "web/src/api/inbound/types.ts",
      tsType: "InboundReceiveMaterial",
      backendType: "InboundReceiveMaterial",
      fields: ["id", "index", "price", "name", "model", "unit", "actual_quantity", "status"],
    },
    {
      file: "web/src/api/material/types.ts",
      tsType: "Material",
      backendType: "Material",
      fields: ["id", "image", "name", "model", "material", "specification", "surface_treatment", "strength_grade", "quantity", "unit", "remark", "prices", "creator", "creator_name", "created_at", "updated_at"],
    },
    {
      file: "web/src/api/material/types.ts",
      tsType: "MaterialRequest",
      backendType: "MaterialRequest",
      fields: ["id", "name", "model", "image", "material", "specification", "surface_treatment", "strength_grade", "quantity", "unit", "remark", "price"],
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
    {
      file: "web/src/api/user/types.ts",
      tsType: "ChangePasswordRequest",
      backendType: "ProfilePasswordRequest",
      fields: ["old_password", "password"],
    },
    {
      file: "web/src/api/outbound/types.ts",
      tsType: "OutboundRecentCustomerItem",
      backendType: "OutboundRecentCustomerItem",
      fields: ["customer_id", "customer_name", "customer_code", "default_tax_mode", "operating_entity_id", "operating_entity_name", "operating_entity_short_name", "order_count", "last_created_at"],
    },
    {
      file: "web/src/api/inbound/types.ts",
      tsType: "InboundRecentSupplierItem",
      backendType: "InboundRecentSupplierItem",
      fields: ["supplier_id", "supplier_name", "supplier_code", "default_tax_mode", "operating_entity_id", "operating_entity_name", "operating_entity_short_name", "receipt_count", "last_created_at"],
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
    assertWebDtoMatches(`Web ${item.tsType}`, backendStructs, item.backendType, ifaceFields, item.fields);
  }

  // 全量核心枚举核验（对比后端 .api oneof）
  const enumChecks = [
    { backendType: "AppVersionCheckRequest", field: "platform", webFile: "web/src/enums/app_version.ts", required: ["android", "windows"] },
    { backendType: "PlanAddRequest", field: "type", webFile: "web/src/enums/plan.ts" },
    { backendType: "OutboundOrdersRequest", field: "type", webFile: "web/src/enums/outbound.ts" },
    { backendType: "InboundReceiptAddRequest", field: "type", webFile: "web/src/enums/inbound.ts" },
    { backendType: "CustomerStatusRequest", field: "status", webFile: "web/src/enums/customer.ts", ignore: ["删除"] },
    { backendType: "SupplierStatusRequest", field: "status", webFile: "web/src/enums/supplier.ts", ignore: ["删除"] },
    { backendType: "CarrierStatusRequest", field: "status", webFile: "web/src/enums/carrier.ts", ignore: ["删除"] },
    { backendType: "OperatingEntityStatusRequest", field: "status", webFile: "web/src/enums/operating_entity.ts" },
    { backendType: "OperatingEntitySaveRequest", field: "taxpayer_type", webFile: "web/src/enums/operating_entity.ts" },
    { backendType: "PartnerDefaultTaxModeRequest", field: "default_tax_mode", webFile: "web/src/enums/tax.ts" },
    { backendType: "CustomerRequest", field: "default_tax_mode", webFile: "web/src/enums/tax.ts" },
    { backendType: "SupplierRequest", field: "default_tax_mode", webFile: "web/src/enums/tax.ts" },
  ];

  for (const check of enumChecks) {
    const bStruct = backendStructs.get(check.backendType);
    const values = bStruct?.fields.get(check.field)?.oneof || [];
    const expectedValues = check.required || values.filter((v) => !(check.ignore || []).includes(v));
    const webContent = readUtf8(check.webFile);
    for (const val of expectedValues) {
      stats.enumChecks++;
      if (!values.includes(val)) {
        fail(`[Enum Check] 后端 ${check.backendType}.${check.field} 缺少枚举 '${val}'`);
      }
      if (!webContent.includes(`"${val}"`) && !webContent.includes(`'${val}'`)) {
        fail(`[Enum Check] ${check.webFile} 缺少后端枚举 '${val}' (对比 ${check.backendType}.${check.field})`);
      }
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

  const appAccountSvc = readUtf8("App/services/account.ts");
  const pwdBackend = backendStructs.get("ProfilePasswordRequest");
  for (const field of ["old_password", "password"]) {
    stats.dtoChecks++;
    if (!pwdBackend?.fields.has(field)) {
      fail(`[DTO Check] 后端 ProfilePasswordRequest 缺少 '${field}'`);
    }
    if (!appAccountSvc.includes(field)) {
      fail(`[App DTO] App/services/account.ts 缺少字段 '${field}'`);
    }
  }

  const appEntityTypes = readUtf8("App/types/operating-entity.ts");
  const entityOptionBackend = backendStructs.get("OperatingEntityOption");
  for (const field of ["id", "code", "name", "short_name", "taxpayer_type", "is_default", "status", "sort_id"]) {
    stats.dtoChecks++;
    if (!entityOptionBackend?.fields.has(field)) {
      fail(`[DTO Check] 后端 OperatingEntityOption 缺少 '${field}'`);
    }
    if (!appEntityTypes.includes(field)) {
      fail(`[App DTO] App/types/operating-entity.ts 缺少字段 '${field}'`);
    }
  }
}

// ---------------------------------------------------------------------------
// 4. 审计 WindowsApp (.NET 10 WPF) 路由注册与 C# DTO 字段 + 类型对齐
// ---------------------------------------------------------------------------
function csTypeCategory(csType) {
  const clean = (csType || "").trim().replace(/\?$/, "");
  if (!clean) return "object";
  if (/^(?:List|IReadOnlyList|IList|IEnumerable)</.test(clean) || clean.endsWith("[]")) return "array";
  if (clean === "string") return "string";
  if (clean === "bool") return "boolean";
  if (/^(?:s?byte|u?short|u?int|u?long|float|double|decimal)$/.test(clean)) return "number";
  return "object";
}

function parseCsContracts(relFiles) {
  const classes = new Map(); // className -> Map<jsonKey, { fieldName, csType }>
  for (const rel of relFiles) {
    const lines = readUtf8(rel).split("\n");
    let current = null;
    let braceDepth = 0;
    let pendingJsonKey = null;

    for (const rawLine of lines) {
      const line = rawLine.replace(/\/\/.*$/, "").trim();
      if (!line) continue;

      if (!current) {
        const cm = line.match(/^public\s+(?:sealed\s+)?(?:class|record)\s+([A-Za-z0-9_]+)\b/);
        if (cm) {
          current = new Map();
          classes.set(cm[1], current);
          braceDepth = (line.match(/\{/g) || []).length - (line.match(/\}/g) || []).length;
          pendingJsonKey = null;
          continue;
        }
      } else {
        const jsonAttr = line.match(/^\[JsonPropertyName\("([^"]+)"\)\]/);
        if (jsonAttr) {
          pendingJsonKey = jsonAttr[1];
          continue;
        }
        if (pendingJsonKey && line.startsWith("[")) {
          continue;
        }
        if (pendingJsonKey) {
          const pm = line.match(/^public\s+(?:required\s+)?([^\s]+)\s+([A-Za-z0-9_]+)\s*\{/);
          if (pm) {
            current.set(pendingJsonKey, { fieldName: pm[2], csType: pm[1] });
          }
          pendingJsonKey = null;
        }
        braceDepth += (line.match(/\{/g) || []).length - (line.match(/\}/g) || []).length;
        if (braceDepth <= 0 && line.includes("}")) {
          current = null;
          pendingJsonKey = null;
        }
      }
    }
  }
  return classes;
}

function auditWindowsRoutesAndDtos(backendRoutes, backendStructs) {
  const routesFile = "WindowsApp/src/ZhengshiWMS.Core/Api/ApiRoutes.cs";
  if (!fs.existsSync(path.join(repoRoot, routesFile))) {
    fail(`[Windows Routes] 缺少路由注册文件: ${routesFile}`);
    return;
  }

  const routesText = readUtf8(routesFile);
  const constMap = new Map();
  for (const m of routesText.matchAll(/public\s+const\s+string\s+([A-Za-z0-9_]+)\s*=\s*"(\/[^"]+)"/g)) {
    constMap.set(m[1], m[2]);
  }

  for (const m of routesText.matchAll(/new\s*\(\s*"(GET|POST|PUT|PATCH|DELETE)"\s*,\s*([A-Za-z0-9_]+|"\/[^"]+")\s*\)/g)) {
    const method = m[1].toUpperCase();
    const rawTarget = m[2];
    const routePath = rawTarget.startsWith('"') ? rawTarget.slice(1, -1) : constMap.get(rawTarget);
    if (!routePath) {
      fail(`[Windows Routes] ${routesFile} 无法解析路由常量: ${rawTarget}`);
      continue;
    }
    const normalized = routePath.split("?")[0].replace(/\/+$/, "") || "/";
    const contract = `${method} ${normalized}`;
    stats.winRoutesChecked++;
    if (!backendRoutes.has(contract)) {
      fail(`[Windows Route Drift] ${routesFile} 注册了后端未定义接口: ${contract}`);
    }
  }

  const contractFiles = walkFiles("WindowsApp/src/ZhengshiWMS.Core/Contracts", (name) => name.endsWith(".cs"));
  const csClasses = parseCsContracts(contractFiles);

  const dtoChecks = [
    { winType: "LoginRequest", backendType: "LoginRequest", fields: ["mobile", "password", "device_type"] },
    { winType: "LoginData", backendType: "LoginData", fields: ["name", "mobile", "department_name", "company_name", "token", "exp"] },
    { winType: "UserProfile", backendType: "Profile", fields: ["name", "department_id", "department_name", "company_name", "mobile", "avatar"] },
    { winType: "MenuMeta", backendType: "MetaProps", fields: ["title", "icon", "transition", "hidden", "fixed", "is_full", "perms"] },
    { winType: "MenuNode", backendType: "Menu", fields: ["id", "type", "sort_id", "parent_id", "path", "name", "component", "meta", "remark", "children"] },
    { winType: "ChangePasswordRequest", backendType: "ProfilePasswordRequest", fields: ["old_password", "password"] },
    { winType: "AppVersionCheckData", backendType: "AppVersionCheckData", fields: ["has_update", "update_mode", "latest_version_name", "latest_version_code", "min_supported_version_code", "title", "release_notes", "download_url", "file_size", "sha256", "published_at"] },
    { winType: "OperatingEntityOption", backendType: "OperatingEntityOption", fields: ["id", "code", "name", "short_name", "taxpayer_type", "is_default", "status", "sort_id"] },
    { winType: "CustomerItem", backendType: "Customer", fields: ["id", "type", "name", "code", "legal_representative", "unified_social_credit_identifier", "address", "contact", "manager", "email", "remark", "receivable_balance", "credit_balance", "status", "default_tax_mode", "operating_entity_id", "operating_entity_name", "operating_entity_short_name", "reconciled_until_date"] },
    { winType: "CustomerSaveRequest", backendType: "CustomerRequest", fields: ["id", "type", "code", "name", "image", "legal_representative", "unified_social_credit_identifier", "address", "contact", "manager", "email", "remark", "receivable_balance", "default_tax_mode", "operating_entity_id"] },
    { winType: "CustomerStatusRequest", backendType: "CustomerStatusRequest", fields: ["id", "status"] },
    { winType: "PartnerReconciledDateRequest", backendType: "PartnerReconciledDateRequest", fields: ["id", "reconciled_until_date"] },
    { winType: "PartnerDefaultTaxModeRequest", backendType: "PartnerDefaultTaxModeRequest", fields: ["id", "default_tax_mode"] },
    { winType: "SupplierItem", backendType: "Supplier", fields: ["id", "type", "name", "code", "level", "legal_representative", "unified_social_credit_identifier", "address", "contact", "manager", "email", "remark", "payable_balance", "prepaid_balance", "status", "default_tax_mode", "operating_entity_id", "operating_entity_name", "operating_entity_short_name", "reconciled_until_date"] },
    { winType: "SupplierSaveRequest", backendType: "SupplierRequest", fields: ["id", "type", "level", "code", "image", "name", "legal_representative", "unified_social_credit_identifier", "contact", "manager", "email", "address", "remark", "default_tax_mode", "operating_entity_id"] },
    { winType: "SupplierStatusRequest", backendType: "SupplierStatusRequest", fields: ["id", "status"] },
    { winType: "CarrierItem", backendType: "Carrier", fields: ["id", "type", "name", "code", "legal_representative", "unified_social_credit_identifier", "address", "contact", "manager", "email", "remark", "payable_balance", "prepaid_balance", "status", "operating_entity_id", "operating_entity_name", "operating_entity_short_name"] },
    { winType: "CarrierSaveRequest", backendType: "CarrierRequest", fields: ["id", "type", "code", "name", "image", "legal_representative", "unified_social_credit_identifier", "address", "contact", "manager", "email", "remark", "operating_entity_id"] },
    { winType: "CarrierStatusRequest", backendType: "CarrierStatusRequest", fields: ["id", "status"] },
    { winType: "CustomerTransactionItem", backendType: "CustomerTransaction", fields: ["id", "source_id", "type", "transaction_type", "direction", "status", "source_type", "source_code", "time", "amount", "remark", "annex"] },
    { winType: "CustomerTransactionAddRequest", backendType: "CustomerTransactionAddRequest", fields: ["customer_id", "time", "type", "transaction_type", "direction", "idempotency_key", "amount", "annex", "remark"] },
    { winType: "PartnerTransactionItem", backendType: "PartnerTransaction", fields: ["id", "code", "partner_id", "partner_name", "type", "transaction_type", "direction", "status", "source_type", "source_id", "source_code", "time", "amount", "remark", "annex", "creator_name", "created_at"] },
    { winType: "PartnerTransactionPageData", backendType: "PartnerTransactionPaginate", fields: ["total", "payable_balance", "prepaid_balance", "list"] },
    { winType: "SupplierTransactionAddRequest", backendType: "SupplierTransactionAddRequest", fields: ["supplier_id", "time", "transaction_type", "direction", "idempotency_key", "amount", "source_code", "annex", "remark"] },
    { winType: "CarrierTransactionAddRequest", backendType: "CarrierTransactionAddRequest", fields: ["carrier_id", "time", "transaction_type", "direction", "idempotency_key", "amount", "source_code", "annex", "remark"] },
    { winType: "CustomerDocumentHistory", backendType: "CustomerDocumentHistory", fields: ["action", "remark", "time", "operator", "operator_name"] },
    { winType: "CustomerDocumentVoidRequest", backendType: "CustomerDocumentVoidRequest", fields: ["id", "version", "reason", "idempotency_key"] },
    { winType: "CustomerAcceptanceItem", backendType: "CustomerAcceptance", fields: ["id", "customer_id", "customer_name", "operating_entity_id", "operating_entity_name", "operating_entity_short_name", "bill_number", "amount", "received_date", "issue_date", "due_date", "redemption_date", "status", "annex", "redemption_annex", "remark", "version", "transaction_id", "created_at", "updated_at", "creator_name", "history"] },
    { winType: "CustomerAcceptanceSaveRequest", backendType: "CustomerAcceptanceSaveRequest", fields: ["id", "version", "idempotency_key", "customer_id", "operating_entity_id", "bill_number", "amount", "received_date", "issue_date", "due_date", "annex", "remark"] },
    { winType: "CustomerAcceptanceRedeemRequest", backendType: "CustomerAcceptanceRedeemRequest", fields: ["id", "version", "redemption_date", "redemption_annex", "remark", "idempotency_key", "transaction_id"] },
    { winType: "CustomerAcceptanceSummary", backendType: "CustomerAcceptanceSummary", fields: ["count", "amount", "pending_amount", "redeemed_amount", "voided_amount", "overdue_amount"] },
    { winType: "CustomerAcceptancePageData", backendType: "CustomerAcceptancePage", fields: ["total", "list", "summary"] },
    { winType: "CustomerAcceptancePaymentItem", backendType: "CustomerAcceptancePayment", fields: ["id", "code", "customer_id", "amount", "time", "remark", "annex"] },
    { winType: "CustomerInvoiceItem", backendType: "CustomerInvoice", fields: ["id", "customer_id", "customer_name", "operating_entity_id", "operating_entity_name", "operating_entity_short_name", "invoice_number", "invoice_date", "tax_rate", "amount_excluding_tax", "tax_amount", "total_amount", "annex", "related_codes", "remark", "status", "version", "created_at", "updated_at", "creator_name", "history"] },
    { winType: "CustomerInvoiceSaveRequest", backendType: "CustomerInvoiceSaveRequest", fields: ["id", "version", "idempotency_key", "customer_id", "operating_entity_id", "invoice_number", "invoice_date", "tax_rate", "amount_excluding_tax", "tax_amount", "total_amount", "annex", "related_codes", "remark"] },
    { winType: "CustomerInvoiceSummary", backendType: "CustomerInvoiceSummary", fields: ["count", "amount_excluding_tax", "tax_amount", "total_amount", "voided_amount"] },
    { winType: "CustomerInvoicePageData", backendType: "CustomerInvoicePage", fields: ["total", "list", "summary"] },
    { winType: "SupplierInvoiceItem", backendType: "SupplierInvoice", fields: ["id", "supplier_id", "supplier_name", "operating_entity_id", "operating_entity_name", "operating_entity_short_name", "invoice_number", "invoice_date", "tax_rate", "amount_excluding_tax", "tax_amount", "total_amount", "annex", "related_codes", "remark", "status", "version", "created_at", "updated_at", "creator_name", "history"] },
    { winType: "SupplierInvoiceSaveRequest", backendType: "SupplierInvoiceSaveRequest", fields: ["id", "version", "idempotency_key", "supplier_id", "operating_entity_id", "invoice_number", "invoice_date", "tax_rate", "amount_excluding_tax", "tax_amount", "total_amount", "annex", "related_codes", "remark"] },
    { winType: "SupplierInvoicePageData", backendType: "SupplierInvoicePage", fields: ["total", "list", "summary"] },
    { winType: "InvoiceOpeningSaveRequest", backendType: "InvoiceOpeningSaveRequest", fields: ["partner_type", "partner_id", "as_of_date", "amount", "remark", "version"] },
    { winType: "InvoiceOpeningItem", backendType: "InvoiceOpeningItem", fields: ["id", "partner_type", "partner_id", "partner_name", "as_of_date", "amount", "remark", "version", "updated_at"] },
    { winType: "InvoiceReconciliationMonth", backendType: "InvoiceReconciliationMonth", fields: ["month", "business_amount", "invoice_amount", "delta_amount", "cumulative_gap", "unpriced_count"] },
    { winType: "InvoiceReconciliationPartner", backendType: "InvoiceReconciliationPartner", fields: ["partner_id", "partner_name", "operating_entity_id", "operating_entity_name", "operating_entity_short_name", "default_tax_mode", "reconciled_until_date", "opening_as_of_date", "opening_balance", "opening_version", "range_start_balance", "period_business_amount", "period_invoice_amount", "closing_gap", "unpriced_count", "monthly"] },
    { winType: "InvoiceReconciliationSummary", backendType: "InvoiceReconciliationSummary", fields: ["partner_count", "total_opening_balance", "total_business_amount", "total_invoice_amount", "total_closing_gap", "total_unpriced_count"] },
    { winType: "InvoiceReconciliationData", backendType: "InvoiceReconciliationData", fields: ["side", "summary", "list"] },
    { winType: "MaterialItem", backendType: "Material", fields: ["id", "image", "name", "model", "material", "specification", "surface_treatment", "strength_grade", "quantity", "unit", "remark", "prices", "creator", "creator_name", "created_at", "updated_at"] },
    { winType: "MaterialSaveRequest", backendType: "MaterialRequest", fields: ["id", "name", "model", "image", "material", "specification", "surface_treatment", "strength_grade", "quantity", "unit", "remark", "price"] },
    { winType: "MaterialLatestPriceItem", backendType: "MaterialLatestPriceItem", fields: ["material_id", "price", "since", "source_type", "has_price"] },
    { winType: "NewCustomerMaterialExportRequest", backendType: "NewCustomerMaterialExportRequest", fields: ["customer_id", "start_time", "end_time", "quote_status", "material_name", "material_model"] },
    { winType: "NewCustomerMaterialItem", backendType: "NewCustomerMaterialItem", fields: ["id", "customer_id", "customer_name", "material_id", "material_name", "material_model", "material_specification", "material_unit", "first_delivery_time", "first_delivery_order_code", "first_delivery_quantity", "first_delivery_price", "quote_status", "latest_quote_id", "latest_quote_no", "latest_price"] },
    { winType: "MaterialDeliveryRebuildTask", backendType: "MaterialDeliveryRebuildTask", fields: ["id", "status", "order_count", "delivery_count", "message", "error_message", "creator_id", "creator_name", "created_at", "started_at", "finished_at", "updated_at"] },
    { winType: "MaterialQuoteCostItem", backendType: "MaterialQuoteCostItem", fields: ["index", "category_code", "category_name", "name", "enabled", "custom", "amount", "remark"] },
    { winType: "MaterialQuoteItem", backendType: "MaterialQuote", fields: ["id", "quote_no", "customer_id", "customer_name", "material_id", "material_name", "material_model", "material_specification", "material_unit", "delivery_id", "source_order_code", "quote_mode", "status", "currency", "cost_items", "simple_price", "total_cost", "profit_rate", "profit_amount", "tax_rate", "tax_amount", "final_price", "total_amount", "valid_from", "valid_to", "remark", "source_valid", "source_invalid_reason", "creator_id", "creator_name", "created_at", "updated_at"] },
    { winType: "MaterialQuoteSaveRequest", backendType: "MaterialQuoteSaveRequest", fields: ["id", "delivery_id", "quote_mode", "currency", "cost_items", "simple_price", "profit_amount", "tax_rate", "final_price", "valid_from", "valid_to", "remark"] },
    { winType: "MaterialQuoteIdRequest", backendType: "MaterialQuoteIdRequest", fields: ["id"] },
    { winType: "MaterialQuotePriceRequest", backendType: "MaterialQuotePriceRequest", fields: ["id", "final_price", "effective_at", "remark"] },
    { winType: "PlanItem", backendType: "Plan", fields: ["id", "type", "status", "customer_id", "customer_name", "supplier_id", "supplier_name", "material_id", "material_name", "material_model", "material_image", "material_unit", "material_quantity", "deadline"] },
    { winType: "PlanAddRequest", backendType: "PlanAddRequest", fields: ["id", "type", "customer_id", "supplier_id", "material_id", "material_quantity", "deadline"] },
    { winType: "PlanUpdateRequest", backendType: "PlanUpdateRequest", fields: ["id", "material_quantity", "deadline"] },
    { winType: "PlanStatusRequest", backendType: "PlanStatusRequest", fields: ["id", "status"] },
    { winType: "PlanIdRequest", backendType: "PlanIdRequest", fields: ["id"] },
    { winType: "ImageLibraryItem", backendType: "ImageItem", fields: ["url", "alt"] },
    { winType: "AclUserItem", backendType: "User", fields: ["id", "name", "sex", "department_id", "department_name", "roles_id", "roles_name", "mobile", "email", "status", "remark", "created_at", "updated_at"] },
    { winType: "AclUserAddRequest", backendType: "UserAddRequest", fields: ["name", "password", "sex", "department_id", "roles_id", "mobile", "email", "status", "remark"] },
    { winType: "AclUserUpdateRequest", backendType: "UserUpdateRequest", fields: ["id", "name", "sex", "department_id", "roles_id", "mobile", "email", "status", "remark"] },
    { winType: "AclUserResetPasswordRequest", backendType: "ChangePasswordRequest", fields: ["id", "password"] },
    { winType: "AclUserStatusRequest", backendType: "UserStatusRequest", fields: ["id", "status"] },
    { winType: "AclUserRolesRequest", backendType: "UserRolesRequest", fields: ["id", "roles_id"] },
    { winType: "AclRoleItem", backendType: "Role", fields: ["id", "parent_id", "status", "name", "remark", "created_at", "updated_at"] },
    { winType: "AclRoleSaveRequest", backendType: "RoleRequest", fields: ["id", "parent_id", "status", "name", "remark"] },
    { winType: "AclRoleStatusRequest", backendType: "RoleStatusRequest", fields: ["id", "status"] },
    { winType: "AclRoleMenusRequest", backendType: "RoleMenusRequest", fields: ["id", "menus_id"] },
    { winType: "AclRoleApisRequest", backendType: "RoleApisRequest", fields: ["id", "apis_id"] },
    { winType: "AclApiItem", backendType: "Api", fields: ["id", "type", "sort_id", "parent_id", "uri", "method", "name", "remark", "created_at", "updated_at", "children"] },
    { winType: "AclApiSaveRequest", backendType: "ApiRequest", fields: ["id", "parent_id", "type", "sort_id", "uri", "method", "name", "remark"] },
    { winType: "AclDepartmentItem", backendType: "Department", fields: ["id", "sort_id", "parent_id", "name", "code", "remark", "created_at", "updated_at", "children"] },
    { winType: "AclDepartmentSaveRequest", backendType: "DepartmentRequest", fields: ["id", "sort_id", "parent_id", "name", "code", "remark"] },
    { winType: "OperatingEntityItem", backendType: "OperatingEntity", fields: ["id", "code", "name", "short_name", "taxpayer_type", "taxpayer_type_label", "unified_social_credit_identifier", "legal_representative", "address", "contact", "bank_name", "bank_account", "is_default", "status", "status_label", "sort_id", "remark", "creator_name", "created_at", "updated_at"] },
    { winType: "OperatingEntitySaveRequest", backendType: "OperatingEntitySaveRequest", fields: ["id", "code", "name", "short_name", "taxpayer_type", "unified_social_credit_identifier", "legal_representative", "address", "contact", "bank_name", "bank_account", "is_default", "sort_id", "remark"] },
    { winType: "OperatingEntityStatusRequest", backendType: "OperatingEntityStatusRequest", fields: ["id", "status"] },
    { winType: "OperatingEntityDefaultRequest", backendType: "OperatingEntityDefaultRequest", fields: ["id"] },
    { winType: "AppVersionItem", backendType: "AppVersionItem", fields: ["id", "app_id", "platform", "version_name", "version_code", "min_supported_version_code", "force_update", "title", "release_notes", "file_name", "original_file_name", "download_url", "file_size", "sha256", "file_pruned", "file_pruned_at", "download_count", "status", "status_label", "published_at", "creator_name", "updater_name", "created_at", "updated_at"] },
    { winType: "AppVersionPageData", backendType: "AppVersionPaginate", fields: ["total", "keep_latest_files", "list"] },
    { winType: "AppVersionSaveRequest", backendType: "AppVersionSaveRequest", fields: ["id", "platform", "version_name", "version_code", "min_supported_version_code", "force_update", "title", "release_notes", "file_name", "original_file_name"] },
    { winType: "AppVersionStatusRequest", backendType: "AppVersionStatusRequest", fields: ["id", "status"] },
    { winType: "AppVersionUploadData", backendType: "AppVersionUploadData", fields: ["file_name", "original_file_name", "file_size", "sha256", "parsed_package_name", "parsed_version_name", "parsed_version_code"] },
    { winType: "InboundSimpleMaterial", backendType: "InboundSimpleMaterial", fields: ["material_id", "quantity"] },
    { winType: "InboundPricedMaterial", backendType: "InboundPricedMaterial", fields: ["material_id", "quantity", "price", "tax_mode"] },
    { winType: "InboundReceiptAddRequest", backendType: "InboundReceiptAddRequest", fields: ["code", "type", "supplier_id", "customer_id", "operating_entity_id", "receiving_date", "materials", "annex", "remark"] },
    { winType: "InboundReceiptCreateData", backendType: "InboundReceiptCreateData", fields: ["id", "code"] },
    { winType: "InboundReceiptUpdateRequest", backendType: "InboundReceiptUpdateRequest", fields: ["id", "revision_no", "type", "supplier_id", "customer_id", "operating_entity_id", "receiving_date", "materials", "annex", "remark"] },
    { winType: "InboundFastRequest", backendType: "InboundFastRequest", fields: ["code", "type", "supplier_id", "customer_id", "operating_entity_id", "receiving_date", "tax_mode", "carrier_id", "carrier_cost", "other_cost", "annex", "remark", "materials"] },
    { winType: "InboundFinanceApproveRequest", backendType: "InboundFinanceApproveRequest", fields: ["id", "revision_no", "type", "supplier_id", "customer_id", "operating_entity_id", "tax_mode", "receiving_date", "carrier_id", "carrier_cost", "other_cost", "annex", "remark", "materials"] },
    { winType: "InboundFinanceRejectRequest", backendType: "InboundFinanceRejectRequest", fields: ["id", "revision_no", "reason"] },
    { winType: "InboundReceiptItem", backendType: "InboundReceipt", fields: ["id", "code", "status", "type", "supplier_id", "supplier_name", "customer_id", "customer_name", "operating_entity_id", "operating_entity_name", "operating_entity_short_name", "carrier_id", "carrier_name", "carrier_cost", "other_cost", "receiving_date", "total_amount", "tax_mode", "partner_default_tax_mode", "taxable_amount", "unpriced_line_count", "price_status", "ledger_status", "finance_status", "reject_reason", "revision_no", "lock_flags", "has_legacy_records", "materials", "annex", "remark"] },
    { winType: "InboundMaterialItem", backendType: "InboundMaterialItem", fields: ["index", "id", "name", "model", "specification", "unit", "price", "tax_mode", "billable_amount", "quantity", "estimated_quantity", "actual_quantity", "status"] },
    { winType: "InboundRemovePreview", backendType: "InboundRemovePreview", fields: ["id", "code", "type", "status", "finance_status", "partner_type", "partner_name", "allowed", "block_reason", "preview_token", "transaction_count", "ledger_impact", "balance_before", "credit_before", "balance_after", "credit_after", "legacy_receive_count"] },
    { winType: "InboundReceivedRecord", backendType: "InboundReceivedRecord", fields: ["id", "inbound_receipt_id", "code", "carrier_name", "carrier_cost", "other_cost", "total_amount", "receiving_date", "materials", "annex", "remark", "creator_name", "created_at"] },
    { winType: "InboundReceiveMaterial", backendType: "InboundReceiveMaterial", fields: ["id", "index", "price", "name", "model", "unit", "actual_quantity", "status", "warehouse_name", "warehouse_zone_name", "warehouse_rack_name", "warehouse_bin_name", "tax_mode", "billable_amount"] },
    { winType: "InboundReviseMaterial", backendType: "InboundReviseMaterial", fields: ["index", "id", "price", "tax_mode"] },
    { winType: "InboundReceiptReviseRequest", backendType: "InboundReceiptReviseRequest", fields: ["id", "revision_no", "tax_mode", "reason", "materials"] },
    { winType: "InboundReceiptCorrectRequest", backendType: "InboundReceiptCorrectRequest", fields: ["id", "revision_no", "type", "supplier_id", "customer_id", "operating_entity_id", "receiving_date", "tax_mode", "carrier_id", "carrier_cost", "other_cost", "annex", "remark", "reason", "materials"] },
    { winType: "InboundPartnerMaterialItem", backendType: "InboundPartnerMaterialItem", fields: ["material_id", "name", "model", "specification", "unit", "last_inbound_time", "inbound_count"] },
    { winType: "InboundRecentSupplierItem", backendType: "InboundRecentSupplierItem", fields: ["supplier_id", "supplier_name", "supplier_code", "default_tax_mode", "operating_entity_id", "operating_entity_name", "operating_entity_short_name", "receipt_count", "last_created_at"] },
    { winType: "InboundLatestPricesRequest", backendType: "InboundLatestPricesRequest", fields: ["type", "supplier_id", "customer_id", "material_ids"] },
    { winType: "InboundLatestPriceItem", backendType: "InboundLatestPriceItem", fields: ["material_id", "price", "tax_mode", "source", "last_date", "avg_quantity", "count"] },
    { winType: "InboundPriceHistoryItem", backendType: "InboundPriceHistoryItem", fields: ["price", "since", "partner_id", "partner_name", "source_type", "tax_mode", "order_code", "can_delete"] },
    { winType: "InboundSummaryRecord", backendType: "InboundSummaryRecord", fields: ["code", "type", "partner_name", "operating_entity_id", "operating_entity_name", "operating_entity_short_name", "receiving_date", "material_id", "index", "name", "model", "specification", "unit", "quantity", "price", "tax_mode", "billable_amount", "remark"] },
    { winType: "OutboundOrderItem", backendType: "OutboundOrderItem", fields: ["id", "code", "status", "type", "customer_id", "customer_name", "operating_entity_id", "operating_entity_name", "operating_entity_short_name", "carrier_id", "carrier_name", "carrier_cost", "other_cost", "total_amount", "tax_mode", "partner_default_tax_mode", "taxable_amount", "unpriced_line_count", "price_status", "ar_status", "finance_status", "revision_no", "inventory_deducted", "lock_flags", "lock_remark", "delivery_changed", "delivery_has_mark", "reject_reason", "annex"] },
    { winType: "OutboundOrderMaterial", backendType: "OutboundOrderMaterial", fields: ["id", "order_code", "material_id", "index", "name", "model", "specification", "price", "tax_mode", "billable_amount", "quantity", "weight", "unit"] },
    { winType: "OutboundDispatchRequest", backendType: "OutboundDispatchRequest", fields: ["code", "type", "customer_id", "operating_entity_id", "departure_time", "remark", "materials"] },
    { winType: "OutboundDispatchUpdateRequest", backendType: "OutboundDispatchUpdateRequest", fields: ["code", "revision_no", "type", "customer_id", "operating_entity_id", "departure_time", "remark", "materials"] },
    { winType: "OutboundOrderReceiptRequest", backendType: "OutboundOrderReceiptRequest", fields: ["code", "revision_no", "receipt_time", "annex", "materials", "delivery_has_mark", "delivery_remark"] },
    { winType: "FastOutboundRequest", backendType: "FastOutboundRequest", fields: ["code", "type", "customer_id", "operating_entity_id", "departure_time", "picking_time", "packing_time", "weighing_time", "receipt_time", "tax_mode", "annex", "remark", "materials"] },
    { winType: "OutboundCorrectMaterial", backendType: "OutboundCorrectMaterial", fields: ["material_id", "price", "quantity", "tax_mode"] },
    { winType: "OutboundFinanceApproveRequest", backendType: "OutboundFinanceApproveRequest", fields: ["code", "revision_no", "type", "operating_entity_id", "tax_mode", "receipt_time", "carrier_cost", "other_cost", "annex", "remark", "materials"] },
    { winType: "OutboundFinanceRejectRequest", backendType: "OutboundFinanceRejectRequest", fields: ["code", "revision_no", "reason"] },
    { winType: "OutboundMaterialPrice", backendType: "OutboundMaterialPrice", fields: ["material_id", "price", "tax_mode"] },
    { winType: "OutboundOrderReviseRequest", backendType: "OutboundOrderReviseRequest", fields: ["code", "customer_id", "materials_price"] },
    { winType: "OutboundOrderCorrectRequest", backendType: "OutboundOrderCorrectRequest", fields: ["code", "revision_no", "customer_id", "operating_entity_id", "type", "tax_mode", "remark", "reason", "materials"] },
    { winType: "DocumentLockRequest", backendType: "DocumentLockRequest", fields: ["ids", "action", "flags", "remark"] },
    { winType: "OutboundRemoveInventory", backendType: "OutboundRemoveInventory", fields: ["inventory_id", "material_id", "name", "model", "unit", "warehouse_name", "release_locked_quantity", "restore_available_quantity"] },
    { winType: "OutboundRemovePreview", backendType: "OutboundRemovePreview", fields: ["id", "code", "customer_name", "status", "allowed", "block_reason", "preview_token", "transaction_count", "receivable_reduction", "receivable_before", "credit_before", "receivable_after", "credit_after", "inventorys"] },
    { winType: "OutboundOrderRecord", backendType: "OutboundOrderRecord", fields: ["code", "operating_entity_id", "operating_entity_name", "operating_entity_short_name", "departure_date", "receipt_date"] },
    { winType: "OutboundCustomerMaterialItem", backendType: "OutboundCustomerMaterialItem", fields: ["material_id", "name", "model", "specification", "unit", "delivery_count"] },
    { winType: "OutboundRecentCustomerItem", backendType: "OutboundRecentCustomerItem", fields: ["customer_id", "customer_name", "customer_code", "default_tax_mode", "operating_entity_id", "operating_entity_name", "operating_entity_short_name", "order_count", "last_created_at"] },
  ];

  for (const group of dtoChecks) {
    const bStruct = backendStructs.get(group.backendType);
    const wClass = csClasses.get(group.winType);
    if (!bStruct) {
      fail(`[Windows DTO] 后端未找到类型 ${group.backendType}`);
      continue;
    }
    if (!wClass) {
      fail(`[Windows DTO] WindowsApp Core Contracts 未找到类 ${group.winType}`);
      continue;
    }
    for (const field of group.fields) {
      stats.dtoChecks++;
      const bField = bStruct.fields.get(field);
      const wField = wClass.get(field);
      if (!bField) {
        fail(`[Windows DTO] 后端 ${group.backendType} 缺少字段 '${field}'`);
        continue;
      }
      if (!wField) {
        fail(`[Windows DTO] WindowsApp class ${group.winType} 缺少 JSON 字段 '${field}' (对比 ${group.backendType})`);
        continue;
      }
      stats.typeChecks++;
      const bCat = goTypeCategory(bField.goType);
      const wCat = csTypeCategory(wField.csType);
      if (bCat !== wCat) {
        fail(`[Windows Type Drift] ${group.winType}.${wField.fieldName} ('${wField.csType}'/${wCat}) 与后端 ${group.backendType}.${bField.fieldName} ('${bField.goType}'/${bCat}) 类型不匹配`);
      }
    }
  }
}

function auditBackendHygiene() {
  // 1. 禁止 goctl 生成的 handler 目录中出现 fmt.Print*（防止生产日志泄漏 JWT / 商业响应体）
  for (const relPath of walkFiles("api/internal/handler", (name) => name.endsWith(".go"))) {
    if (relPath.endsWith("_test.go")) continue;
    const text = readUtf8(relPath);
    if (/\bfmt\.Print(?:f|ln)?\s*\(/.test(text)) {
      fail(`[Backend Hygiene] ${relPath} 禁止包含 fmt.Print* 调试输出，请移除并用 goctl 重新生成`);
    }
  }

  // 2. 校验 .api 中带 validate:"...omitempty..." 的字段必须声明 ,optional 或 ,default=
  for (const relPath of walkFiles("api/apis", (name) => name.endsWith(".api"))) {
    const lines = readUtf8(relPath).split("\n");
    for (let i = 0; i < lines.length; i++) {
      const line = lines[i].replace(/\/\/.*$/, "").trim();
      if (!line.includes("`")) continue;
      const tagMatch = line.match(/`([^`]+)`/);
      if (!tagMatch) continue;
      const tag = tagMatch[1];
      const validateMatch = tag.match(/validate:"([^"]*)"/);
      if (!validateMatch || !/\bomitempty\b/.test(validateMatch[1])) continue;
      const bindMatch = tag.match(/(?:json|form):"([^"]*)"/);
      if (!bindMatch) continue;
      const bindVal = bindMatch[1];
      if (!bindVal.includes(",optional") && !bindVal.includes(",default=")) {
        fail(`[API Optional] ${relPath}:${i + 1} 包含 validate omitempty 但缺少 ,optional / ,default=（将导致客户端省略空键时触发 httpx.Parse 400）: ${line}`);
      }
    }
  }

  // 3. 校验 api/main.go 已注册健康探针且未硬编码禁用 stat
  const mainGo = readUtf8("api/main.go");
  if (!mainGo.includes('"/healthz"') || !mainGo.includes('"/readyz"')) {
    fail("[Backend Observability] api/main.go 缺少 /healthz 或 /readyz 健康探针注册");
  }
  if (mainGo.includes("logx.DisableStat()")) {
    fail("[Backend Observability] api/main.go 不应硬编码 logx.DisableStat()，请通过 YAML Log.Stat 控制");
  }
}

function exportSchemaFile(outPath, backendRoutes, backendStructs) {
  const structsObj = {};
  for (const [name, info] of [...backendStructs.entries()].sort((a, b) => a[0].localeCompare(b[0]))) {
    const fieldsObj = {};
    for (const [key, meta] of info.fields.entries()) {
      fieldsObj[key] = {
        goType: meta.goType,
        category: goTypeCategory(meta.goType),
        optional: meta.optional,
        ...(meta.oneof.length > 0 ? { enum: meta.oneof } : {}),
      };
    }
    structsObj[name] = { file: info.file, fields: fieldsObj };
  }
  const manifest = {
    source: "api/main.api + api/apis/*.api",
    routes: [...backendRoutes].sort(),
    structs: structsObj,
  };
  fs.mkdirSync(path.dirname(path.resolve(outPath)), { recursive: true });
  fs.writeFileSync(path.resolve(outPath), JSON.stringify(manifest, null, 2) + "\n", "utf8");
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

auditBackendHygiene();
auditWebRoutes(backendRoutes);
auditWebDtosAndEnums(backendStructs);
auditAppRoutesAndDtos(backendRoutes, backendStructs);
auditWindowsRoutesAndDtos(backendRoutes, backendStructs);

const exportFlagIdx = process.argv.indexOf("--export-schema");
if (exportFlagIdx >= 0 && process.argv[exportFlagIdx + 1]) {
  exportSchemaFile(process.argv[exportFlagIdx + 1], backendRoutes, backendStructs);
}

console.log("=== 正时 WMS 跨端契约校检报告 ===");
console.log(`后端单一真相源: ${stats.backendRoutes} 条路由, ${stats.backendStructs} 个 .api 结构体`);
console.log(`Web 端路由核验: ${stats.webRoutesChecked} 条 (其中已登记历史保留 ${stats.webLegacyAllowed} 条)`);
console.log(`App 端路由核验: ${stats.appRoutesChecked} 条`);
console.log(`Windows 端路由核验: ${stats.winRoutesChecked} 条`);
console.log(`跨端 DTO 字段核验: ${stats.dtoChecks} 项 | 类型一致性核验: ${stats.typeChecks} 项 | 枚举核验: ${stats.enumChecks} 项`);

if (errors.length > 0) {
  console.error(`\n[FAIL] 发现 ${errors.length} 项契约漂移或卫生错误:`);
  for (const err of errors) {
    console.error(`  - ${err}`);
  }
  process.exit(1);
}

console.log("[PASS] 四端路由、DTO、类型与枚举契约校检全部通过。");
