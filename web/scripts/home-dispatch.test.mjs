import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";
import { buildSync } from "esbuild";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, "..");

async function loadHomeHelpers() {
  const entry = path.join(webRoot, "src/views/home/homeHelpers.ts");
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

test("hasDispatchPermission mirrors outbound dispatch permission rules", async () => {
  const { hasDispatchPermission } = await loadHomeHelpers();

  assert.equal(hasDispatchPermission(["outbound:order:dispatch"]), true);
  assert.equal(hasDispatchPermission(["outbound:order:add"]), true);
  assert.equal(hasDispatchPermission(["outbound:order:list"]), true);
  assert.equal(
    hasDispatchPermission(new Set(["finance:invoice:list", "outbound:order:dispatch"])),
    true,
  );
  assert.equal(hasDispatchPermission([]), false);
  assert.equal(
    hasDispatchPermission(["finance:invoice:list", "material:list", "outbound:price:view"]),
    false,
  );
});

test("getBeijingGreeting resolves Beijing (UTC+8) greeting, date and weekday", async () => {
  const { getBeijingGreeting } = await loadHomeHelpers();

  // 2026-12-23 09:00 Beijing = 2026-12-23T01:00:00Z (Wednesday)
  const morning = getBeijingGreeting(Date.parse("2026-12-23T01:00:00Z"));
  assert.equal(morning.greeting, "上午好");
  assert.equal(morning.dateLabel, "2026年12月23日");
  assert.equal(morning.weekdayLabel, "星期三");

  // 2026-12-23 12:30 Beijing = 2026-12-23T04:30:00Z
  assert.equal(
    getBeijingGreeting(Date.parse("2026-12-23T04:30:00Z")).greeting,
    "中午好",
  );

  // 2026-12-23 16:00 Beijing = 2026-12-23T08:00:00Z
  assert.equal(
    getBeijingGreeting(Date.parse("2026-12-23T08:00:00Z")).greeting,
    "下午好",
  );

  // 2026-12-24 01:30 Beijing = 2026-12-23T17:30:00Z (crosses UTC day boundary into Thursday)
  const lateNight = getBeijingGreeting(Date.parse("2026-12-23T17:30:00Z"));
  assert.equal(lateNight.greeting, "夜深了");
  assert.equal(lateNight.dateLabel, "2026年12月24日");
  assert.equal(lateNight.weekdayLabel, "星期四");

  // 2026-12-23 20:00 Beijing = 2026-12-23T12:00:00Z
  assert.equal(
    getBeijingGreeting(Date.parse("2026-12-23T12:00:00Z")).greeting,
    "晚上好",
  );
});

test("findOutboundReceiptPath locates authorized visible outbound receipt route", async () => {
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

test("buildFallbackDispatchedOrder constructs printable order from dispatch snapshot", async () => {
  const { buildFallbackDispatchedOrder } = await loadHomeHelpers();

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
      item_count: 3,
    },
  });

  assert.equal(order.code, "O-202612-0088");
  assert.equal(order.status, "已出库");
  assert.equal(order.type, "样品出库");
  assert.equal(order.customer_name, "正时紧固件客户");
  assert.equal(order.departure_time, 1797955200);
  assert.equal(order.remark, "加急发货");

  const minimal = buildFallbackDispatchedOrder({
    code: "O-202612-0089",
    print: false,
  });
  assert.equal(minimal.code, "O-202612-0089");
  assert.equal(minimal.status, "已出库");
  assert.equal(minimal.type, "销售出库");
  assert.ok(minimal.departure_time > 0);
});

test("getAvatarMonogram extracts clean monogram fallback", async () => {
  const { getAvatarMonogram } = await loadHomeHelpers();
  assert.equal(getAvatarMonogram("张师傅"), "张");
  assert.equal(getAvatarMonogram("  alice "), "A");
  assert.equal(getAvatarMonogram(""), "仓");
  assert.equal(getAvatarMonogram(undefined), "仓");
});

test("home view integrates minimalist quick dispatch dialog and A5 print handoff", () => {
  const homePath = path.join(webRoot, "src/views/home/index.vue");
  const source = fs.readFileSync(homePath, "utf8");

  assert.match(source, /Dispatch/, "home should mount Dispatch wizard dialog");
  assert.match(source, /DeliveryPrint/, "home should chain into A5 DeliveryPrint dialog");
  assert.match(source, /OrderQrCode/, "home should support viewing order QR code");
  assert.match(source, /canDispatch/, "home should gate dispatch entry by permission");
  assert.match(source, /white-space:\s*normal/, "home must reset layout nowrap");
  assert.match(source, /立即极速开单/, "home should display primary quick dispatch CTA");
});
