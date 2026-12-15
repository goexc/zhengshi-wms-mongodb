import { reactive } from "vue";
import { parseToObject } from "@/.cool";
import { appId, config } from "@/config";
import type {
	AppUpdateInfo,
	CachedApkRecord,
	DismissedUpdateRecord,
	UpdateStateSnapshot
} from "@/types/update";
import { getLocalAppVersion, resolveUpdateDownloadUrl } from "@/utils/app-version";
import { computeLocalFileSha256 } from "@/utils/file-sha256";
import { canRequestPackageInstalls, openUnknownSourcesSettings } from "@/utils/android-install";
import { openWeb } from "@/uni_modules/cool-open-web";

export const UPDATE_CHECK_THROTTLE_MS = 30 * 60 * 1000;
export const UPDATE_CHECK_FAILURE_BACKOFF_MS = 30 * 1000;
export const UPDATE_DISMISS_COOLDOWN_MS = 24 * 60 * 60 * 1000;
export const STORAGE_KEY_DISMISSED = "wms.update.dismissed";
export const STORAGE_KEY_CACHED_APK = "wms.update.cachedApk";
export const STORAGE_KEY_FORCE_GATE = "wms.update.forceGate";
const UPDATE_DIALOG_ROUTE = "/pages/update/dialog";

export const updateState = reactive<UpdateStateSnapshot>({
	stage: "idle",
	checking: false,
	dialogOpen: false,
	hasUpdate: false,
	isForce: false,
	needsInstallPermission: false,
	progress: 0,
	downloadedBytes: 0,
	totalBytes: 0,
	error: "",
	info: null
});

let lastAutoCheckAt = 0;
let lastAutoCheckFailedAt = 0;
let activeDialogPage: UniPage | null = null;
let blockedByInstallPermission = false;
let awaitingInstallPermissionGrant = false;
// #ifdef APP-ANDROID
let activeDownloadTask: DownloadTask | null = null;
let activeDownloadSeq = 0;
// #endif

function stringField(row: UTSJSONObject, key: string): string {
	const value = row[key];
	return typeof value == "string" ? (value as string) : "";
}

function numberField(row: UTSJSONObject, key: string): number {
	const value = row[key];
	return typeof value == "number" && Number.isFinite(value as number) ? (value as number) : 0;
}

function boolField(row: UTSJSONObject, key: string): boolean {
	const value = row[key];
	return typeof value == "boolean" ? (value as boolean) : false;
}

export function isValidSha256(value: string): boolean {
	return /^[0-9a-f]{64}$/.test(value.trim().toLowerCase());
}

export function normalizeAppUpdateInfo(raw: any | null, baseUrl: string): AppUpdateInfo {
	const row = parseToObject(raw);
	const rawMode = stringField(row, "update_mode").trim().toLowerCase();
	const mode = rawMode == "force" || rawMode == "optional" ? rawMode : "none";
	const resolvedUrl = resolveUpdateDownloadUrl(stringField(row, "download_url"), baseUrl);
	const sha256 = stringField(row, "sha256").trim().toLowerCase();
	const validPackage = resolvedUrl != "" && isValidSha256(sha256);
	return {
		has_update: boolField(row, "has_update") && mode != "none" && validPackage,
		update_mode: validPackage ? mode : "none",
		latest_version_name: stringField(row, "latest_version_name").trim(),
		latest_version_code: Math.floor(numberField(row, "latest_version_code")),
		min_supported_version_code: Math.floor(numberField(row, "min_supported_version_code")),
		title: stringField(row, "title").trim(),
		release_notes: stringField(row, "release_notes").trim(),
		download_url: validPackage ? resolvedUrl : "",
		file_size: Math.floor(numberField(row, "file_size")),
		sha256: isValidSha256(sha256) ? sha256 : "",
		published_at: Math.floor(numberField(row, "published_at"))
	};
}

function readDismissedRecord(): DismissedUpdateRecord | null {
	try {
		const raw = uni.getStorageSync(STORAGE_KEY_DISMISSED);
		if (raw == null || typeof raw != "string" || (raw as string).trim() == "") return null;
		const parsed = parseToObject(JSON.parse(raw as string));
		const versionCode = Math.floor(numberField(parsed, "version_code"));
		const dismissedAt = Math.floor(numberField(parsed, "dismissed_at"));
		if (versionCode <= 0 || dismissedAt <= 0) return null;
		return { version_code: versionCode, dismissed_at: dismissedAt };
	} catch (_) {
		return null;
	}
}

export function shouldSuppressOptionalPrompt(versionCode: number, nowMs: number): boolean {
	const record = readDismissedRecord();
	if (record == null) return false;
	if (record.version_code != versionCode) return false;
	return nowMs - record.dismissed_at >= 0 && nowMs - record.dismissed_at < UPDATE_DISMISS_COOLDOWN_MS;
}

function writeDismissedRecord(versionCode: number, nowMs: number): void {
	try {
		const payload: DismissedUpdateRecord = {
			version_code: versionCode,
			dismissed_at: nowMs
		};
		uni.setStorageSync(STORAGE_KEY_DISMISSED, JSON.stringify(payload));
	} catch (_) {
		// Ignore storage failure
	}
}

function readCachedApkRecord(): CachedApkRecord | null {
	try {
		const raw = uni.getStorageSync(STORAGE_KEY_CACHED_APK);
		if (raw == null || typeof raw != "string" || (raw as string).trim() == "") return null;
		const parsed = parseToObject(JSON.parse(raw as string));
		const versionCode = Math.floor(numberField(parsed, "version_code"));
		const sha256 = stringField(parsed, "sha256").trim().toLowerCase();
		const filePath = stringField(parsed, "file_path").trim();
		const fileSize = Math.floor(numberField(parsed, "file_size"));
		if (versionCode <= 0 || filePath == "") return null;
		return {
			version_code: versionCode,
			sha256,
			file_path: filePath,
			file_size: fileSize
		};
	} catch (_) {
		return null;
	}
}

function writeCachedApkRecord(record: CachedApkRecord): void {
	try {
		uni.setStorageSync(STORAGE_KEY_CACHED_APK, JSON.stringify(record));
	} catch (_) {
		// Ignore storage failure
	}
}

function clearCachedApkRecord(): void {
	try {
		uni.removeStorageSync(STORAGE_KEY_CACHED_APK);
	} catch (_) {
		// Ignore storage failure
	}
}

function readForceGateRecord(): AppUpdateInfo | null {
	try {
		const raw = uni.getStorageSync(STORAGE_KEY_FORCE_GATE);
		if (raw == null || typeof raw != "string" || (raw as string).trim() == "") return null;
		const parsedRaw = JSON.parse(raw as string);
		if (parsedRaw == null || typeof parsedRaw != "object" || Array.isArray(parsedRaw)) {
			return null;
		}
		const baseUrl = config.baseUrl.replace(/\/+$/, "");
		const parsed = normalizeAppUpdateInfo(parsedRaw, baseUrl);
		if (!parsed.has_update || parsed.update_mode != "force" || parsed.latest_version_code <= 0) {
			return null;
		}
		return parsed;
	} catch (_) {
		return null;
	}
}

function writeForceGateRecord(info: AppUpdateInfo): void {
	try {
		uni.setStorageSync(STORAGE_KEY_FORCE_GATE, JSON.stringify(info));
	} catch (_) {
		// Ignore storage failure
	}
}

function clearForceGateRecord(): void {
	try {
		uni.removeStorageSync(STORAGE_KEY_FORCE_GATE);
	} catch (_) {
		// Ignore storage failure
	}
}

export function restorePersistedForceUpdate(): boolean {
	const local = getLocalAppVersion();
	if (local.platform != "android") return false;
	const cachedForce = readForceGateRecord();
	if (cachedForce == null) return false;
	if (cachedForce.latest_version_code <= local.versionCode) {
		clearForceGateRecord();
		return false;
	}
	updateState.hasUpdate = true;
	updateState.isForce = true;
	updateState.info = cachedForce;
	updateState.error = "";
	if (updateState.stage == "idle" || updateState.stage == "checking") {
		updateState.stage = "prompt";
	}
	openUpdateDialog();
	return true;
}

function removeLocalFileQuietly(filePath: string): void {
	if (filePath.trim() == "") return;
	// #ifdef APP-ANDROID
	try {
		const fs = uni.getFileSystemManager();
		fs.unlink({
			filePath,
			success: () => {},
			fail: () => {}
		});
	} catch (_) {
		// Ignore cleanup errors
	}
	// #endif
}

function removeLocalFileSync(filePath: string): void {
	if (filePath.trim() == "") return;
	// #ifdef APP-ANDROID
	try {
		const fs = uni.getFileSystemManager();
		fs.unlinkSync(filePath);
	} catch (_) {
		// Ignore cleanup errors when stale file does not exist
	}
	// #endif
}

export function cleanupStaleCachedApk(): void {
	// #ifdef APP-ANDROID
	const cached = readCachedApkRecord();
	if (cached == null) return;
	const local = getLocalAppVersion();
	if (cached.version_code <= local.versionCode) {
		removeLocalFileQuietly(cached.file_path);
		clearCachedApkRecord();
	}
	// #endif
}

export function isDigestAndSizeValid(
	actualDigest: string,
	actualSize: number,
	expectedSha256: string,
	expectedSize: number
): boolean {
	const expectedHash = expectedSha256.trim().toLowerCase();
	const actualHash = actualDigest.trim().toLowerCase();
	if (!isValidSha256(expectedHash) || actualHash != expectedHash) {
		return false;
	}
	if (expectedSize > 0 && actualSize != expectedSize) {
		return false;
	}
	return true;
}

type ApkVerifyResult = {
	ok: boolean;
	reason: string;
};

async function verifyLocalApk(
	filePath: string,
	expectedSha256: string,
	expectedSize: number
): Promise<ApkVerifyResult> {
	// #ifdef APP-ANDROID
	if (filePath.trim() == "") {
		return { ok: false, reason: "文件路径为空" };
	}
	try {
		const res = await computeLocalFileSha256(filePath);
		if (!res.ok) {
			console.error("[update] verifyLocalApk read/hash failed:", res.reason, filePath);
			return { ok: false, reason: res.reason != "" ? res.reason : "读取安装包摘要失败" };
		}
		if (!isDigestAndSizeValid(res.digest, res.size, expectedSha256, expectedSize)) {
			const expectedHash = expectedSha256.trim().toLowerCase();
			const actualHash = res.digest.trim().toLowerCase();
			const reason =
				expectedSize > 0 && res.size != expectedSize
					? `文件大小不一致（实际 ${res.size}B / 期望 ${expectedSize}B）`
					: "SHA-256 摘要不匹配";
			console.error(
				`[update] verifyLocalApk mismatch: ${reason}, actual=${actualHash.slice(0, 12)}, expected=${expectedHash.slice(0, 12)}`
			);
			return { ok: false, reason };
		}
		return { ok: true, reason: "" };
	} catch (err) {
		console.error("[update] verifyLocalApk exception:", err);
		return { ok: false, reason: "本地校验异常" };
	}
	// #endif
	// #ifndef APP-ANDROID
	return { ok: false, reason: "仅支持 Android 端校验" };
	// #endif
}

function buildApkDownloadPath(versionCode: number): string {
	// #ifdef APP-ANDROID
	if (versionCode <= 0) return "";
	try {
		const rawCache = (uni.env.CACHE_PATH ?? "").trim().replace(/\/+$/, "");
		if (rawCache == "") return "";
		return `${rawCache}/wms-update-v${versionCode}.apk`;
	} catch (_) {
		return "";
	}
	// #endif
	// #ifndef APP-ANDROID
	return "";
	// #endif
}

function installLocalApk(filePath: string): Promise<string> {
	// #ifdef APP-ANDROID
	if (!canRequestPackageInstalls()) {
		blockedByInstallPermission = true;
		updateState.needsInstallPermission = true;
		return Promise.resolve(
			"尚未开启「安装未知应用」权限。请点击下方「前往授权安装权限」开启后返回本页（将自动继续安装），或再次点击「继续安装」（已下载安装包将直接复用）。"
		);
	}
	blockedByInstallPermission = false;
	awaitingInstallPermissionGrant = false;
	updateState.needsInstallPermission = false;
	return new Promise<string>((resolve) => {
		try {
			uni.installApk({
				filePath,
				success: () => resolve(""),
				fail: (err) => {
					updateState.needsInstallPermission = true;
					const msg = (err.errMsg ?? "").trim();
					if (msg != "") {
						resolve(
							`调起安装器失败（${msg}）。请在系统设置中允许「双喜 WMS」安装未知来源应用后，再次点击「继续安装」（已下载安装包将直接复用），或改用浏览器下载安装。`
						);
					} else {
						resolve(
							"调起系统安装器失败。请在系统设置中允许「双喜 WMS」安装未知来源应用后，再次点击「继续安装」（已下载安装包将直接复用），或点击下方用浏览器下载安装。"
						);
					}
				}
			});
		} catch (_) {
			resolve("当前设备环境不支持应用内安装，请点击下方用浏览器下载安装。");
		}
	});
	// #endif
	// #ifndef APP-ANDROID
	return Promise.resolve("仅支持 Android 设备安装 APK");
	// #endif
}

export function openInstallPermissionSettings(): boolean {
	const opened = openUnknownSourcesSettings();
	if (opened) {
		awaitingInstallPermissionGrant = true;
	} else {
		uni.showToast({ title: "请在系统设置中手动允许「安装未知应用」", icon: "none" });
	}
	return opened;
}

export function handleInstallPermissionReturn(): boolean {
	// #ifdef APP-ANDROID
	if (!updateState.needsInstallPermission && !awaitingInstallPermissionGrant) {
		return false;
	}
	if (
		updateState.stage == "downloading" ||
		updateState.stage == "verifying" ||
		updateState.stage == "installing"
	) {
		return false;
	}
	const shouldAutoResume = awaitingInstallPermissionGrant;
	awaitingInstallPermissionGrant = false;
	if (!canRequestPackageInstalls()) {
		return false;
	}
	if (!blockedByInstallPermission && !shouldAutoResume) {
		return false;
	}
	blockedByInstallPermission = false;
	updateState.needsInstallPermission = false;
	updateState.error = "";
	updateState.stage = "prompt";
	if (shouldAutoResume && updateState.hasUpdate && updateState.info != null) {
		startApkDownloadAndInstall();
		return true;
	}
	return false;
	// #endif
	// #ifndef APP-ANDROID
	return false;
	// #endif
}

export function openUpdateDialog(): void {
	if (updateState.info == null || !updateState.hasUpdate) return;
	if (updateState.dialogOpen) return;
	if (updateState.stage == "idle" || updateState.stage == "checking") {
		updateState.stage = "prompt";
	}
	updateState.dialogOpen = true;
	const opened = uni.openDialogPage({
		url: UPDATE_DIALOG_ROUTE,
		fail: () => {
			updateState.dialogOpen = false;
			activeDialogPage = null;
		}
	});
	if (opened != null) {
		activeDialogPage = opened;
	}
}

export function ensureForceUpdateGuard(): void {
	if (updateState.isForce && updateState.hasUpdate && updateState.info != null && !updateState.dialogOpen) {
		openUpdateDialog();
	}
}

export function markUpdateDialogClosed(): void {
	updateState.dialogOpen = false;
	activeDialogPage = null;
	// 宿主页因未登录重定向/reLaunch 卸载而销毁强更弹窗时，自动在新栈顶页重新拉起强更弹窗
	if (updateState.isForce && updateState.hasUpdate && updateState.info != null) {
		setTimeout(() => {
			ensureForceUpdateGuard();
		}, 180);
	}
}

export function closeUpdateDialog(forceClose: boolean = false): boolean {
	if (updateState.isForce && !forceClose) return false;
	if (updateState.stage == "downloading" && !forceClose) return false;
	const target = activeDialogPage;
	updateState.dialogOpen = false;
	activeDialogPage = null;
	try {
		if (target != null) {
			uni.closeDialogPage({ dialogPage: target });
		} else {
			uni.closeDialogPage({});
		}
	} catch (_) {
		// Ignore close failure when already dismissed
	}
	return true;
}

export function dismissOptionalUpdate(): void {
	if (updateState.isForce) return;
	if (updateState.info != null && updateState.info.latest_version_code > 0) {
		writeDismissedRecord(updateState.info.latest_version_code, Date.now());
	}
	blockedByInstallPermission = false;
	awaitingInstallPermissionGrant = false;
	updateState.needsInstallPermission = false;
	updateState.error = "";
	updateState.stage = "idle";
	closeUpdateDialog(false);
}

export function cancelApkDownload(): void {
	if (updateState.isForce) return;
	// #ifdef APP-ANDROID
	activeDownloadSeq += 1;
	const task = activeDownloadTask;
	if (task != null) {
		activeDownloadTask = null;
		try {
			task.abort();
		} catch (_) {
			// Ignore abort failure
		}
	}
	// #endif
	updateState.progress = 0;
	updateState.downloadedBytes = 0;
	updateState.error = "";
	updateState.stage = "prompt";
}

export function openBrowserDownloadFallback(): void {
	const info = updateState.info;
	if (info == null || info.download_url == "") {
		uni.showToast({ title: "暂无可用的下载地址", icon: "none" });
		return;
	}
	if (!openWeb(info.download_url)) {
		uni.showToast({ title: "无法唤起系统浏览器，请检查系统设置", icon: "none" });
	}
}

export async function startApkDownloadAndInstall(): Promise<void> {
	const info = updateState.info;
	if (info == null || info.download_url == "" || !isValidSha256(info.sha256)) {
		updateState.error = "版本校验信息无效，请重新检查更新";
		updateState.stage = "failed";
		return;
	}
	if (updateState.stage == "downloading" || updateState.stage == "verifying" || updateState.stage == "installing") {
		return;
	}

	blockedByInstallPermission = false;
	awaitingInstallPermissionGrant = false;
	updateState.error = "";
	updateState.needsInstallPermission = false;

	// 1. Reuse already downloaded & verified APK cache for the same version_code; remove superseded cache
	const cached = readCachedApkRecord();
	if (
		cached != null &&
		cached.version_code == info.latest_version_code &&
		cached.sha256 == info.sha256
	) {
		updateState.stage = "verifying";
		const cachedCheck = await verifyLocalApk(cached.file_path, info.sha256, info.file_size);
		if (cachedCheck.ok) {
			updateState.progress = 100;
			updateState.stage = "installing";
			const installErr = await installLocalApk(cached.file_path);
			if (installErr != "") {
				updateState.error = installErr;
				updateState.stage = "failed";
			} else {
				updateState.stage = "prompt";
			}
			return;
		}
		removeLocalFileSync(cached.file_path);
		clearCachedApkRecord();
	} else if (cached != null) {
		removeLocalFileSync(cached.file_path);
		clearCachedApkRecord();
	}

	// 2. Download APK from dedicated backend streaming endpoint to a stable .apk path
	// #ifdef APP-ANDROID
	activeDownloadSeq += 1;
	const downloadSeq = activeDownloadSeq;
	updateState.stage = "downloading";
	updateState.progress = 0;
	updateState.downloadedBytes = 0;
	updateState.totalBytes = info.file_size;

	const targetFilePath = buildApkDownloadPath(info.latest_version_code);
	if (targetFilePath != "") {
		// Synchronously remove any stale file before download starts so unlink cannot race with downloadFile
		removeLocalFileSync(targetFilePath);
	}

	const downloadResult = await new Promise<string>((resolve) => {
		let settled = false;
		let currentTask: DownloadTask | null = null;
		const finish = (path: string) => {
			if (settled) return;
			settled = true;
			if (currentTask != null && activeDownloadTask == currentTask) {
				activeDownloadTask = null;
			}
			resolve(path);
		};

		const downloadOpts: DownloadFileOptions = {
			url: info.download_url,
			timeout: 600000,
			success: (res) => {
				const resolvedPath = (res.tempFilePath ?? "").trim() != "" ? res.tempFilePath : targetFilePath;
				if (res.statusCode == 200 && resolvedPath != "") {
					finish(resolvedPath);
				} else {
					if (resolvedPath != "") {
						removeLocalFileQuietly(resolvedPath);
					}
					finish("");
				}
			},
			fail: () => finish("")
		};
		if (targetFilePath != "") {
			downloadOpts.filePath = targetFilePath;
		}
		const task = uni.downloadFile(downloadOpts);
		currentTask = task;
		activeDownloadTask = task;
		let lastPct = -1;
		let lastProgressAt = 0;
		task.onProgressUpdate((evt) => {
			if (downloadSeq != activeDownloadSeq || updateState.stage != "downloading") return;
			const nowMs = Date.now();
			const pct = evt.progress;
			if (pct == lastPct && pct < 100 && nowMs - lastProgressAt < 100) return;
			lastPct = pct;
			lastProgressAt = nowMs;
			if (pct >= 0 && pct <= 100) {
				updateState.progress = pct;
			}
			if (evt.totalBytesWritten >= 0) {
				updateState.downloadedBytes = evt.totalBytesWritten;
			}
			if (evt.totalBytesExpectedToWrite > 0) {
				updateState.totalBytes = evt.totalBytesExpectedToWrite;
			}
		});
	});

	// If superseded by a newer download or cancelled, ignore stale completion without clobbering newer state/file
	if (downloadSeq != activeDownloadSeq) {
		if (downloadResult != "" && downloadResult != targetFilePath) {
			removeLocalFileQuietly(downloadResult);
		}
		return;
	}
	if (updateState.stage != "downloading") {
		if (downloadResult != "") removeLocalFileQuietly(downloadResult);
		return;
	}

	if (downloadResult == "") {
		updateState.error = "安装包下载失败，请检查网络与剩余存储空间后重试，或点击下方用浏览器下载。";
		updateState.stage = "failed";
		return;
	}

	// 3. Mandatory SHA-256 + file size verification before invoking system installer
	updateState.stage = "verifying";
	updateState.progress = 100;
	const verifyRes = await verifyLocalApk(downloadResult, info.sha256, info.file_size);
	if (downloadSeq != activeDownloadSeq) {
		return;
	}
	if (!verifyRes.ok) {
		removeLocalFileQuietly(downloadResult);
		clearCachedApkRecord();
		const detail = verifyRes.reason != "" ? `（${verifyRes.reason}）` : "";
		updateState.error = `安装包完整性校验（SHA-256）未通过${detail}，已自动删除异常文件。请重试或使用浏览器下载。`;
		updateState.stage = "failed";
		return;
	}

	writeCachedApkRecord({
		version_code: info.latest_version_code,
		sha256: info.sha256,
		file_path: downloadResult,
		file_size: info.file_size
	});

	// 4. Invoke Android system installer
	updateState.stage = "installing";
	const installErr = await installLocalApk(downloadResult);
	if (installErr != "") {
		updateState.error = installErr;
		updateState.stage = "failed";
		return;
	}
	updateState.stage = "prompt";
	// #endif
	// #ifndef APP-ANDROID
	openBrowserDownloadFallback();
	// #endif
}

function requestCheckEndpoint(versionCode: number, versionName: string): Promise<AppUpdateInfo> {
	const baseUrl = config.baseUrl.replace(/\/+$/, "");
	return new Promise<AppUpdateInfo>((resolve, reject) => {
		uni.request({
			url: `${baseUrl}/app/version/check`,
			method: "GET",
			timeout: 8000,
			data: {
				platform: "android",
				version_code: versionCode,
				version_name: versionName,
				app_id: appId
			},
			success: (res) => {
				if (res.statusCode != 200 || res.data == null || typeof res.data != "object" || Array.isArray(res.data)) {
					reject(new Error("版本检测响应异常"));
					return;
				}
				const envelope = parseToObject(res.data);
				const respCode = numberField(envelope, "code");
				if (respCode != 200) {
					const msg = stringField(envelope, "msg").trim();
					reject(new Error(msg != "" ? msg : "版本检测失败"));
					return;
				}
				const dataRaw = envelope["data"];
				if (dataRaw == null || typeof dataRaw != "object" || Array.isArray(dataRaw)) {
					reject(new Error("版本信息为空"));
					return;
				}
				resolve(normalizeAppUpdateInfo(dataRaw, baseUrl));
			},
			fail: () => reject(new Error("网络异常，检查更新失败"))
		});
	});
}

export async function checkForAppUpdate(manual: boolean = false): Promise<AppUpdateInfo | null> {
	const local = getLocalAppVersion();
	if (local.platform != "android") {
		if (manual) {
			uni.showToast({ title: "当前为 Web 端，已自动保持最新版本", icon: "none" });
		}
		return null;
	}

	// Keep force-update modal alive whenever user returns to foreground
	if (!manual && updateState.isForce && updateState.hasUpdate && updateState.info != null) {
		if (!updateState.dialogOpen) {
			openUpdateDialog();
		}
		return updateState.info;
	}

	if (updateState.stage == "downloading" || updateState.stage == "verifying" || updateState.stage == "installing") {
		if (manual && !updateState.dialogOpen) {
			openUpdateDialog();
		}
		return updateState.info;
	}

	if (updateState.checking) return updateState.info;

	const now = Date.now();
	if (!manual && lastAutoCheckAt > 0 && now - lastAutoCheckAt < UPDATE_CHECK_THROTTLE_MS) {
		return updateState.info;
	}
	if (!manual && lastAutoCheckFailedAt > 0 && now - lastAutoCheckFailedAt < UPDATE_CHECK_FAILURE_BACKOFF_MS) {
		return updateState.info;
	}

	updateState.checking = true;

	try {
		const info = await requestCheckEndpoint(local.versionCode, local.versionName);
		if (!manual) {
			lastAutoCheckAt = Date.now();
			lastAutoCheckFailedAt = 0;
		}
		const newer = info.has_update && info.latest_version_code > local.versionCode;
		if (!newer) {
			clearForceGateRecord();
			blockedByInstallPermission = false;
			awaitingInstallPermissionGrant = false;
			updateState.hasUpdate = false;
			updateState.isForce = false;
			updateState.needsInstallPermission = false;
			updateState.info = info;
			updateState.error = "";
			if (updateState.dialogOpen) {
				closeUpdateDialog(true);
			}
			if (manual) {
				uni.showToast({ title: "当前已是最新版本", icon: "none" });
			}
			return info;
		}

		updateState.hasUpdate = true;
		updateState.isForce = info.update_mode == "force";
		updateState.info = info;
		updateState.error = "";
		updateState.stage = "prompt";
		if (updateState.isForce) {
			writeForceGateRecord(info);
		} else {
			clearForceGateRecord();
		}

		const suppressed = !manual && !updateState.isForce && shouldSuppressOptionalPrompt(info.latest_version_code, now);
		if (!suppressed) {
			openUpdateDialog();
		}
		return info;
	} catch (err) {
		if (!manual) {
			lastAutoCheckFailedAt = Date.now();
		}
		// 弱网/断网冷启动时恢复本地持久化的强更门禁，防止离线绕过强制更新
		if (restorePersistedForceUpdate()) {
			return updateState.info;
		}
		if (manual) {
			const message = err instanceof Error && err.message != "" ? err.message : "检查更新失败，请稍后重试";
			uni.showToast({ title: message, icon: "none" });
		}
		return null;
	} finally {
		updateState.checking = false;
	}
}
