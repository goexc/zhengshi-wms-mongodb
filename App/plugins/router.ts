import type { PluginConfig } from "@/.cool/types/config";
import { router, useStore } from "@/.cool";
// #ifdef APP-ANDROID
import { ensureForceUpdateGuard } from "@/services/update";
// #endif

const SAFE_RETURN_ROUTES: string[] = [
	"/pages/index/home",
	"/pages/index/my",
	"/pages/material/index",
	"/pages/outbound/order",
	"/pages/outbound/report",
	"/pages/business/customer",
	"/pages/business/supplier",
	"/pages/business/customer-transactions",
	"/pages/plan/index",
	"/pages/set/about"
];

export default {
	install(_app: VueApp) {
		router.beforeEach((to, _from, next) => {
			const { user } = useStore();
			// #ifdef APP-ANDROID
			setTimeout(() => {
				ensureForceUpdateGuard();
			}, 180);
			// #endif
			if (to.meta["isAuth"] == false || user.hasCredential()) {
				next();
				return;
			}
			const cleanPath = to.path.split("?")[0];
			if (SAFE_RETURN_ROUTES.includes(cleanPath)) {
				uni.setStorageSync("wms.returnTo", cleanPath);
			} else {
				uni.removeStorageSync("wms.returnTo");
			}
			router.login();
		});
	}
} as PluginConfig;
