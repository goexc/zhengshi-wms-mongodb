import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import vm from "node:vm";
import { stripTypeScriptTypes } from "node:module";
import { computed, reactive, ref, watch } from "vue";
import { stripImports } from "./helpers/source.mjs";

const read = (path) => fs.readFileSync(new URL("../" + path, import.meta.url), "utf8");

function loadPopupBack() {
	const source = read("utils/popup-back.ts").replace(/^export /gm, "");
	const context = vm.createContext({});
	vm.runInContext(
		stripTypeScriptTypes(source) +
			"\nthis.api = { registerPopupBack, unregisterPopupBack, dismissActivePopup, hasActivePopup, clearPopupBackForPage, resetPopupBackStack };",
		context
	);
	return context.api;
}

test("popup back stack dismisses topmost popup on matching page in LIFO order and cleans up on unload", () => {
	const api = loadPopupBack();
	const closed = [];
	const a = api.registerPopupBack(() => closed.push("customer"), "/pages/outbound/order");
	const b = api.registerPopupBack(() => closed.push("model"), "/pages/outbound/order");
	api.registerPopupBack(() => closed.push("report-date"), "pages/outbound/report?x=1");

	assert.equal(api.hasActivePopup("/pages/outbound/order"), true);
	assert.equal(api.dismissActivePopup("/pages/outbound/order"), true);
	assert.deepEqual(closed, ["model"]);
	assert.equal(api.dismissActivePopup("/pages/outbound/order"), true);
	assert.deepEqual(closed, ["model", "customer"]);
	assert.equal(api.dismissActivePopup("/pages/outbound/order"), false);

	// Unregistering an already removed token is safe, and report popup remains intact.
	api.unregisterPopupBack(a);
	api.unregisterPopupBack(b);
	assert.equal(api.hasActivePopup("/pages/outbound/report"), true);
	api.clearPopupBackForPage("/pages/outbound/report");
	assert.equal(api.hasActivePopup("/pages/outbound/report"), false);
	assert.equal(api.dismissActivePopup("/pages/outbound/report"), false);
});

test("cl-popup registers on open, dismisses cleanly on back press, and releases on close/unmount", () => {
	const api = loadPopupBack();
	let script = read("uni_modules/cool-ui/components/cl-popup/cl-popup.uvue").match(
		/<script[^>]*>([\s\S]*?)<\/script>/
	)[1];
	script = stripTypeScriptTypes(stripImports(script));

	const emitted = [];
	const props = reactive({
		modelValue: false,
		direction: "bottom",
		size: "80%",
		showMask: true,
		maskClosable: true,
		showHeader: true,
		showClose: true,
		swipeClose: false,
		swipeCloseThreshold: 120,
		keepAlive: false,
		enablePortal: true,
		title: "选择客户",
		pt: {}
	});
	let unmounted = null;
	const timers = [];
	const context = vm.createContext({
		ref,
		reactive,
		computed,
		watch: (src, cb, opts) => watch(src, cb, { ...opts, flush: "sync" }),
		onUnmounted: (fn) => {
			unmounted = fn;
		},
		defineOptions: () => {},
		defineSlots: () => {},
		defineProps: () => props,
		defineEmits: () => (event, payload) => {
			emitted.push({ event, payload });
			if (event === "update:modelValue") props.modelValue = payload;
		},
		defineExpose: () => {},
		getSafeAreaHeight: () => 0,
		isAppIOS: () => false,
		parseClass: () => "",
		parsePt: (value) => value || {},
		getUnit: (value) => `${value}`,
		isDark: ref(false),
		router: { path: () => "/pages/outbound/order", isCustomNavbarPage: () => true },
		config: { zIndex: 600 },
		registerPopupBack: api.registerPopupBack,
		unregisterPopupBack: api.unregisterPopupBack,
		setTimeout: (fn) => {
			timers.push(fn);
			return timers.length;
		},
		clearTimeout: () => {}
	});
	vm.runInContext(script + "\nthis.subject = { open, close, visible, status };", context);

	// Opening popup registers a back handler on the current route.
	props.modelValue = true;
	assert.equal(context.subject.visible.value, true);
	assert.equal(api.hasActivePopup("/pages/outbound/order"), true);
	// Advance open animation timer so status transitions to open (1).
	timers.shift()();
	assert.equal(context.subject.status.value, 1);

	// Pressing back dismisses the popup instead of leaving the page.
	assert.equal(api.dismissActivePopup("/pages/outbound/order"), true);
	assert.equal(api.hasActivePopup("/pages/outbound/order"), false);
	assert.equal(context.subject.status.value, 2);
	// Complete close animation timer -> visible and v-model reset to false.
	timers.pop()();
	assert.equal(props.modelValue, false);
	assert.equal(context.subject.visible.value, false);

	// Re-opening after dismiss works cleanly and unmounting releases the registration.
	props.modelValue = true;
	assert.equal(api.hasActivePopup("/pages/outbound/order"), true);
	// Rapid reopen while closing animation (status == 2) is still running cancels close timer and restores popup.
	timers.pop()();
	assert.equal(context.subject.status.value, 1);
	props.modelValue = false;
	assert.equal(context.subject.status.value, 2);
	assert.equal(context.subject.visible.value, true);
	props.modelValue = true;
	assert.equal(context.subject.visible.value, true);
	assert.equal(context.subject.status.value, 0);
	assert.equal(api.hasActivePopup("/pages/outbound/order"), true);
	unmounted();
	assert.equal(api.hasActivePopup("/pages/outbound/order"), false);
});

test("cl-popup left drawer supports left-swipe close while ignoring vertical scroll gestures", () => {
	const api = loadPopupBack();
	let script = read("uni_modules/cool-ui/components/cl-popup/cl-popup.uvue").match(
		/<script[^>]*>([\s\S]*?)<\/script>/
	)[1];
	script = stripTypeScriptTypes(stripImports(script));

	const props = reactive({
		modelValue: false,
		direction: "left",
		size: "87%",
		showMask: true,
		maskClosable: true,
		showHeader: false,
		showClose: false,
		swipeClose: true,
		swipeCloseThreshold: 80,
		keepAlive: false,
		enablePortal: true,
		title: "",
		pt: {}
	});
	const timers = [];
	const context = vm.createContext({
		ref,
		reactive,
		computed,
		watch: (src, cb, opts) => watch(src, cb, { ...opts, flush: "sync" }),
		onUnmounted: () => {},
		defineOptions: () => {},
		defineSlots: () => {},
		defineProps: () => props,
		defineEmits: () => (event, payload) => {
			if (event === "update:modelValue") props.modelValue = payload;
		},
		defineExpose: () => {},
		getSafeAreaHeight: () => 0,
		isAppIOS: () => false,
		parseClass: () => "",
		parsePt: (value) => value || {},
		getUnit: (value) => `${value}`,
		isDark: ref(false),
		router: { path: () => "/pages/index/home", isCustomNavbarPage: () => true },
		config: { zIndex: 600 },
		registerPopupBack: api.registerPopupBack,
		unregisterPopupBack: api.unregisterPopupBack,
		setTimeout: (fn) => {
			timers.push(fn);
			return timers.length;
		},
		clearTimeout: () => {}
	});
	vm.runInContext(
		script + "\nthis.subject = { status, isOpened, onTouchStart, onTouchMove, onTouchEnd, popupStyle };",
		context
	);

	props.modelValue = true;
	timers.shift()(); // status -> 1
	timers.shift()(); // isOpened -> true
	assert.equal(context.subject.isOpened.value, true);

	// Vertical scroll inside left drawer must NOT trigger horizontal swipe close
	context.subject.onTouchStart({ touches: [{ clientX: 200, clientY: 200 }] });
	context.subject.onTouchMove({ touches: [{ clientX: 195, clientY: 120 }] });
	context.subject.onTouchEnd();
	assert.equal(context.subject.status.value, 1);

	// Horizontal left swipe past threshold closes the left drawer
	context.subject.onTouchStart({ touches: [{ clientX: 220, clientY: 200 }] });
	context.subject.onTouchMove({ touches: [{ clientX: 110, clientY: 205 }] });
	assert.equal(context.subject.popupStyle.value.transform, "translateX(-110px)");
	context.subject.onTouchEnd();
	assert.equal(context.subject.status.value, 2);
	assert.equal(api.hasActivePopup("/pages/index/home"), false);
});

test("material edit back press dismisses active popup before leave-confirmation dialog", () => {
	const api = loadPopupBack();
	const modals = [];
	const navBack = [];
	let backHandler = null;
	let unloadHandler = null;
	let script = read("pages/material/edit.uvue").match(/<script setup lang="ts">([\s\S]*?)<\/script>/)[1];
	script = stripTypeScriptTypes(stripImports(script));

	const context = vm.createContext({
		ref,
		computed,
		useStore: () => ({ user: { hasCredential: () => true, hasPermission: () => true } }),
		router: { back: () => navBack.push("back") },
		errorMessage: (e) => e.message,
		getMaterial: async () => ({}),
		updateMaterial: async () => {},
		dismissActivePopup: api.dismissActivePopup,
		clearPopupBackForPage: api.clearPopupBackForPage,
		onLoad: () => {},
		onShow: () => {},
		onBackPress: (fn) => {
			backHandler = fn;
		},
		onUnload: (fn) => {
			unloadHandler = fn;
		},
		uni: {
			$on: () => {},
			$off: () => {},
			$emit: () => {},
			showToast: () => {},
			showModal: (opts) => modals.push(opts)
		}
	});
	vm.runInContext(script + "\nthis.subject = { form, handleTopbarBack };", context);
	context.subject.form.value = { id: "1", name: "Changed" };

	let popupClosed = false;
	api.registerPopupBack(() => {
		popupClosed = true;
	}, "/pages/material/edit");

	// First back press closes the active popup without triggering leave confirmation.
	assert.equal(backHandler(), true);
	assert.equal(popupClosed, true);
	assert.equal(modals.length, 0);
	assert.equal(navBack.length, 0);

	// Second back press with unsaved edits now triggers leave confirmation normally.
	assert.equal(backHandler(), true);
	assert.equal(modals.length, 1);

	unloadHandler();
});

test("every route containing a popup or selector component handles onBackPress via dismissActivePopup", () => {
	const config = JSON.parse(read("pages.json").replace(/^\s*\/\/.*$/gm, ""));
	const popupPattern =
		/<(cl-popup|cl-select|cl-select-date|cl-action-sheet|cl-confirm|cl-cascader|cl-calendar-select|CustomerPicker|MaterialModelSelect)\b/;

	for (const route of config.pages) {
		if (route.meta?.isDialog === true) continue;
		const source = read(route.path + ".uvue");
		const template = source.split("<script")[0];
		if (!popupPattern.test(template)) continue;
		assert.match(
			source,
			/onBackPress\s*\([\s\S]*?dismissActivePopup\s*\(/,
			`${route.path} uses a popup/selector and must intercept onBackPress`
		);
		assert.match(
			source,
			/clearPopupBackForPage\s*\(/,
			`${route.path} must clear popup back entries on unload`
		);
	}
});

test("floating bottom navigation bar uses 100% transparent backdrop without blocking Android touches", () => {
	const pageSource = read("components/wms/Page.uvue");
	const homeSource = read("pages/index/home.uvue");
	const stylesSource = read("styles/wms.scss");
	const stripH5Only = source =>
		source
			.replace(/\/\*\s*#ifdef\s+H5\s*\*\/[\s\S]*?\/\*\s*#endif\s*\*\//g, "")
			.replace(/\/\*[\s\S]*?\*\//g, "");

	assert.match(pageSource, /<cl-footer[\s\S]*?background-color="transparent"/);
	assert.doesNotMatch(pageSource, /<cl-footer[\s\S]*?background-color="#eaf5f0"/);
	assert.match(pageSource, /\.shell-nav-wrap\s*\{[\s\S]*?background-color:\s*transparent;/);
	assert.match(homeSource, /\.tab-shell-footer\s*\{[\s\S]*?background-color:\s*transparent;/);
	assert.match(homeSource, /\.shell-nav-wrap\s*\{[\s\S]*?background-color:\s*transparent;/);
	assert.match(stylesSource, /\.wms-float-footer-wrapper[\s\S]*?background-color:\s*transparent;/);

	// On Android (outside #ifdef H5), ancestor containers MUST NOT declare pointer-events: none,
	// because uni-app x Android UniView.dispatchTouchEvent short-circuits and drops all child taps.
	assert.doesNotMatch(stripH5Only(pageSource), /pointer-events\s*:\s*none/);
	assert.doesNotMatch(stripH5Only(homeSource), /pointer-events\s*:\s*none/);
	assert.doesNotMatch(stripH5Only(stylesSource), /pointer-events\s*:\s*none/);

	// On H5, CSS pointer-events pass-through stays enabled.
	assert.match(pageSource, /\/\*\s*#ifdef\s+H5\s*\*\/[\s\S]*?pointer-events:\s*none;[\s\S]*?\/\*\s*#endif\s*\*\//);
	assert.match(pageSource, /\/\*\s*#ifdef\s+H5\s*\*\/[\s\S]*?pointer-events:\s*auto;[\s\S]*?\/\*\s*#endif\s*\*\//);
	assert.match(homeSource, /\/\*\s*#ifdef\s+H5\s*\*\/[\s\S]*?pointer-events:\s*none;[\s\S]*?\/\*\s*#endif\s*\*\//);
	assert.match(homeSource, /\/\*\s*#ifdef\s+H5\s*\*\/[\s\S]*?pointer-events:\s*auto;[\s\S]*?\/\*\s*#endif\s*\*\//);
});
