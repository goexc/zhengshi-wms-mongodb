import type { AppVersionStatus } from "@/api/app_version/types.ts";

export interface AppVersionStatusOption {
  label: string;
  value: AppVersionStatus;
  tagType: "info" | "success" | "warning";
}

export interface AppVersionPlatformOption {
  label: string;
  value: "android" | "windows";
  tagType: "success" | "primary";
}

export const APP_VERSION_PLATFORM_OPTIONS: AppVersionPlatformOption[] = [
  { label: "Android", value: "android", tagType: "success" },
  { label: "Windows", value: "windows", tagType: "primary" },
];

export const getAppVersionPlatformLabel = (platform: string): string => {
  const matched = APP_VERSION_PLATFORM_OPTIONS.find(
    (item) => item.value === platform,
  );
  return matched ? matched.label : platform || "Android";
};

export const getAppVersionPlatformTagType = (
  platform: string,
): "success" | "primary" => {
  const matched = APP_VERSION_PLATFORM_OPTIONS.find(
    (item) => item.value === platform,
  );
  return matched ? matched.tagType : "success";
};

export const APP_VERSION_STATUS_OPTIONS: AppVersionStatusOption[] = [
  { label: "草稿", value: "draft", tagType: "info" },
  { label: "已发布", value: "published", tagType: "success" },
  { label: "已下架", value: "disabled", tagType: "warning" },
];

export const getAppVersionStatusTagType = (
  status: string,
): "info" | "success" | "warning" => {
  const matched = APP_VERSION_STATUS_OPTIONS.find(
    (item) => item.value === status,
  );
  return matched ? matched.tagType : "info";
};

export const formatApkFileSize = (bytes: number): string => {
  if (!Number.isFinite(bytes) || bytes <= 0) return "-";
  if (bytes < 1024 * 1024) {
    return `${(bytes / 1024).toFixed(1)} KB`;
  }
  return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
};

export const formatShortSha256 = (digest: string): string => {
  const trimmed = (digest || "").trim();
  if (trimmed.length <= 16) return trimmed || "-";
  return `${trimmed.slice(0, 8)}...${trimmed.slice(-8)}`;
};
