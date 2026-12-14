import type { PluginConfig } from "@/.cool/types/config";
import { router, useStore } from "@/.cool";
import { SAFE_RETURN_ROUTES } from "@/utils/main-tabs";
// #ifdef APP-ANDROID
import { ensureForceUpdateGuard } from "@/services/update";
// #endif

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
