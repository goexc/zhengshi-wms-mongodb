import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import vm from "node:vm";
import { stripTypeScriptTypes } from "node:module";
import { computed, reactive, ref, watch } from "vue";
import { stripImports } from "./helpers/source.mjs";

const read = (path) => fs.readFileSync(new URL("../" + path, import.meta.url), "utf8");

function loadMainTabs() {
	const source = read("utils/main-tabs.ts").replace(/^export /gm, "");
	const context = vm.createContext({});
	vm.runInContext(
		stripTypeScriptTypes(source) +
			"\nthis.api = { MAIN_TABS, isMainTabPath, resolveMainTabIndex, setPendingMainTab, consumePendingMainTab };",
		context
	);
	return context.api;
}

function loadPopupBack() {
	const source = read("utils/popup-back.ts").replace(/^export /gm, "");
	const context = vm.createContext({});
	vm.runInContext(
		stripTypeScriptTypes(source) +
			"\nthis.api = { registerPopupBack, unregisterPopupBack, dismissActivePopup, hasActivePopup, clearPopupBackForPage, resetPopupBackStack, subscribePopupBack };",
		context
	);
	return context.api;
}

function mountHomeShell({ permissions = ["outbound", "material"], permissionsReady = true } = {}) {
	const mainTabsApi = loadMainTabs();
	const popupApi = loadPopupBack();
	const allowed = reactive({ list: permissions.slice() });
	const stops = [];
	const events = new Map();
	const hiddenTabs = [];
	const navCalls = [];
	const user = {
		revision: ref(0),
		token: "test",
		permissionsReady: ref(permissionsReady),
		hasCredential: () => true,
		canAccess: (feature) => allowed.list.includes(feature)
	};
	let mountedFn = null;
	let showFn = null;
	let backPressFn = null;
	let unmountedFn = null;
	let unloadFn = null;

	const script = read("pages/index/home.uvue").match(/<script setup lang="ts">([\s\S]*?)<\/script>/)[1];
	const context = vm.createContext({
		ref,
		computed,
		watch: (src, cb, opts) => {
			const stop = watch(src, cb, { ...opts, flush: "sync" });
			stops.push(stop);
			return stop;
		},
		onMounted: (fn) => {
			mountedFn = fn;
		},
		onShow: (fn) => {
			showFn = fn;
		},
		onBackPress: (fn) => {
			backPressFn = fn;
		},
		onUnmounted: (fn) => {
			unmountedFn = fn;
		},
		onUnload: (fn) => {
			unloadFn = fn;
		},
		useStore: () => ({ user }),
		router: {
			login: () => navCalls.push("login"),
			to: (path) => navCalls.push(path)
		},
		uni: {
			hideTabBar: (opts) => hiddenTabs.push(opts),
			$on: (name, fn) => events.set(name, fn),
			$off: (name) => events.delete(name)
		},
		...mainTabsApi,
		...popupApi
	});

	vm.runInContext(
		stripTypeScriptTypes(stripImports(script)) +
			"\nthis.subject = { visibleTabs, activeIndex, activePath, showTick, popupOpen, selectTab, onSwiperChange, openCustomerPicker, onHoistedCustomerSelect, openMaterialPicker, onHoistedMaterialChange, resetOutboundPickers, customerPopupTick, customerPickTick, customerPickId, customerPickName, materialPopupTick, materialPickTick, materialPickModel, hoistedMaterialPickerKey };",
		context
	);
	mountedFn();

	return {
		...context.subject,
		user,
		allowed,
		mainTabsApi,
		popupApi,
		hiddenTabs,
		navCalls,
		events,
		triggerShow: () => showFn(),
		triggerBack: () => backPressFn(),
		dispose: () => {
			unmountedFn();
			unloadFn();
			stops.forEach((fn) => fn());
		}
	};
}

test("main-tabs utility resolves tab indices and consumes pending tab once", () => {
	const api = loadMainTabs();
	assert.equal(api.MAIN_TABS.length, 4);
	assert.equal(api.isMainTabPath("/pages/outbound/order"), true);
	assert.equal(api.isMainTabPath("/pages/outbound/detail"), false);

	const limited = api.MAIN_TABS.filter((item) => item.feature !== "outbound");
	assert.equal(api.resolveMainTabIndex(limited, "/pages/material/index"), 1);
	assert.equal(api.resolveMainTabIndex(limited, "/pages/outbound/order"), 0);

	api.setPendingMainTab("/pages/material/index");
	assert.equal(api.consumePendingMainTab(), "/pages/material/index");
	assert.equal(api.consumePendingMainTab(), "");

	api.setPendingMainTab("/pages/outbound/detail");
	assert.equal(api.consumePendingMainTab(), "");
});

test("popup-back subscribePopupBack notifies on stack mutations and stops after unsubscribe", () => {
	const api = loadPopupBack();
	let notifications = 0;
	const off = api.subscribePopupBack(() => {
		notifications += 1;
	});
	const token = api.registerPopupBack(() => {}, "/pages/index/home");
	assert.equal(notifications, 1);
	assert.equal(api.dismissActivePopup("/pages/index/home"), true);
	assert.equal(notifications, 2);
	api.unregisterPopupBack(token);
	assert.equal(notifications, 2);
	off();
	api.registerPopupBack(() => {}, "/pages/index/home");
	assert.equal(notifications, 2);
	api.resetPopupBackStack();
});

test("home swiper shell syncs bottom tabs, swipe change events, hoisted pickers, and back press", () => {
	const shell = mountHomeShell();
	assert.equal(shell.hiddenTabs.length, 1);
	assert.equal(shell.activeIndex.value, 0);
	assert.equal(shell.activePath.value, "/pages/index/home");

	// Native swiper gesture change from Workbench (0) -> Outbound (1) -> Material (2) -> My (3)
	shell.onSwiperChange({ detail: { current: 1 } });
	assert.equal(shell.activeIndex.value, 1);
	assert.equal(shell.activePath.value, "/pages/outbound/order");

	shell.onSwiperChange({ detail: { current: 2 } });
	assert.equal(shell.activePath.value, "/pages/material/index");

	// Bottom bar direct selection
	shell.selectTab("/pages/index/my");
	assert.equal(shell.activeIndex.value, 3);
	assert.equal(shell.activePath.value, "/pages/index/my");

	// Opening a popup disables swiper touch and hides floating bottom nav; back press dismisses popup first
	let closed = false;
	shell.popupApi.registerPopupBack(() => {
		closed = true;
	}, "/pages/index/home");
	assert.equal(shell.popupOpen.value, true);
	assert.equal(shell.triggerBack(), true);
	assert.equal(closed, true);
	assert.equal(shell.popupOpen.value, false);
	assert.equal(shell.activePath.value, "/pages/index/my");

	// Next back press on a non-home tab returns to Workbench instead of exiting immediately
	assert.equal(shell.triggerBack(), true);
	assert.equal(shell.activeIndex.value, 0);
	assert.equal(shell.activePath.value, "/pages/index/home");

	// Back press on Workbench returns false so App onLastPageBackPress handles double-back exit
	assert.equal(shell.triggerBack(), false);

	// Hoisted picker coordination
	shell.openCustomerPicker();
	assert.equal(shell.customerPopupTick.value, 1);
	shell.onHoistedCustomerSelect({ id: "c1", name: "测试客户", code: "C01" });
	assert.equal(shell.customerPickId.value, "c1");
	assert.equal(shell.customerPickName.value, "测试客户");
	assert.equal(shell.customerPickTick.value, 1);

	shell.openMaterialPicker();
	assert.equal(shell.materialPopupTick.value, 1);
	shell.onHoistedMaterialChange("M-100");
	assert.equal(shell.materialPickModel.value, "M-100");
	assert.equal(shell.materialPickTick.value, 1);

	shell.resetOutboundPickers();
	assert.equal(shell.customerPickId.value, "");
	assert.equal(shell.materialPickModel.value, "");
	assert.equal(shell.hoistedMaterialPickerKey.value, 1);

	// onShow consumes pending main tab and increments showTick for active panel refresh
	shell.mainTabsApi.setPendingMainTab("/pages/material/index");
	shell.triggerShow();
	assert.equal(shell.activePath.value, "/pages/material/index");
	assert.equal(shell.showTick.value, 1);

	shell.dispose();
});

test("home swiper shell applies deferred pending tab once permissions load and resets on session change", () => {
	const shell = mountHomeShell({ permissions: [], permissionsReady: false });
	assert.deepEqual(
		Array.from(shell.visibleTabs.value.map((item) => item.path)),
		["/pages/index/home", "/pages/index/my"]
	);

	// Request outbound tab before permissions arrive
	shell.mainTabsApi.setPendingMainTab("/pages/outbound/order");
	shell.triggerShow();
	assert.equal(shell.activePath.value, "/pages/index/home");

	// Permissions arrive -> visibleTabs expands and requested outbound tab activates automatically
	shell.allowed.list = ["outbound", "material"];
	shell.user.permissionsReady.value = true;
	shell.user.revision.value += 1;
	assert.equal(shell.visibleTabs.value.length, 4);
	assert.equal(shell.activePath.value, "/pages/outbound/order");
	assert.equal(shell.activeIndex.value, 1);

	// Session change resets back to Workbench
	shell.events.get("wms.session.changed")();
	assert.equal(shell.activePath.value, "/pages/index/home");
	assert.equal(shell.activeIndex.value, 0);

	shell.dispose();
});

test("HomePanel embedded core cards switch tabs via emit while tool cards navigate normally", () => {
	const emitted = [];
	const routes = [];
	const script = read("components/wms/HomePanel.uvue").match(/<script setup lang="ts">([\s\S]*?)<\/script>/)[1];
	const context = vm.createContext({
		computed,
		defineOptions: () => {},
		defineProps: () => ({ embedded: true }),
		defineEmits: () => (name, payload) => emitted.push({ name, payload }),
		useStore: () => ({ user: { canAccess: () => true, get: () => {} } }),
		router: { to: (path) => routes.push(path) }
	});
	vm.runInContext(stripTypeScriptTypes(stripImports(script)) + "\nthis.open = open;", context);

	context.open("/pages/outbound/order");
	context.open("/pages/material/index");
	context.open("/pages/outbound/report");

	assert.deepEqual(emitted, [
		{ name: "select-tab", payload: "/pages/outbound/order" },
		{ name: "select-tab", payload: "/pages/material/index" }
	]);
	assert.deepEqual(routes, ["/pages/outbound/report"]);
});
