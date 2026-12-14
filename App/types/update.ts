export type LocalAppVersion = {
	versionName: string;
	versionCode: number;
	platform: string;
};

export type AppUpdateInfo = {
	has_update: boolean;
	update_mode: string;
	latest_version_name: string;
	latest_version_code: number;
	min_supported_version_code: number;
	title: string;
	release_notes: string;
	download_url: string;
	file_size: number;
	sha256: string;
	published_at: number;
};

export type UpdateStateSnapshot = {
	stage: string;
	checking: boolean;
	dialogOpen: boolean;
	hasUpdate: boolean;
	isForce: boolean;
	needsInstallPermission: boolean;
	progress: number;
	downloadedBytes: number;
	totalBytes: number;
	error: string;
	info: AppUpdateInfo | null;
};

export type DismissedUpdateRecord = {
	version_code: number;
	dismissed_at: number;
};

export type CachedApkRecord = {
	version_code: number;
	sha256: string;
	file_path: string;
	file_size: number;
};
