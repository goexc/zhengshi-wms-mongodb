export type AppVersionStatus = "draft" | "published" | "disabled";

export interface AppVersionPageRequest {
  page: number;
  size: number;
  platform: string;
  status: string;
  keyword: string;
}

export interface AppVersionItem {
  id: string;
  app_id: string;
  platform: string;
  version_name: string;
  version_code: number;
  min_supported_version_code: number;
  force_update: boolean;
  title: string;
  release_notes: string;
  file_name: string;
  original_file_name: string;
  download_url: string;
  file_size: number;
  sha256: string;
  file_pruned: boolean;
  file_pruned_at: number;
  download_count: number;
  status: AppVersionStatus;
  status_label: string;
  published_at: number;
  creator_name: string;
  updater_name: string;
  created_at: number;
  updated_at: number;
}

export interface AppVersionPaginate {
  total: number;
  keep_latest_files: number;
  list: AppVersionItem[];
}

export interface AppVersionPageResponse {
  code: number;
  msg: string;
  data: AppVersionPaginate;
}

export interface AppVersionSaveRequest {
  id: string;
  platform: string;
  version_name: string;
  version_code: number;
  min_supported_version_code: number;
  force_update: boolean;
  title: string;
  release_notes: string;
  file_name: string;
  original_file_name: string;
}

export interface AppVersionSaveResponse {
  code: number;
  msg: string;
  data?: AppVersionItem;
}

export interface AppVersionStatusRequest {
  id: string;
  status: AppVersionStatus;
}

export interface AppVersionUploadData {
  file_name: string;
  original_file_name: string;
  file_size: number;
  sha256: string;
  parsed_package_name?: string;
  parsed_version_name?: string;
  parsed_version_code?: number;
}

export interface AppVersionUploadResponse {
  code: number;
  msg: string;
  data?: AppVersionUploadData;
}
