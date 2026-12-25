import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import vm from "node:vm";
import { stripTypeScriptTypes } from "node:module";
import { computed, ref, watch } from "vue";
import { stripImports } from "./helpers/source.mjs";

function source(file, page = false) {
	let value = fs.readFileSync(new URL("../" + file, import.meta.url), "utf8");
	if (page) value = value.match(/<script setup lang="ts">([\s\S]*?)<\/script>/)[1];
	return stripTypeScriptTypes(stripImports(value).replace(/^export /gm, ""));
}

const run = (context, code) => vm.runInContext(code, context);
const plain = (value) => JSON.parse(JSON.stringify(value));
const settle = () => new Promise((resolve) => setImmediate(resolve));

function serviceContext(overrides = {}) {
	const parseToObject = (v) => JSON.parse(JSON.stringify(v ?? {}));
	const ctx = vm.createContext({ parseToObject, ...overrides });
	run(ctx, source("types/material-quote.ts"));
	run(ctx, source("services/material-quote.ts"));
	return ctx;
}

test("material quote service validates inputs, formats Beijing day boundaries and normalizes payloads", async () => {
	const calls = [];
	let reply = { total: 0, list: null };
	const c = serviceContext({
		request: async (options) => {
			calls.push(plain(options));
			return reply;
		}
	});

	assert.equal(run(c, "beijingDateStartTimestamp('2026-02-30')"), 0);
	assert.equal(run(c, "beijingDateEndTimestamp('2026-02-30')"), 0);
	const start = run(c, "beijingDateStartTimestamp('2026-12-01')");
	const end = run(c, "beijingDateEndTimestamp('2026-12-17')");
	assert.equal(end - run(c, "beijingDateStartTimestamp('2026-12-17')"), 86399);
	const startBJ = new Date((start + 8 * 3600) * 1000);
	const endBJ = new Date((end + 8 * 3600) * 1000);
	assert.equal(startBJ.getUTCFullYear(), 2026);
	assert.equal(startBJ.getUTCMonth(), 11);
	assert.equal(startBJ.getUTCDate(), 1);
	assert.equal(startBJ.getUTCHours(), 0);
	assert.equal(endBJ.getUTCDate(), 17);
	assert.equal(endBJ.getUTCHours(), 23);
	assert.equal(endBJ.getUTCMinutes(), 59);
	assert.equal(endBJ.getUTCSeconds(), 59);

	await assert.rejects(
		run(
			c,
			"fetchNewCustomerMaterials({page:1,size:20,customer_id:'',start_time:'2026-12-01',end_time:'2026-12-17',quote_status:'',material_name:'',material_model:''})"
		),
		/请先选择客户/
	);
	await assert.rejects(
		run(
			c,
			"fetchNewCustomerMaterials({page:1,size:20,customer_id:'bad-id',start_time:'2026-12-01',end_time:'2026-12-17',quote_status:'',material_name:'',material_model:''})"
		),
		/客户标识无效/
	);
	await assert.rejects(
		run(
			c,
			"fetchNewCustomerMaterials({page:1,size:20,customer_id:'0123456789abcdef01234567',start_time:'2026-12-17',end_time:'2026-12-01',quote_status:'',material_name:'',material_model:''})"
		),
		/截止日期不能早于起始日期/
	);
	assert.equal(calls.length, 0);

	const emptyPage = await run(
		c,
		"fetchNewCustomerMaterials({page:1,size:20,customer_id:'0123456789abcdef01234567',start_time:'2026-12-01',end_time:'2026-12-17',quote_status:' quoted ',material_name:' 螺栓 ',material_model:' M8 '})"
	);
	assert.deepEqual(plain(emptyPage), { total: 0, list: [] });
	assert.deepEqual(calls[0], {
		url: "/material/new_delivery",
		method: "GET",
		data: {
			page: 1,
			size: 20,
			customer_id: "0123456789abcdef01234567",
			start_time: "2026-12-01",
			end_time: "2026-12-17",
			quote_status: "quoted",
			material_name: "螺栓",
			material_model: "M8"
		}
	});

	reply = {
		total: 1,
		list: [
			{
				id: "65a000000000000000000001",
				customer_id: "0123456789abcdef01234567",
				customer_name: "华东机械",
				material_id: "65a000000000000000000002",
				material_name: "高强螺栓",
				material_model: "M8x30",
				material_specification: "8.8级",
				material_unit: "件",
				first_delivery_time: start,
				first_delivery_order_code: "O-20261201-090000-001",
				first_delivery_quantity: 120,
				first_delivery_price: 2.5,
				quote_status: "priced",
				latest_quote_id: "65a000000000000000000003",
				latest_quote_no: "QT-20261201-001",
				latest_price: 2.85
			}
		]
	};
	const filled = await run(
		c,
		"fetchNewCustomerMaterials({page:1,size:20,customer_id:'0123456789abcdef01234567',start_time:'2026-12-01',end_time:'2026-12-17',quote_status:'',material_name:'',material_model:''})"
	);
	assert.equal(filled.total, 1);
	assert.equal(filled.list[0].latest_quote_no, "QT-20261201-001");
	assert.equal(filled.list[0].latest_price, 2.85);

	await assert.rejects(run(c, "fetchMaterialQuoteInfo('not-an-id')"), /报价单标识无效/);
	reply = {
		id: "65a000000000000000000003",
		quote_no: "QT-20261201-001",
		quote_mode: "detailed",
		status: "quoted",
		currency: "CNY",
		cost_items: [
			{ index: 2, category_code: "material", category_name: "材料成本", name: "辅料", enabled: true, custom: false, amount: 0.4, remark: "" },
			{ index: 1, category_code: "material", category_name: "材料成本", name: "原材料", enabled: true, custom: false, amount: 1.6, remark: "Q235" },
			{ index: 3, category_code: "material", category_name: "材料成本", name: "停用项", enabled: false, custom: false, amount: 9.9, remark: "" },
			{ index: 1, category_code: "logistics", category_name: "物流成本", name: "运费", enabled: true, custom: true, amount: 0.25, remark: "专线" }
		],
		total_cost: 2.25,
		profit_rate: 0.1,
		profit_amount: 0.25,
		tax_rate: 0.13,
		tax_amount: 0.325,
		final_price: 2.825,
		source_valid: true
	};
	const detail = await run(c, "fetchMaterialQuoteInfo('65a000000000000000000003')");
	assert.equal(calls.at(-1).url, "/material/quote/info");
	assert.equal(detail.quote_no, "QT-20261201-001");
	c.__costItems = detail.cost_items;
	const groups = plain(run(c, "groupEnabledQuoteCostItems(__costItems)"));
	assert.equal(groups.length, 2);
	assert.equal(groups[0].code, "material");
	assert.equal(groups[0].subtotal, 2);
	assert.deepEqual(groups[0].items.map((x) => x.name), ["原材料", "辅料"]);
	assert.equal(groups[1].code, "packing_logistics");
	assert.equal(groups[1].subtotal, 0.25);
});

test("material quote page handles search, applied-filter pagination, stale replies, reset and read-only navigation", async () => {
	const pending = [];
	const stops = [];
	const toRoutes = [];
	const pushedRoutes = [];
	const events = new Map();
	const allowed = ref(true);
	let mount;
	let unmount;
	let backHandler;
	let backCleared = "";

	const svc = serviceContext();
	const c = vm.createContext({
		ref,
		computed,
		watch: (v, cb) => {
			const stop = watch(v, cb, { flush: "sync" });
			stops.push(stop);
			return stop;
		},
		useStore: () => ({
			user: {
				canAccess: (feature) => (feature === "material_quote" ? allowed.value : true)
			}
		}),
		onLoad: (cb) => {
			mount = cb;
		},
		onUnload: (cb) => {
			unmount = cb;
		},
		onBackPress: (cb) => {
			backHandler = cb;
		},
		dismissActivePopup: () => true,
		clearPopupBackForPage: (p) => {
			backCleared = p;
		},
		uni: {
			$on: (name, cb) => events.set(name, cb),
			$off: (name) => events.delete(name)
		},
		router: {
			to: (url) => toRoutes.push(url),
			push: (opts) => pushedRoutes.push(plain(opts))
		},
		errorMessage: (err, fallback) => err?.message || fallback,
		beijingTodayParts: () => ({ year: 2026, month: 12, day: 17, hours: 10, minutes: 0, seconds: 0 }),
		companyNameValue: (v) => v,
		formatDateValue: () => "2026-12-01",
		formatQuantityValue: (v) => String(v),
		formatUnit: (v) => { const t = (v ?? "").trim(); return t === "" || t === "-" || t === "—" ? "" : t; },
		beijingDateStartTimestamp: (v) => run(svc, `beijingDateStartTimestamp('${v}')`),
		beijingDateEndTimestamp: (v) => run(svc, `beijingDateEndTimestamp('${v}')`),
		isValidObjectId: (v) => run(svc, `isValidObjectId('${v}')`),
		deliveryQuoteStatusLabel: (v) => run(svc, `deliveryQuoteStatusLabel('${v}')`),
		deliveryQuoteStatusTone: (v) => run(svc, `deliveryQuoteStatusTone('${v}')`),
		quotePriceText: (v) => run(svc, `quotePriceText(${Number(v)})`),
		fetchNewCustomerMaterials: (query) =>
			new Promise((resolve, reject) => pending.push({ query: plain(query), resolve, reject }))
	});
	run(c, source("types/material-quote.ts"));
	run(c, source("pages/material/quote.uvue", true));

	try {
		// Initial load with prefilled customer triggers query immediately using Beijing month-to-date range.
		mount({ customer_id: "0123456789abcdef01234567", name: "华东机械" });
		assert.equal(pending.length, 1);
		assert.equal(pending[0].query.customer_id, "0123456789abcdef01234567");
		assert.equal(pending[0].query.page, 1);
		assert.equal(pending[0].query.size, 20);
		assert.equal(pending[0].query.start_time, "2026-12-01");
		assert.equal(pending[0].query.end_time, "2026-12-17");
		assert.equal(run(c, "startDate.value"), "2026-12-01");
		assert.equal(run(c, "endDate.value"), "2026-12-17");

		// A newer search supersedes an older in-flight response.
		run(c, "materialModel.value = 'M8'; search()");
		assert.equal(pending.length, 2);
		assert.equal(pending[1].query.material_model, "M8");
		pending[1].resolve({
			total: 25,
			list: [
				{
					id: "d-new",
					customer_id: "0123456789abcdef01234567",
					customer_name: "华东机械",
					material_model: "M8",
					material_name: "螺栓",
					first_delivery_order_code: "O-20261201-001",
					quote_status: "quoted",
					latest_quote_id: "65a000000000000000000003",
					latest_quote_no: "QT-001",
					latest_price: 2.5
				}
			]
		});
		await settle();
		pending[0].resolve({ total: 1, list: [{ id: "d-stale" }] });
		await settle();
		assert.equal(run(c, "items.value[0].id"), "d-new");
		assert.equal(run(c, "total.value"), 25);

		// Editing unsubmitted filters does not leak into page 2 requests.
		run(c, "materialModel.value = 'UNAPPLIED'; changePage(2)");
		assert.equal(pending.length, 3);
		assert.equal(pending[2].query.page, 2);
		assert.equal(pending[2].query.material_model, "M8");
		pending[2].resolve({
			total: 25,
			list: [
				{
					id: "d-p2",
					material_model: "M8",
					first_delivery_order_code: "O-20261202-001",
					latest_quote_id: "65a000000000000000000004"
				}
			]
		});
		await settle();
		assert.equal(run(c, "currentPage.value"), 2);

		// Clicking quote detail, outbound link, and material archive navigates safely.
		run(c, "openQuoteDetail(items.value[0])");
		assert.equal(toRoutes.at(-1), "/pages/material/quote-detail?id=65a000000000000000000004");
		run(c, "openOutboundOrder(items.value[0])");
		assert.deepEqual(pushedRoutes.at(-1), {
			path: "/pages/outbound/detail",
			query: { code: "O-20261202-001", model: "M8" }
		});
		run(c, "openMaterial(items.value[0])");
		assert.deepEqual(pushedRoutes.at(-1), {
			path: "/pages/material/index",
			query: { model: "M8" }
		});

		// Reset clears filters and results cleanly.
		run(c, "resetSearch()");
		assert.equal(run(c, "customerId.value"), "");
		assert.equal(run(c, "materialModel.value"), "");
		assert.equal(run(c, "items.value.length"), 0);
		assert.equal(run(c, "queried.value"), false);

		// Permission loss clears data and hardware back delegates to popup stack.
		assert.equal(backHandler(), true);
		allowed.value = false;
		assert.equal(run(c, "items.value.length"), 0);

		unmount();
		assert.equal(backCleared, "/pages/material/quote");
		assert.equal(events.size, 0);
	} finally {
		stops.forEach((stop) => stop());
	}
});

test("material quote detail page stays read-only and blocks stale responses after permission loss", async () => {
	let resolveDetail;
	const stops = [];
	const events = new Map();
	const allowed = ref(true);
	let mount;
	let unmount;
	const svc = serviceContext();

	const c = vm.createContext({
		ref,
		computed,
		watch: (v, cb) => {
			const stop = watch(v, cb, { flush: "sync" });
			stops.push(stop);
			return stop;
		},
		useStore: () => ({
			user: { canAccess: (feature) => (feature === "material_quote" ? allowed.value : true) }
		}),
		onLoad: (cb) => {
			mount = cb;
		},
		onUnload: (cb) => {
			unmount = cb;
		},
		uni: {
			$on: (name, cb) => events.set(name, cb),
			$off: (name) => events.delete(name)
		},
		router: { push: () => {} },
		errorMessage: (err, fallback) => err?.message || fallback,
		companyNameValue: (v) => v,
		formatDateValue: () => "2026-12-01",
		formatDateTimeValue: () => "2026-12-01 09:00:00",
		formatUnit: (v) => { const t = (v ?? "").trim(); return t === "" || t === "-" || t === "—" ? "" : t; },
		materialQuoteStatusLabel: (v) => run(svc, `materialQuoteStatusLabel('${v}')`),
		materialQuoteStatusTone: (v) => run(svc, `materialQuoteStatusTone('${v}')`),
		quoteModeLabel: (v) => run(svc, `quoteModeLabel('${v}')`),
		quoteCurrencyPrefix: (v) => run(svc, `quoteCurrencyPrefix('${v}')`),
		quotePriceText: (v) => run(svc, `quotePriceText(${Number(v)})`),
		quotePercentText: (v) => run(svc, `quotePercentText(${Number(v)})`),
		groupEnabledQuoteCostItems: (items) => {
			svc.__items = items;
			return run(svc, "groupEnabledQuoteCostItems(__items)");
		},
		fetchMaterialQuoteInfo: () =>
			new Promise((resolve) => {
				resolveDetail = resolve;
			})
	});
	run(c, source("types/material-quote.ts"));
	run(c, source("pages/material/quote-detail.uvue", true));

	try {
		mount({ id: "65a000000000000000000003" });
		allowed.value = false;
		resolveDetail({ id: "65a000000000000000000003", quote_no: "QT-SECRET", cost_items: [] });
		await settle();
		assert.equal(run(c, "ready.value"), false);
		assert.equal(run(c, "record.value.quote_no"), "");
		unmount();
		assert.equal(events.size, 0);
	} finally {
		stops.forEach((stop) => stop());
	}
});

test("quote query and detail pages stay strictly read-only without write endpoints or edit actions", () => {
	const listSource = fs.readFileSync(new URL("../pages/material/quote.uvue", import.meta.url), "utf8");
	const detailSource = fs.readFileSync(
		new URL("../pages/material/quote-detail.uvue", import.meta.url),
		"utf8"
	);
	const serviceSource = fs.readFileSync(
		new URL("../services/material-quote.ts", import.meta.url),
		"utf8"
	);
	const listTemplate = listSource.split("<script")[0];
	const detailTemplate = detailSource.split("<script")[0];

	assert.doesNotMatch(serviceSource, /method:\s*["'](POST|PUT|PATCH|DELETE)["']/);
	assert.doesNotMatch(serviceSource, /\/new_delivery\/rebuild|\/quote\/(submit|price|void|export)/);
	assert.doesNotMatch(listTemplate, />\s*(新增报价|编辑报价|重建记录|导出报价)\s*</);
	assert.doesNotMatch(detailTemplate, />\s*(保存草稿|提交报价|转最终定价|作废报价|编辑报价)\s*</);
	assert.match(listTemplate, /CustomerPicker/);
	assert.match(listTemplate, /cl-select-date/);
	assert.match(listTemplate, /报价状态/);
});
