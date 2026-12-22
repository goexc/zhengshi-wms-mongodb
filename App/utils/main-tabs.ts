export type MainTabItem = {
	name: string;
	path: string;
	icon: string;
	feature: string;
};

export const MAIN_TABS: MainTabItem[] = [
	{ name: "工作台", path: "/pages/index/home", icon: "home-5-line", feature: "" },
	{ name: "出库", path: "/pages/outbound/order", icon: "truck-line", feature: "outbound" },
	{ name: "物料", path: "/pages/material/index", icon: "box-3-line", feature: "material" },
	{ name: "我的", path: "/pages/index/my", icon: "user-3-line", feature: "" }
];

// 401/未登录安全回跳白名单（不含强依赖 query 参数的详情/单客户流水页）
export const SAFE_RETURN_ROUTES: string[] = [
	"/pages/index/home",
	"/pages/index/my",
	"/pages/material/index",
	"/pages/material/quote",
	"/pages/outbound/order",
	"/pages/outbound/report",
	"/pages/business/customer",
	"/pages/business/supplier",
	"/pages/business/customer-documents",
	"/pages/plan/index",
	"/pages/set/about"
];

let pendingMainTabPath = "";

export function isMainTabPath(path: string): boolean {
	for (let i = 0; i < MAIN_TABS.length; i++) {
		if (MAIN_TABS[i].path == path) return true;
	}
	return false;
}

export function resolveMainTabIndex(tabs: MainTabItem[], path: string): number {
	if (tabs.length == 0) return 0;
	for (let i = 0; i < tabs.length; i++) {
		if (tabs[i].path == path) return i;
	}
	return 0;
}

export function setPendingMainTab(path: string): void {
	pendingMainTabPath = isMainTabPath(path) ? path : "";
}

export function consumePendingMainTab(): string {
	const value = pendingMainTabPath;
	pendingMainTabPath = "";
	return value;
}
