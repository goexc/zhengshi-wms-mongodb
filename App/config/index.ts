import type { Config } from "@/.cool/types/config";
import { dev } from "./dev";
import { prod } from "./prod";
export const isDev = process.env.NODE_ENV == "development";
export const fileBaseUrl = "https://wms.file.goexc.cn/images/";
// 应用标识与版本信息以 App/manifest.json 为唯一真源，由 vite.config.ts 在编译期自动注入。
export const appId = "__MANIFEST_APP_ID__";
export const fallbackVersionCode = 0;
export const ignoreTokens: string[] = ["/auth/login", "/app/version/check"];
export const config = {
	name: "__MANIFEST_APP_NAME__",
	version: "__MANIFEST_VERSION_NAME__",
	locale: "zh-cn",
	website: "",
	showDarkButton: false,
	isCustomTabBar: true,
	backTop: false,
	wx: { debug: false },
	...(isDev ? dev() : prod())
} as Config;
