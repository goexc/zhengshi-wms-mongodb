import { defineConfig, type Plugin } from "vite";
import { cool } from "@cool-vue/unix";
import { proxy } from "./config/proxy";
import tailwindcss from "tailwindcss";
import { existsSync, readFileSync } from "node:fs";
import { dirname, join, resolve as resolvePath } from "node:path";
import uni from "@dcloudio/vite-plugin-uni";

export type ManifestAppMeta = {
	appId: string;
	name: string;
	versionName: string;
	versionCode: number;
};

function stripJsonComments(raw: string): string {
	let result = "";
	let inString = false;
	let escaped = false;
	let i = 0;
	while (i < raw.length) {
		const ch = raw[i];
		const next = i + 1 < raw.length ? raw[i + 1] : "";
		if (inString) {
			result += ch;
			if (escaped) {
				escaped = false;
			} else if (ch == "\\") {
				escaped = true;
			} else if (ch == '"') {
				inString = false;
			}
			i++;
			continue;
		}
		if (ch == '"') {
			inString = true;
			result += ch;
			i++;
			continue;
		}
		if (ch == "/" && next == "/") {
			i += 2;
			while (i < raw.length && raw[i] != "\n") i++;
			continue;
		}
		if (ch == "/" && next == "*") {
			i += 2;
			while (i + 1 < raw.length && !(raw[i] == "*" && raw[i + 1] == "/")) i++;
			i += 2;
			continue;
		}
		result += ch;
		i++;
	}
	return result;
}

export function readManifestMeta(manifestPath: string): ManifestAppMeta {
	if (!existsSync(manifestPath)) {
		throw new Error(`未找到 manifest.json：${manifestPath}`);
	}
	const raw = readFileSync(manifestPath, "utf8").replace(/^\uFEFF/, "");
	const parsed = JSON.parse(stripJsonComments(raw)) as Record<string, unknown>;
	const appId = `${parsed.appid ?? ""}`.trim();
	const name = `${parsed.name ?? ""}`.trim();
	const versionName = `${parsed.versionName ?? ""}`.trim();
	const versionCodeRaw = `${parsed.versionCode ?? ""}`.trim();
	const versionCode = /^\d+$/.test(versionCodeRaw) ? parseInt(versionCodeRaw, 10) : 0;
	if (!appId || !name || !versionName || !Number.isInteger(versionCode) || versionCode <= 0) {
		throw new Error(
			`manifest.json 元数据无效（appid="${appId}", name="${name}", versionName="${versionName}", versionCode="${versionCodeRaw}"）`
		);
	}
	return { appId, name, versionName, versionCode };
}

export function injectManifestMeta(code: string, meta: ManifestAppMeta): string {
	let next = code;
	const replacements: Array<[RegExp, string, string]> = [
		[
			/export\s+const\s+appId\s*=\s*["'][^"']*["']\s*;/,
			`export const appId = ${JSON.stringify(meta.appId)};`,
			"appId"
		],
		[
			/export\s+const\s+fallbackVersionCode\s*=\s*\d+\s*;/,
			`export const fallbackVersionCode = ${meta.versionCode};`,
			"fallbackVersionCode"
		],
		[/\bname\s*:\s*["'][^"']*["']/, `name: ${JSON.stringify(meta.name)}`, "config.name"],
		[
			/\bversion\s*:\s*["'][^"']*["']/,
			`version: ${JSON.stringify(meta.versionName)}`,
			"config.version"
		]
	];
	for (const [pattern, replacement, field] of replacements) {
		if (!pattern.test(next)) {
			throw new Error(`未能向 App/config/index.ts 注入 ${field}，请检查字段声明格式。`);
		}
		next = next.replace(pattern, replacement);
	}
	return next;
}

function createManifestMetaPlugin(rootDir: string): Plugin {
	return {
		name: "wms-manifest-meta-inject",
		enforce: "pre",
		transform(code: string, id: string) {
			const normalizedId = id.split("?")[0].replace(/\\/g, "/");
			if (!normalizedId.endsWith("/config/index.ts")) {
				return null;
			}
			const candidates = [
				join(dirname(dirname(normalizedId)), "manifest.json"),
				join(rootDir, "manifest.json")
			];
			const manifestPath = candidates.find((p) => existsSync(p)) ?? candidates[0];
			this.addWatchFile(manifestPath);
			const meta = readManifestMeta(manifestPath);
			const nextCode = injectManifestMeta(code, meta);
			return nextCode !== code ? { code: nextCode, map: { mappings: "" } } : null;
		}
	};
}

function createTargetEnvPlugin(): Plugin {
	return {
		name: "wms-target-env-inject",
		enforce: "pre",
		transform(code: string, id: string) {
			const normalizedId = id.split("?")[0].replace(/\\/g, "/");
			if (!normalizedId.endsWith("/config/endpoints.ts")) {
				return null;
			}
			let fileCfg: Record<string, string> = {};
			// 仅当由 pack-android.ps1 显式激活（WMS_PACK_ACTIVE=1）时才读取瞬态 env 文件，
			// 防止构建被强杀中断残留的旧测试服文件静默污染后续 IDE 正式打包。
			if (process.env.WMS_PACK_ACTIVE === "1") {
				const repoFromId = dirname(dirname(dirname(normalizedId)));
				const candidates = [join(repoFromId, "certs", ".active-build-env-App.json")];
				if (process.env.UNI_INPUT_DIR) {
					candidates.push(
						join(resolvePath(process.env.UNI_INPUT_DIR, ".."), "certs", ".active-build-env-App.json")
					);
				}
				for (const envFile of candidates) {
					if (existsSync(envFile)) {
						try {
							const rawJson = readFileSync(envFile, "utf8").replace(/^\uFEFF/, "");
							const parsed = JSON.parse(rawJson);
							if (parsed && typeof parsed === "object") {
								fileCfg = parsed as Record<string, string>;
								break;
							}
						} catch (_) {
							// Ignore malformed transient env file
						}
					}
				}
			}
			const overrideApiBaseUrl = `${process.env.UNI_APP_API_BASE_URL ?? fileCfg.apiBaseUrl ?? ""}`.trim();
			if (overrideApiBaseUrl.length === 0) {
				return null;
			}
			const nextCode = code.replace(
				/export\s+const\s+apiBaseUrl\s*=\s*["'][^"']*["']\s*;/,
				`export const apiBaseUrl = ${JSON.stringify(overrideApiBaseUrl)};`
			);
			return nextCode !== code ? { code: nextCode, map: { mappings: "" } } : null;
		}
	};
}

for (const i in proxy) {
	proxy[`/${i}/`] = proxy[i];
}

export default defineConfig(() => {
	const rootDir = process.env.UNI_INPUT_DIR ? resolvePath(process.env.UNI_INPUT_DIR) : __dirname;
	return {
		plugins: [
			createManifestMetaPlugin(rootDir),
			createTargetEnvPlugin(),
			uni(),
			cool({
				proxy
			})
		],

		server: {
			port: 9900,
			proxy
		},

		css: {
			postcss: {
				plugins: [tailwindcss({ config: join(rootDir, "./tailwind.config.ts") })]
			}
		}
	};
});
