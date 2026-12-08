import type { Config } from "@/.cool/types/config";
import { dev } from "./dev";
import { prod } from "./prod";
export const isDev = process.env.NODE_ENV == "development";
export const fileBaseUrl = "https://wms.file.goexc.cn/images/";
export const appId = "__UNI__F188260";
export const fallbackVersionCode = 203;
export const ignoreTokens: string[] = ["/auth/login", "/app/version/check"];
export const config = {
 name: "双喜 WMS", version: "2.0.3", locale: "zh-cn", website: "",
 showDarkButton: false, isCustomTabBar: true, backTop: false, wx: { debug: false },
 ...(isDev ? dev() : prod())
} as Config;
