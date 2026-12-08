import { config, fallbackVersionCode } from "@/config";
import type { LocalAppVersion } from "@/types/update";

export function parseVersionCode(raw: string, fallback: number): number {
	const trimmed = raw.trim();
	if (trimmed == "") return fallback;
	const parsed = parseInt(trimmed, 10);
	if (isNaN(parsed) || parsed <= 0) return fallback;
	return parsed;
}

export function getLocalAppVersion(): LocalAppVersion {
	// #ifdef APP-ANDROID
	try {
		const info = uni.getAppBaseInfo();
		const name = (info.appVersion ?? "").trim();
		const code = parseVersionCode(info.appVersionCode ?? "", fallbackVersionCode);
		return {
			versionName: name != "" ? name : config.version,
			versionCode: code,
			platform: "android"
		};
	} catch (_) {
		return {
			versionName: config.version,
			versionCode: fallbackVersionCode,
			platform: "android"
		};
	}
	// #endif
	// #ifndef APP-ANDROID
	return {
		versionName: config.version,
		versionCode: fallbackVersionCode,
		platform: "web"
	};
	// #endif
}

export function formatAppVersionLabel(ver: LocalAppVersion): string {
	if (ver.versionCode > 0) {
		return `v${ver.versionName} (${ver.versionCode})`;
	}
	return `v${ver.versionName}`;
}

export function formatUpdateBytes(bytes: number): string {
	if (!Number.isFinite(bytes) || bytes <= 0) return "0 MB";
	if (bytes < 1024 * 1024) {
		return `${(bytes / 1024).toFixed(1)} KB`;
	}
	return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
}

export function splitReleaseNotes(notes: string): string[] {
	const raw = notes.trim();
	if (raw == "") return [] as string[];
	const lines: string[] = [];
	raw.split(/\r?\n/).forEach((line: string) => {
		const trimmed = line.trim();
		if (trimmed != "") lines.push(trimmed);
	});
	return lines;
}

function extractOrigin(url: string): string {
	const match = /^(https?:\/\/[^/?#]+)/i.exec(url.trim());
	if (match == null) return "";
	return (match[1] ?? "").toLowerCase();
}

export function resolveUpdateDownloadUrl(rawUrl: string, baseUrl: string): string {
	const trimmed = rawUrl.trim();
	const trimmedBase = baseUrl.trim().replace(/\/+$/, "");
	if (trimmed == "") return "";

	let fullUrl = "";
	if (trimmed.startsWith("/")) {
		if (trimmedBase == "" || (!trimmedBase.startsWith("https://") && !trimmedBase.startsWith("http://"))) {
			return "";
		}
		fullUrl = trimmedBase + trimmed;
	} else if (trimmed.startsWith("https://") || trimmed.startsWith("http://")) {
		fullUrl = trimmed;
	} else {
		return "";
	}

	const expectedOrigin = extractOrigin(trimmedBase);
	const actualOrigin = extractOrigin(fullUrl);
	if (expectedOrigin == "" || actualOrigin != expectedOrigin) {
		return "";
	}
	if (expectedOrigin.startsWith("https://") && !fullUrl.toLowerCase().startsWith("https://")) {
		return "";
	}

	const pathPart = fullUrl.slice(actualOrigin.length);
	if (!pathPart.startsWith("/app/version/download")) {
		return "";
	}
	return fullUrl;
}
