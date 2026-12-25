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
		getSafeAreaHeight: () => 24,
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
			"\nthis.subject = { visibleTabs, activeIndex, activePath, showTick, popupOpen, selectTab, onSwiperChange };",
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

test("main-tabs utility keeps only Workbench and My tabs while decoupling outbound and material", () => {
	const api = loadMainTabs();
	assert.deepEqual(
		Array.from(api.MAIN_TABS.map((item) => item.path)),
		["/pages/index/home", "/pages/index/my"]
	);
	assert.equal(api.isMainTabPath("/pages/index/home"), true);
	assert.equal(api.isMainTabPath("/pages/index/my"), true);
	assert.equal(api.isMainTabPath("/pages/outbound/order"), false);
	assert.equal(api.isMainTabPath("/pages/material/index"), false);
	assert.equal(api.isMainTabPath("/pages/outbound/detail"), false);

	assert.equal(api.resolveMainTabIndex(api.MAIN_TABS, "/pages/index/my"), 1);
	assert.equal(api.resolveMainTabIndex(api.MAIN_TABS, "/pages/outbound/order"), 0);

	api.setPendingMainTab("/pages/index/my");
	assert.equal(api.consumePendingMainTab(), "/pages/index/my");
	assert.equal(api.consumePendingMainTab(), "");

	api.setPendingMainTab("/pages/outbound/order");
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

test("home swiper shell syncs 2 bottom tabs, swipe events, pure white opaque acrylic nav, and back press", () => {
	const homeSource = read("pages/index/home.uvue");
	assert.match(homeSource, /\.shell-nav-pill\s*\{[\s\S]*?background-color:\s*#ffffff;/);
	assert.doesNotMatch(homeSource, /\.shell-nav-pill\s*\{[^}]*rgba\(24[46]/);

	const shell = mountHomeShell();
	assert.equal(shell.hiddenTabs.length, 1);
	assert.equal(shell.visibleTabs.value.length, 2);
	assert.equal(shell.activeIndex.value, 0);
	assert.equal(shell.activePath.value, "/pages/index/home");

	// Native swiper gesture change from Workbench (0) -> My (1)
	shell.onSwiperChange({ detail: { current: 1 } });
	assert.equal(shell.activeIndex.value, 1);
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

	// Next back press on My tab returns to Workbench instead of exiting immediately
	assert.equal(shell.triggerBack(), true);
	assert.equal(shell.activeIndex.value, 0);
	assert.equal(shell.activePath.value, "/pages/index/home");

	// Back press on Workbench returns false so App onLastPageBackPress handles double-back exit
	assert.equal(shell.triggerBack(), false);

	// onShow consumes pending main tab (/pages/index/my) and increments showTick
	shell.mainTabsApi.setPendingMainTab("/pages/index/my");
	shell.triggerShow();
	assert.equal(shell.activePath.value, "/pages/index/my");
	assert.equal(shell.showTick.value, 1);

	// Session change resets back to Workbench
	shell.events.get("wms.session.changed")();
	assert.equal(shell.activePath.value, "/pages/index/home");
	assert.equal(shell.activeIndex.value, 0);

	shell.dispose();
});

test("HomePanel navigates to outbound, material, and tool pages via router.to without bottom tabs", () => {
	const mainTabsApi = loadMainTabs();
	const emitted = [];
	const routes = [];
	const userInfo = ref({ name: "张三" });
	const source = read("components/wms/HomePanel.uvue");
	const template = source.split("<script")[0];
	const script = source.match(/<script setup lang="ts">([\s\S]*?)<\/script>/)[1];
	const context = vm.createContext({
		computed,
		defineOptions: () => {},
		defineProps: () => ({ embedded: true }),
		defineEmits: () => (name, payload) => emitted.push({ name, payload }),
		useStore: () => ({ user: { info: userInfo, canAccess: () => true, get: () => {} } }),
		router: { to: (path) => routes.push(path) },
		isMainTabPath: mainTabsApi.isMainTabPath
	});
	vm.runInContext(
		stripTypeScriptTypes(stripImports(script)) +
			"\nthis.open = open; this.greetingTitle = greetingTitle;",
		context
	);

	// 顶部标题栏仅显示左对齐问候语，不再包含“工作台”、“x 项可用”、“双喜 WMS”与公司/部门名称行
	assert.match(template, /<WmsPage[\s\S]*?:title="greetingTitle"[\s\S]*?:back="false"/);
	assert.doesNotMatch(template, /title="工作台"|:badge=|:hero-banner|<template #hero>|双喜 WMS|department_name|home-hero/);

	assert.equal(context.greetingTitle.value, "你好，张三");
	userInfo.value = { name: "  李四  " };
	assert.equal(context.greetingTitle.value, "你好，李四");
	userInfo.value = { name: "   " };
	assert.equal(context.greetingTitle.value, "你好，同事");
	userInfo.value = null;
	assert.equal(context.greetingTitle.value, "你好，同事");

	context.open("/pages/outbound/order");
	context.open("/pages/material/index");
	context.open("/pages/outbound/report");
	context.open("/pages/index/my");

	assert.deepEqual(routes, [
		"/pages/outbound/order",
		"/pages/material/index",
		"/pages/outbound/report"
	]);
	assert.deepEqual(emitted, [{ name: "select-tab", payload: "/pages/index/my" }]);
});
