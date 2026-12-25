import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import vm from "node:vm";
import { stripTypeScriptTypes } from "node:module";
import { parse as parseScript } from "@babel/parser";

function executable(path, expose, context = {}) {
	let source = fs.readFileSync(new URL("../" + path, import.meta.url), "utf8");
	if (path.endsWith(".uvue")) source = source.match(/<script setup lang="ts">([\s\S]*?)<\/script>/)[1];
	const ast = parseScript(source, { sourceType: "module", plugins: ["typescript"] });
	for (const item of ast.program.body.filter((item) => item.type === "ImportDeclaration").reverse()) {
		source = source.slice(0, item.start) + source.slice(item.end);
	}
	source = source.replaceAll("export ", "");
	const sandbox = vm.createContext(context);
	vm.runInContext(stripTypeScriptTypes(source) + `\nthis.subject = { ${expose} };`, sandbox);
	return sandbox.subject;
}

function deferred() {
	let resolve, reject;
	const promise = new Promise((ok, fail) => { resolve = ok; reject = fail; });
	return { promise, resolve, reject };
}

function pageContext(overrides = {}) {
	const events = [];
	return {
		ref: (value) => ({ value }), computed: (get) => ({ get value() { return get(); } }), watch: () => {},
		defineOptions: () => {}, defineProps: () => ({ embedded: false, active: true, showTick: 0, initialModel: "" }),
		setTimeout, clearTimeout,
		useStore: () => ({ user: { hasCredential: () => true, canAccess: () => true, hasPermission: () => true } }),
		onMounted: () => {}, onUnmounted: () => {}, onLoad: () => {}, onShow: () => {}, onUnload: () => {}, onBackPress: () => {},
		dismissActivePopup: () => false, clearPopupBackForPage: () => {},
		errorMessage: (error, fallback) => error?.message || fallback,
		uni: { $on: () => {}, $off: () => {}, $emit: (name) => events.push(name), showToast: () => {}, showModal: () => {} },
		router: { back: () => {}, push: () => {}, params: () => ({}) },
		storage: { remove: () => {} }, events, ...overrides
	};
}

test("company and material customer name shortening strips longer keywords first with safe fallbacks", () => {
	const {
		companyName,
		materialPriceCustomerName: name,
		sortKeywordsLongestFirst,
		stripKeywordsLongestFirst
	} = executable(
		"utils/wms-format.ts",
		"companyName, materialPriceCustomerName, sortKeywordsLongestFirst, stripKeywordsLongestFirst"
	);

	// 任意乱序词表都会先按词长降序去重，避免先删“有限公司”导致“科技有限公司”无法匹配。
	assert.deepEqual(
		JSON.parse(
			JSON.stringify(
				sortKeywordsLongestFirst([
					"有限公司",
					"科技有限公司",
					"机械科技有限公司",
					"有限公司",
					"  "
				])
			)
		),
		["机械科技有限公司", "科技有限公司", "有限公司"]
	);
	assert.equal(stripKeywordsLongestFirst("华东科技有限公司", ["有限公司", "科技有限公司"]), "华东");
	assert.equal(
		stripKeywordsLongestFirst("山东省潍坊市诸城市华东", [
			"山东",
			"山东省",
			"潍坊",
			"潍坊市",
			"诸城",
			"诸城市"
		]),
		"华东"
	);

	// 客户、供应商通用裁剪：优先裁剪长复合后缀，不误伤前缀品牌词，结果为空时回退原名。
	assert.equal(companyName("华东科技有限公司"), "华东");
	assert.equal(companyName("诸城市华东机械科技有限公司"), "诸城市华东");
	assert.equal(companyName("华东精密机械科技有限公司"), "华东精密");
	assert.equal(companyName("华东机械制造有限公司"), "华东");
	assert.equal(companyName("华东机械科技股份有限公司"), "华东");
	assert.equal(companyName("华东科技有限责任公司"), "华东");
	assert.equal(companyName("华东股份有限公司"), "华东");
	assert.equal(companyName("华东有限责任公司"), "华东");
	assert.equal(companyName("华东责任有限公司"), "华东");
	assert.equal(companyName("华东有限公司"), "华东");
	assert.equal(companyName("华东商贸有限公司"), "华东");
	assert.equal(companyName("华东工贸有限公司"), "华东");
	assert.equal(companyName("华东贸易有限公司"), "华东");
	assert.equal(companyName("华东实业有限公司"), "华东");
	assert.equal(companyName("华东集团有限公司"), "华东");
	assert.equal(companyName("顺丰速运（集团）有限公司"), "顺丰速运");
	assert.equal(companyName("华东汽车零部件有限公司"), "华东");
	assert.equal(companyName("华东新材料有限公司"), "华东");
	assert.equal(companyName("华东高科技有限公司"), "华东");
	assert.equal(companyName("华东投资（有限合伙）"), "华东投资");
	assert.equal(companyName("科技先锋有限公司"), "科技先锋");
	assert.equal(companyName("华东科技有限公司（诸城分公司）"), "华东（诸城分公司）");
	assert.equal(companyName("双喜机械厂"), "双喜机械厂");
	assert.equal(companyName("  华东机械科技有限公司  "), "华东");
	assert.equal(companyName("科技有限公司"), "科技有限公司");
	assert.equal(companyName("有限公司"), "有限公司");
	assert.equal(companyName("   "), "");

	// 物料历史报价客户简称：保留行业与地域精简并按词长优先裁剪。
	assert.equal(name("山东省诸城市华东机械科技有限公司"), "华东");
	assert.equal(name("潍坊市诸城华南股份农业汽车部件装备制造工贸有限责任公司"), "华南");
	assert.equal(name("山东省潍坊市华东汽车零部件有限公司"), "华东");
	assert.equal(name("诸城市华东商贸有限公司"), "华东");
	assert.equal(name("华东精密制造有限公司"), "华东精密");
	assert.equal(name("华东责任有限公司"), "华东");
	assert.equal(name("ABC Trading"), "ABC Trading");
	assert.equal(name("科技有限公司"), "科技有限公司");
	assert.equal(name("  "), "未指定客户");
	assert.equal(name(null), "未指定客户");

	// 确认已扩大应用 companyName 裁剪的关键页面均已接入，且往来单位详情保留单位全称。
	for (const relPath of [
		"components/wms/OutboundOrderPanel.uvue",
		"components/wms/OutboundDetailDrawer.uvue",
		"components/wms/CustomerPicker.uvue",
		"pages/outbound/detail.uvue",
		"pages/outbound/receipt.uvue",
		"pages/outbound/report.uvue",
		"pages/business/components/PartnerList.uvue",
		"pages/business/customer-documents.uvue",
		"pages/business/customer-document-detail.uvue",
		"pages/business/customer-transactions.uvue",
		"pages/material/quote.uvue",
		"pages/material/quote-detail.uvue",
		"pages/plan/index.uvue"
	]) {
		const content = fs.readFileSync(new URL("../" + relPath, import.meta.url), "utf8");
		assert.match(content, /companyName\(/, `${relPath} should apply companyName`);
	}
	const partnerList = fs.readFileSync(
		new URL("../pages/business/components/PartnerList.uvue", import.meta.url),
		"utf8"
	);
	assert.match(partnerList, /单位全称/);

	const { formatUnit } = executable("utils/wms-format.ts", "formatUnit");
	assert.equal(formatUnit(null), "");
	assert.equal(formatUnit(""), "");
	assert.equal(formatUnit("   "), "");
	assert.equal(formatUnit("-"), "");
	assert.equal(formatUnit("—"), "");
	assert.equal(formatUnit("  件  "), "件");

	// 所有业务页面与组件中严禁使用 "-" 作为单位属性占位。
	for (const relPath of [
		"components/wms/OutboundDetailDrawer.uvue",
		"components/wms/MaterialPanel.uvue",
		"components/wms/MaterialDetailDrawer.uvue",
		"pages/outbound/detail.uvue",
		"pages/outbound/report.uvue",
		"pages/outbound/edit.uvue",
		"pages/outbound/receipt.uvue",
		"pages/plan/index.uvue",
		"pages/material/quote.uvue",
		"pages/material/quote-detail.uvue"
	]) {
		const content = fs.readFileSync(new URL("../" + relPath, import.meta.url), "utf8");
		assert.doesNotMatch(
			content,
			/function\s+unitText[\s\S]{0,120}:\s*["'][-—]["']/,
			`${relPath} must not use dash placeholder in unitText`
		);
		assert.doesNotMatch(
			content,
			/material_unit[\s\S]{0,120}:\s*["'][-—]["']/,
			`${relPath} must not use dash placeholder for material_unit`
		);
	}
});

test("material services normalize null collections and use the WMS contracts", async () => {
	const calls = [];
	let reply = { total: 0, list: null };
	const service = executable("services/material.ts", "getMaterials, getMaterial, updateMaterial, parseMaterialSnapshot", {
		parse: (value) => value, parseToObject: (value) => value ?? {},
		request: async (options) => { calls.push(options); return reply; }
	});
	assert.deepEqual(JSON.parse(JSON.stringify(await service.getMaterials({ page: 1, size: 20, model: "A" }))), { total: 0, list: [] });
	assert.equal(calls[0].url, "/material");
	assert.equal(calls[0].data.model, "A");
	reply = { id: "material-a", prices: null };
	assert.equal((await service.getMaterial("material-a")).prices.length, 0);
	assert.equal(calls.at(-1).url, "/material/info");
	assert.equal(calls.at(-1).data.id, "material-a");

	assert.equal(service.parseMaterialSnapshot(null), null);
	assert.equal(service.parseMaterialSnapshot({}), null);
	const snap = service.parseMaterialSnapshot({
		id: "m-1",
		model: "ZS-100",
		name: "连接板",
		unit: "-",
		prices: [{ price: 12.5, since: 1700000000, customer_id: "c1", customer_name: "华东机械有限公司" }]
	});
	assert.equal(snap.id, "m-1");
	assert.equal(snap.prices.length, 1);
	assert.equal(snap.prices[0].price, 12.5);
	assert.equal(snap.prices[0].source_valid, true);
});

test("new material searches supersede in-flight results and page changes replace rows", async () => {
	const calls = [];
	const page = executable("components/wms/MaterialPanel.uvue", "load, search, items, total, keyword, loading, clearSession, currentPage", pageContext({
		getMaterials: (query) => { const call = { query, ...deferred() }; calls.push(call); return call.promise; }
	}));
	page.keyword.value = "old";
	page.search();
	page.keyword.value = "new";
	page.search();
	assert.equal(calls.length, 2);
	calls[1].resolve({ total: 40, list: Array.from({ length: 20 }, (_, i) => ({ id: `new-${i}` })) });
	await new Promise((resolve) => setImmediate(resolve));
	calls[0].resolve({ total: 1, list: [{ id: "stale" }] });
	await new Promise((resolve) => setImmediate(resolve));
	assert.equal(page.items.value[0].id, "new-0");
	assert.equal(page.total.value, 40);
	assert.equal(page.loading.value, false);
	const pending = page.load(2);
	assert.equal(calls.length, 3);
	assert.equal(calls[2].query.page, 2);
	assert.equal(calls[2].query.model, "new");
	calls[2].resolve({ total: 40, list: Array.from({ length: 20 }, (_, i) => ({ id: `next-${i}` })) });
	await pending;
	assert.equal(page.items.value.length, 20);
	assert.equal(page.currentPage.value, 2);
	assert.equal(page.items.value[0].id, "next-0");
});

test("failed page loading retries the same page and logout discards a late response", async () => {
	const calls = [];
	const page = executable("components/wms/MaterialPanel.uvue", "load, items, loadError, clearSession, retry", pageContext({
		getMaterials: (query) => { const call = { query, ...deferred() }; calls.push(call); return call.promise; }
	}));
	const first = page.load(1, true);
	calls[0].reject(new Error("network"));
	await first;
	assert.equal(page.loadError.value, "network");
	page.retry();
	assert.equal(calls[1].query.page, 1);
	page.clearSession();
	calls[1].resolve({ total: 1, list: [{ id: "another-user" }] });
	await new Promise((resolve) => setImmediate(resolve));
	assert.equal(page.items.value.length, 0);
});

test("typing invalidates an old response before debounce and blocks old-query pagination", async () => {
	let onInput;
	let fireTimer;
	const calls = [];
	const page = executable("components/wms/MaterialPanel.uvue", "load, items, keyword, changePage", pageContext({
		watch: (_source, callback) => { if (onInput == null) onInput = callback; },
		setTimeout: (callback) => { fireTimer = callback; return 1; }, clearTimeout: () => {},
		getMaterials: (query) => { const call = { query, ...deferred() }; calls.push(call); return call.promise; }
	}));
	const old = page.load(1, true);
	page.keyword.value = "new model";
	onInput();
	// The old-query paginator is hidden while search debounce is pending.
	assert.equal(calls.length, 1);
	calls[0].resolve({ total: 1, list: [{ id: "stale" }] });
	await old;
	assert.equal(page.items.value.length, 0);
	fireTimer();
	assert.equal(calls.length, 2);
	assert.equal(calls[1].query.model, "new model");
	calls[1].resolve({ total: 1, list: [{ id: "latest" }] });
	await new Promise((resolve) => setImmediate(resolve));
	assert.equal(page.items.value[0].id, "latest");

});

test("returning to the applied search restarts a query interrupted by typing", async () => {
	let onInput;
	let timer = null;
	const calls = [];
	const page = executable("components/wms/MaterialPanel.uvue", "load, items, keyword, loading", pageContext({
		watch: (_source, callback) => { if (onInput == null) onInput = callback; },
		setTimeout: (callback) => { timer = callback; return 1; }, clearTimeout: () => { timer = null; },
		getMaterials: (query) => { const call = { query, ...deferred() }; calls.push(call); return call.promise; }
	}));
	const initial = page.load(1, true);
	page.keyword.value = "temporary";
	onInput();
	page.keyword.value = "";
	onInput();
	assert.equal(timer, null);
	assert.equal(calls.length, 2);
	assert.equal(calls[1].query.model, "");
	assert.equal(page.loading.value, true);
	calls[0].resolve({ total: 1, list: [{ id: "stale" }] });
	await initial;
	assert.equal(page.items.value.length, 0);
	calls[1].resolve({ total: 1, list: [{ id: "current" }] });
	await new Promise((resolve) => setImmediate(resolve));
	assert.equal(page.items.value[0].id, "current");
	assert.equal(page.loading.value, false);
});

test("material list editing preserves the selected identity and checks current permissions", () => {
	const calls = [];
	let allowed = true;
	const page = executable("components/wms/MaterialPanel.uvue", "edit, canEdit", pageContext({
		useStore: () => ({ user: { hasPermission: () => allowed } }),
		router: { push: options => calls.push(JSON.parse(JSON.stringify(options))) }
	}));
	page.edit({ id: "selected-material" });
	assert.deepEqual(calls, [{ path: "/pages/material/edit", query: { id: "selected-material" } }]);
	page.edit({ id: "" });
	allowed = false;
	assert.equal(page.canEdit.value, false);
	page.edit({ id: "selected-material" });
	assert.equal(calls.length, 1);
});

test("outbound and plan material links retain the complete model and respect access", () => {
	for (const [path, field] of [["pages/outbound/detail.uvue", "model"], ["pages/plan/index.uvue", "material_model"]]) {
		const calls = [];
		let allowed = true;
		const page = executable(path, "openMaterial", pageContext({
			useStore: () => ({ user: { canAccess: () => allowed } }),
			router: { push: options => calls.push(JSON.parse(JSON.stringify(options))) }
		}));
		const model = "型号 X & A+B/50%#?=";
		page.openMaterial({ material_id: "m1", [field]: model });
		assert.deepEqual(calls, [{ path: "/pages/material/index", query: { model } }]);
		page.openMaterial({ material_id: "m1", [field]: "" });
		allowed = false;
		page.openMaterial({ material_id: "m1", [field]: model });
		assert.equal(calls.length, 1);
	}
});

test("list drawing saves suppress duplicates, recover from failure and ignore old-session results", async () => {
	const calls = [], messages = [];
	const context = pageContext({
		materialImageUrlValue: path => "https://example.invalid/" + path,
		saveMaterialImage: url => { const call = { url, ...deferred() }; calls.push(call); return call.promise; }
	});
	context.uni.showToast = options => messages.push(options.title);
	const page = executable("components/wms/MaterialPanel.uvue", "saveImage, savingImageId, clearSession", context);
	const item = { id: "m1", image: "drawing.png" };
	const first = page.saveImage(item);
	await page.saveImage(item);
	assert.equal(calls.length, 1);
	assert.equal(calls[0].url, "https://example.invalid/drawing.png");
	calls[0].reject(new Error("保存失败"));
	await first;
	assert.equal(page.savingImageId.value, "");
	assert.deepEqual(messages, ["保存失败"]);
	const retry = page.saveImage(item);
	calls[1].resolve("保存成功");
	await retry;
	assert.deepEqual(messages, ["保存失败", "保存成功"]);
	const stale = page.saveImage(item);
	page.clearSession();
	calls[2].resolve("旧结果");
	await stale;
	assert.equal(messages.length, 2);
	assert.equal(page.savingImageId.value, "");
});

test("material edit retains failed input, preserves the image and identity, and refreshes only after success", async () => {
	const calls = [];
	let fail = true;
	const context = pageContext({ updateMaterial: async (payload) => { calls.push(payload); if (fail) throw new Error("validation failed"); } });
	const page = executable("pages/material/edit.uvue", "form, quantityInput, submit, saveError, saving, validate, quantityError", context);
	page.form.value = { id: "original-id", image: "original-image.jpg", name: "Edited name", model: " A-01 ", material: "Steel", specification: "20x30", surface_treatment: "", strength_grade: "", quantity: 0, unit: "件", remark: "Keep this text" };
	page.quantityInput.value = "2.5";
	await page.submit();
	assert.equal(page.form.value.remark, "Keep this text");
	assert.equal(page.saveError.value, "validation failed");
	assert.equal(page.saving.value, false);
	assert.equal(context.events.length, 0);
	assert.equal(calls[0].id, "original-id");
	assert.equal(calls[0].image, "original-image.jpg");
	assert.equal(calls[0].quantity, 2.5);
	assert.equal(calls[0].model, "A-01");
	assert.equal(Object.hasOwn(calls[0], "category_id"), false);
	assert.equal(Object.hasOwn(calls[0], "price"), false);
	fail = false;
	await page.submit();
	assert.deepEqual(context.events, ["wms.material.changed"]);
	page.quantityInput.value = "-1";
	assert.equal(page.validate(), false);
	page.quantityInput.value = "";
	assert.equal(page.validate(), false);
	page.quantityInput.value = "NaN";
	assert.equal(page.validate(), false);
});

test("material query page uses compact emerald header, icon search, docked pagination, left drawer and back handling", () => {
	const panelSource = fs.readFileSync(new URL("../components/wms/MaterialPanel.uvue", import.meta.url), "utf8");
	const drawerSource = fs.readFileSync(new URL("../components/wms/MaterialDetailDrawer.uvue", import.meta.url), "utf8");
	const routeSource = fs.readFileSync(new URL("../pages/material/index.uvue", import.meta.url), "utf8");

	// 顶部压缩、纯图标深绿搜索/扫码按钮、取消冗余标题栏、分页固定在底部、卡片底部客户-单价分区、接入左侧抽屉。
	assert.match(panelSource, /:compact-header="true"/);
	assert.match(panelSource, /:has-footer="total > 0 && !pendingSearch"/);
	assert.match(panelSource, /<template #footer>[\s\S]*?<cl-pagination\b/);
	assert.match(panelSource, /name="search-line"/);
	assert.match(panelSource, /name="qr-scan-2-line"/);
	assert.match(panelSource, /@tap="scanMaterialModel"/);
	assert.match(panelSource, /class="material-price-strip"[\s\S]*?class="material-price-customer"[\s\S]*?class="material-price-num"/);
	assert.doesNotMatch(panelSource, />搜索</);
	assert.doesNotMatch(panelSource, />详情</);
	assert.doesNotMatch(panelSource, /点击查看详情/);
	assert.doesNotMatch(panelSource, />物料清单</);
	assert.match(panelSource, /<MaterialDetailDrawer\b/);
	assert.match(panelSource, /rgba\(6,\s*78,\s*59,\s*0\.52\)/);

	// 左侧详情抽屉：87% 宽、左滑关闭、红色单价、客户简称裁剪。
	assert.match(drawerSource, /<cl-popup[\s\S]*?direction="left"[\s\S]*?size="87%"[\s\S]*?:swipe-close="true"/);
	assert.match(drawerSource, /materialPriceCustomerName\(/);
	assert.match(drawerSource, /\.drawer-price-num\s*\{[\s\S]*?color:\s*#ea580c;/);
	assert.match(drawerSource, /\.drawer-price-yen\s*\{[\s\S]*?color:\s*#ea580c;/);

	// 独立物料路由必须拦截返回键关闭抽屉并在卸载时清理弹窗栈。
	assert.match(routeSource, /onBackPress\s*\([\s\S]*?dismissActivePopup\s*\(\s*["']\/pages\/material\/index["']\s*\)/);
	assert.match(routeSource, /onUnload\s*\([\s\S]*?clearPopupBackForPage\s*\(\s*["']\/pages\/material\/index["']\s*\)/);

	// 验证紧凑卡片辅助函数与左侧抽屉连续切换逻辑。
	const panel = executable(
		"components/wms/MaterialPanel.uvue",
		"items, total, currentPage, headerCountText, intText, cleanAttr, unitText, cardTitleLine, cardPrices, hasCardTags, openDrawer, stepDrawer, drawerOpen, drawerMaterialId, drawerIndex, clearSession",
		pageContext({
			parseToObject: (v) => JSON.parse(JSON.stringify(v ?? {})),
			getSafeAreaHeight: () => 20,
			formatUnit: (v) => {
				const t = (v ?? "").trim();
				return t === "" || t === "-" || t === "—" ? "" : t;
			}
		})
	);
	assert.equal(panel.intText(1436.0), "1436");
	panel.total.value = 1436.0;
	panel.currentPage.value = 1;
	assert.equal(panel.headerCountText.value, "第1/72页 · 1436种");
	assert.equal(panel.unitText("-"), "");
	assert.equal(panel.unitText("件"), "件");
	assert.equal(panel.cardTitleLine({ name: "螺栓", specification: "-" }), "螺栓");
	assert.equal(panel.cardTitleLine({ name: "螺栓", specification: "M8x30" }), "螺栓 · M8x30");

	const list = [
		{
			id: "m1",
			model: "A-01",
			name: "螺钉",
			image: "",
			material: "-",
			specification: "-",
			unit: "-",
			remark: "",
			prices: [
				{ price: 10, since: 100, customer_name: "甲公司" },
				{ price: 12.5, since: 200, customer_name: "乙公司" }
			]
		},
		{ id: "m2", model: "A-02", name: "垫片", image: "d.png", material: "", specification: "10mm", unit: "个", remark: "", prices: [] }
	];
	assert.equal(panel.cardPrices(list[0]).length, 2);
	assert.equal(panel.cardPrices(list[1]).length, 0);
	assert.equal(panel.hasCardTags(list[0]), false);
	assert.equal(panel.hasCardTags(list[1]), true);

	panel.items.value = list;
	panel.openDrawer(list[0]);
	assert.equal(panel.drawerOpen.value, true);
	assert.equal(panel.drawerMaterialId.value, "m1");
	assert.equal(panel.drawerIndex.value, 0);
	panel.stepDrawer(1);
	assert.equal(panel.drawerMaterialId.value, "m2");
	assert.equal(panel.drawerIndex.value, 1);
	panel.stepDrawer(1); // 超界不变
	assert.equal(panel.drawerMaterialId.value, "m2");
	panel.stepDrawer(-1);
	assert.equal(panel.drawerMaterialId.value, "m1");
	panel.clearSession();
	assert.equal(panel.drawerOpen.value, false);
	assert.equal(panel.drawerMaterialId.value, "");
});

test("material detail drawer strips dash placeholders, steps safely, and guards edit/save actions", () => {
	const emitted = [];
	let canEdit = true;
	let sessionCleared = null;
	const props = {
		modelValue: true,
		material: {
			id: "m1",
			model: "ZS-88",
			name: "端盖",
			image: "drawings/m1.png",
			specification: "-",
			material: "45#钢",
			surface_treatment: "发黑",
			strength_grade: "—",
			unit: "-",
			remark: "重点检验",
			prices: [{ price: 28.5, since: 1700000000, customer_id: "c1", customer_name: "山东省诸城市华东机械科技有限公司", source_valid: true, source_invalid_reason: "" }]
		},
		positionIndex: 1,
		totalInList: 3,
		savingImageId: "",
		openTick: 1
	};
	const service = executable("services/material.ts", "parseMaterialSnapshot", {
		parse: (v) => v,
		parseToObject: (v) => v ?? {}
	});
	const drawer = executable(
		"components/wms/MaterialDetailDrawer.uvue",
		"visible, current, attrRows, canPrev, canNext, positionLabel, stepPrev, stepNext, triggerSaveImage, triggerEdit, clearSession",
		pageContext({
			defineProps: () => props,
			defineEmits: () => (event, payload) => emitted.push({ event, payload }),
			watch: (_src, cb, opts) => {
				if (opts?.immediate) cb();
			},
			onMounted: (fn) => fn(),
			useStore: () => ({ user: { hasPermission: () => canEdit } }),
			largeText: { value: false },
			parseMaterialSnapshot: service.parseMaterialSnapshot,
			formatUnit: (v) => {
				const t = (v ?? "").trim();
				return t === "" || t === "-" || t === "—" ? "" : t;
			},
			uni: {
				$on: (name, fn) => {
					if (name === "wms.session.changed") sessionCleared = fn;
				},
				$off: () => {},
				setClipboardData: () => {},
				showToast: () => {}
			}
		})
	);

	assert.equal(drawer.visible.value, true);
	assert.equal(drawer.positionLabel.value, "2/3");
	assert.equal(drawer.canPrev.value, true);
	assert.equal(drawer.canNext.value, true);
	assert.deepEqual(
		JSON.parse(JSON.stringify(drawer.attrRows.value)),
		[
			{ label: "材质", value: "45#钢" },
			{ label: "表面处理", value: "发黑" }
		]
	);

	drawer.stepPrev();
	drawer.stepNext();
	drawer.triggerSaveImage();
	drawer.triggerEdit();
	assert.deepEqual(
		emitted.map((e) => e.event),
		["step", "step", "save-image", "edit"]
	);

	// 正在保存时防重复触发；无编辑权限时屏蔽编辑
	props.savingImageId = "m1";
	canEdit = false;
	drawer.triggerSaveImage();
	drawer.triggerEdit();
	assert.equal(emitted.length, 4);

	sessionCleared();
	assert.equal(drawer.visible.value, false);
	assert.equal(drawer.current.value, null);
});

test("material scan parser extracts models from plain QR, JSON, URLs, labels and rejects unrelated schemes", () => {
	const api = executable("services/material.ts", "extractScanMaterialModel", {
		parse: (v) => v,
		parseToObject: (v) => v ?? {},
		request: async () => null
	});

	assert.equal(api.extractScanMaterialModel("  RGV2201350894  "), "RGV2201350894");
	assert.equal(api.extractScanMaterialModel("\uFEFF BZF0016-441 \r\n"), "BZF0016-441");
	assert.equal(api.extractScanMaterialModel('{"model":"A-01"}'), "A-01");
	assert.equal(api.extractScanMaterialModel('{"material_model":"B-02"}'), "B-02");
	assert.equal(api.extractScanMaterialModel('{"materialModel":"C-03"}'), "C-03");
	assert.equal(api.extractScanMaterialModel('{"code":"D-04"}'), "D-04");
	assert.equal(api.extractScanMaterialModel('{"foo":"bar"}'), "");
	assert.equal(api.extractScanMaterialModel("https://wms.example/m?model=RGV-1&x=1"), "RGV-1");
	assert.equal(api.extractScanMaterialModel("https://wms.example/m?material_model=M8%20x30#top"), "M8 x30");
	assert.equal(api.extractScanMaterialModel("物料型号：RGV2201350894\n名称：连杆"), "RGV2201350894");
	assert.equal(api.extractScanMaterialModel("图号: BZF-01"), "BZF-01");
	assert.equal(api.extractScanMaterialModel("BZF-02\n隔套"), "BZF-02");
	assert.equal(api.extractScanMaterialModel("https://www.baidu.com/"), "");
	assert.equal(api.extractScanMaterialModel("wxp://f2f0abc123"), "");
	assert.equal(api.extractScanMaterialModel("WIFI:S:office;T:WPA;P:123;;"), "");
	assert.equal(api.extractScanMaterialModel("   "), "");
});

test("material panel scan fills search box and triggers fuzzy search without opening left drawer", async () => {
	const toasts = [];
	const searchCalls = [];
	const service = executable("services/material.ts", "extractScanMaterialModel", {
		parse: (v) => v,
		parseToObject: (v) => v ?? {},
		request: async () => null
	});
	const panel = executable(
		"components/wms/MaterialPanel.uvue",
		"items, keyword, appliedKeyword, drawerOpen, openDrawer, handleScannedModel",
		pageContext({
			parseToObject: (v) => JSON.parse(JSON.stringify(v ?? {})),
			extractScanMaterialModel: service.extractScanMaterialModel,
			getMaterials: (query) => {
				searchCalls.push(query);
				return Promise.resolve({
					total: 1,
					list: [{ id: "m-hit", model: "RGV2201350894", name: "连杆" }]
				});
			},
			uni: {
				$on: () => {},
				$off: () => {},
				showToast: (opts) => toasts.push(opts.title)
			}
		})
	);

	// 1. 无效二维码不发请求
	panel.handleScannedModel("https://www.baidu.com/");
	assert.equal(searchCalls.length, 0);
	assert.equal(toasts.at(-1), "未识别到有效物料型号");

	// 2. 即使此前左侧抽屉处于打开状态，扫码后也应关闭抽屉、填充搜索框并触发列表模糊查询
	panel.items.value = [{ id: "m-old", model: "OLD-01", name: "旧料" }];
	panel.openDrawer(panel.items.value[0]);
	assert.equal(panel.drawerOpen.value, true);

	panel.handleScannedModel("物料型号：RGV2201350894\n名称：连杆");
	await new Promise((resolve) => setImmediate(resolve));
	assert.equal(panel.keyword.value, "RGV2201350894");
	assert.equal(panel.appliedKeyword.value, "RGV2201350894");
	assert.equal(panel.drawerOpen.value, false);
	assert.equal(searchCalls.length, 1);
	assert.equal(searchCalls[0].page, 1);
	assert.equal(searchCalls[0].size, 20);
	assert.equal(searchCalls[0].model, "RGV2201350894");
	assert.equal(panel.items.value[0].id, "m-hit");
});
