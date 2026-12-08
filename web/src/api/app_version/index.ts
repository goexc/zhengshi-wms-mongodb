import request from "@/utils/request.ts";
import { baseResponse } from "@/api/types.ts";
import type { AxiosProgressEvent } from "axios";
import type {
  AppVersionPageRequest,
  AppVersionPageResponse,
  AppVersionSaveRequest,
  AppVersionSaveResponse,
  AppVersionStatusRequest,
  AppVersionUploadResponse,
} from "@/api/app_version/types.ts";

enum API {
  APP_VERSION_URL = "/app/version",
  APP_VERSION_STATUS_URL = "/app/version/status",
  APP_VERSION_UPLOAD_URL = "/app/version/upload",
}

export const reqAppVersions = (params: AppVersionPageRequest) =>
  request.get<unknown, AppVersionPageResponse>(API.APP_VERSION_URL, { params });

export const reqSaveAppVersion = (data: AppVersionSaveRequest) =>
  data.id.trim().length === 0
    ? request.post<unknown, AppVersionSaveResponse>(API.APP_VERSION_URL, data)
    : request.put<unknown, AppVersionSaveResponse>(API.APP_VERSION_URL, data);

export const reqChangeAppVersionStatus = (data: AppVersionStatusRequest) =>
  request.patch<unknown, baseResponse>(API.APP_VERSION_STATUS_URL, data);

export const reqRemoveAppVersion = (id: string) =>
  request.delete<unknown, baseResponse>(API.APP_VERSION_URL, { params: { id } });

export const reqUploadAppApk = (
  file: File,
  onProgress?: (percent: number) => void,
  platform: string = "android",
) => {
  const formData = new FormData();
  formData.append("file", file);
  return request.post<unknown, AppVersionUploadResponse>(
    API.APP_VERSION_UPLOAD_URL,
    formData,
    {
      params: { platform },
      timeout: 300000,
      headers: { "Content-Type": "multipart/form-data" },
      onUploadProgress: (evt: AxiosProgressEvent) => {
        if (!onProgress || !evt.total || evt.total <= 0) return;
        const pct = Math.min(99, Math.round((evt.loaded * 100) / evt.total));
        onProgress(pct);
      },
    },
  );
};
