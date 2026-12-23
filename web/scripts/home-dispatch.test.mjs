import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";
import { buildSync } from "esbuild";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, "..");

async function loadModule(relPath) {
  const entry = path.join(webRoot, relPath);
  const result = buildSync({
    entryPoints: [entry],
    bundle: true,
    format: "esm",
    platform: "node",
    alias: {
      "@": path.join(webRoot, "src"),
    },
    write: false,
  });
  const code = result.outputFiles[0].text;
  const encoded = Buffer.from(code, "utf8").toString("base64");
  return import(`data:text/javascript;base64,${encoded}`);
}

const loadHomeHelpers = () => loadModule("src/views/home/homeHelpers.ts");
const loadMenuUtils = () => loadModule("src/utils/menu.ts");

test("hasDispatchPermission requires explicit dispatch/add write permission and denies read-only list roles", async () => {
  const { hasDispatchPermission } = await loadHomeHelpers();

  assert.equal(hasDispatchPermission(["outbound:order:dispatch"]), true);
  assert.equal(hasDispatchPermission(["outbound:order:add"]), true);
  assert.equal(
    hasDispatchPermission(new Set(["finance:invoice:list", "outbound:order:dispatch"])),
    true,
  );
  // 仅持有查询/财务核价/签收权限的角色不展示极速开单，避免误操作 403
  assert.equal(hasDispatchPermission(["outbound:order:list"]), false);
  assert.equal(
    hasDispatchPermission([
      "outbound:order:list",
      "outbound:order:finance_approve",
      "outbound:price:view",
      "outbound:order:revise",
      "outbound:order:fast",
    ]),
    false,
  );
  assert.equal(hasDispatchPermission(["outbound:order:list", "outbound:order:receipt"]), false);
  assert.equal(hasDispatchPermission([]), false);
});

test("getBeijingGreeting resolves Beijing (UTC+8) greeting, date and weekday", async () => {
  const { getBeijingGreeting } = await loadHomeHelpers();

  // 2026-12-23 09:00 Beijing = 2026-12-23T01:00:00Z (Wednesday)
  const morning = getBeijingGreeting(Date.parse("2026-12-23T01:00:00Z"));
  assert.equal(morning.greeting, "上午好");
  assert.equal(morning.dateLabel, "2026年12月23日");
  assert.equal(morning.weekdayLabel, "星期三");

  assert.equal(
    getBeijingGreeting(Date.parse("2026-12-23T04:30:00Z")).greeting,
    "中午好",
  );
  assert.equal(
    getBeijingGreeting(Date.parse("2026-12-23T08:00:00Z")).greeting,
    "下午好",
  );

  // 2026-12-24 01:30 Beijing = 2026-12-23T17:30:00Z (crosses UTC day boundary into Thursday)
  const lateNight = getBeijingGreeting(Date.parse("2026-12-23T17:30:00Z"));
  assert.equal(lateNight.greeting, "夜深了");
  assert.equal(lateNight.dateLabel, "2026年12月24日");
  assert.equal(lateNight.weekdayLabel, "星期四");

  assert.equal(
    getBeijingGreeting(Date.parse("2026-12-23T12:00:00Z")).greeting,
    "晚上好",
  );
});

test("findOutboundReceiptPath locates authorized visible outbound receipt route including /outbound/receipt2", async () => {
  const { findOutboundReceiptPath } = await loadHomeHelpers();

  const menus = [
    {
      path: "/home",
      component: "/home/index",
      meta: { hidden: false },
    },
    {
      path: "/outbound",
      component: "",
      meta: { hidden: false },
      children: [
        {
          path: "/outbound/receipt",
          component: "/outbound/receipt/index2",
          meta: { hidden: false },
        },
      ],
    },
  ];
  assert.equal(findOutboundReceiptPath(menus), "/outbound/receipt");

  const receipt2Menus = [
    {
      path: "/outbound/receipt2",
      component: "/outbound/receipt/index2",
      meta: { hidden: false },
    },
  ];
  assert.equal(findOutboundReceiptPath(receipt2Menus), "/outbound/receipt2");

  const hiddenMenus = [
    {
      path: "/outbound/receipt",
      component: "/outbound/receipt/index",
      meta: { hidden: true },
    },
  ];
  assert.equal(findOutboundReceiptPath(hiddenMenus), "");
  assert.equal(findOutboundReceiptPath([]), "");
});

test("buildFallbackDispatchedOrder constructs printable order with fallback materials from dispatch snapshot", async () => {
  const { buildFallbackDispatchedOrder } = await loadHomeHelpers();

  const sampleMaterials = [
    {
      id: "",
      order_code: "O-202612-0088",
      index: 1,
      material_id: "65f1a0000000000000000009",
      name: "内六角螺栓",
      model: "M8x25",
      specification: "304",
      price: 0,
      quantity: 50,
      unit: "个",
      weight: 0,
    },
  ];
  const order = buildFallbackDispatchedOrder({
    code: "O-202612-0088",
    print: true,
    order: {
      id: "65f1a0000000000000000001",
      code: "O-202612-0088",
      type: "样品出库",
      customer_id: "65f1a0000000000000000002",
      customer_name: "正时紧固件客户",
      departure_time: 1797955200,
      remark: "加急发货",
      item_count: 1,
      materials: sampleMaterials,
    },
  });

  assert.equal(order.code, "O-202612-0088");
  assert.equal(order.status, "已出库");
  assert.equal(order.type, "样品出库");
  assert.equal(order.customer_name, "正时紧固件客户");
  assert.equal(order.departure_time, 1797955200);
  assert.equal(order.remark, "加急发货");
  assert.equal(order.materials.length, 1);
  assert.equal(order.materials[0].model, "M8x25");

  const minimal = buildFallbackDispatchedOrder({
    code: "O-202612-0089",
    print: false,
  });
  assert.equal(minimal.code, "O-202612-0089");
  assert.equal(minimal.status, "已出库");
  assert.equal(minimal.type, "销售出库");
  assert.deepEqual(minimal.materials, []);
  assert.ok(minimal.departure_time > 0);
});

test("filterRetiredOutboundMenus and normalizeMenuComponentPath handle retired outbound routes and legacy index component", async () => {
  const {
    filterRetiredOutboundMenus,
    prepareNavigationMenus,
    normalizeMenuComponentPath,
    getNavigationTitle,
  } = await loadMenuUtils();

  const rawMenus = [
    {
      id: "outbound",
      parent_id: "root",
      type: 1,
      sort_id: 1,
      path: "/outbound",
      name: "Outbound",
      component: "",
      meta: { title: "", hidden: false, perms: "outbound" },
      children: [
        {
          id: "fast",
          parent_id: "outbound",
          type: 1,
          sort_id: 1,
          path: "/outbound/fast",
          name: "OutboundFast",
          component: "/outbound/fast/index",
          meta: { title: "快速出库", hidden: false },
        },
        {
          id: "order",
          parent_id: "outbound",
          type: 1,
          sort_id: 2,
          path: "/outbound/order",
          name: "OutboundOrder",
          component: "/outbound/order/index",
          meta: { title: "出库订单管理", hidden: false },
        },
        {
          id: "receipt",
          parent_id: "outbound",
          type: 1,
          sort_id: 3,
          path: "/outbound/receipt",
          name: "OutboundReceipt",
          component: "/outbound/receipt/index",
          meta: { title: "", hidden: false },
        },
        {
          id: "report",
          parent_id: "outbound",
          type: 1,
          sort_id: 4,
          path: "/outbound/report",
          name: "OutboundReport",
          component: "/outbound/report/index",
          meta: { title: "", hidden: false },
        },
      ],
    },
  ];

  const filtered = filterRetiredOutboundMenus(rawMenus);
  assert.deepEqual(
    filtered[0].children.map((c) => c.path),
    ["/outbound/receipt", "/outbound/report"],
  );

  const prepared = prepareNavigationMenus(rawMenus);
  assert.deepEqual(
    prepared[0].children.map((c) => [c.path, c.meta.title]),
    [
      ["/outbound/receipt", "出库单管理"],
      ["/outbound/report", "出库报表"],
    ],
  );

  assert.equal(
    getNavigationTitle({ path: "/outbound/receipt2", name: "OutboundReceipt2", meta: {} }),
    "出库单管理",
  );
  assert.equal(normalizeMenuComponentPath("/outbound/receipt/index"), "/outbound/receipt/index2");
  assert.equal(normalizeMenuComponentPath("outbound/receipt/index.vue"), "/outbound/receipt/index2");
  assert.equal(
    normalizeMenuComponentPath("/src/views/outbound/receipt/index.vue"),
    "/outbound/receipt/index2",
  );
  assert.equal(normalizeMenuComponentPath("/home/index"), "/home/index");
});

test("getAvatarMonogram extracts clean monogram fallback", async () => {
  const { getAvatarMonogram } = await loadHomeHelpers();
  assert.equal(getAvatarMonogram("张师傅"), "张");
  assert.equal(getAvatarMonogram("  alice "), "A");
  assert.equal(getAvatarMonogram(""), "仓");
  assert.equal(getAvatarMonogram(undefined), "仓");
});

test("home view, dynamic router, and DeliveryPrint wire dispatch flow, home fallback route, and print snapshot fallback", () => {
  const homeSource = fs.readFileSync(path.join(webRoot, "src/views/home/index.vue"), "utf8");
  assert.match(homeSource, /Dispatch/, "home should mount Dispatch wizard dialog");
  assert.match(homeSource, /DeliveryPrint/, "home should chain into A5 DeliveryPrint dialog");
  assert.match(homeSource, /OrderQrCode/, "home should support viewing order QR code");
  assert.match(homeSource, /canDispatch/, "home should gate dispatch entry by permission");
  assert.match(homeSource, /white-space:\s*normal/, "home must reset layout nowrap");
  assert.match(homeSource, /立即极速开单/, "home should display primary quick dispatch CTA");
  assert.match(homeSource, /前往出库单管理/, "fallback state should link authorized non-dispatch roles to outbound page");

  const routerSource = fs.readFileSync(
    path.join(webRoot, "src/router/modules/dynamicRouter.ts"),
    "utf8",
  );
  assert.match(
    routerSource,
    /normalizeMenuComponentPath/,
    "dynamicRouter should remap legacy /outbound/receipt/index to index2",
  );
  assert.match(
    routerSource,
    /hasHomeRoute/,
    "dynamicRouter should ensure /home fallback route is mounted for authenticated roles",
  );

  const printSource = fs.readFileSync(
    path.join(webRoot, "src/views/outbound/receipt/components/DeliveryPrint.vue"),
    "utf8",
  );
  assert.match(
    printSource,
    /fallbackMaterials/,
    "DeliveryPrint should fall back to dispatched order materials snapshot when materials query is unavailable",
  );
});
