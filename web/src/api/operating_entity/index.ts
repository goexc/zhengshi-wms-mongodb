import request from "@/utils/request.ts";
import type { baseResponse } from "@/api/types.ts";
import type {
  OperatingEntityDefaultRequest,
  OperatingEntityOption,
  OperatingEntityOptionsRequest,
  OperatingEntityOptionsResponse,
  OperatingEntityPageRequest,
  OperatingEntityPageResponse,
  OperatingEntityRemoveRequest,
  OperatingEntitySaveRequest,
  OperatingEntitySaveResponse,
  OperatingEntityStatusRequest,
} from "./types.ts";

enum API {
  OPERATING_ENTITY_URL = "/operating-entity",
  OPERATING_ENTITY_OPTIONS_URL = "/operating-entity/options",
  OPERATING_ENTITY_STATUS_URL = "/operating-entity/status",
  OPERATING_ENTITY_DEFAULT_URL = "/operating-entity/default",
}

const optionsCache = new Map<string, OperatingEntityOption[]>();

export const invalidateOperatingEntityOptionsCache = () => {
  optionsCache.clear();
};

export const reqOperatingEntities = (params: OperatingEntityPageRequest) =>
  request.get<any, OperatingEntityPageResponse>(API.OPERATING_ENTITY_URL, {
    params,
  });

export const reqOperatingEntityOptions = (
  params: OperatingEntityOptionsRequest = { status: "active" },
) =>
  request.get<any, OperatingEntityOptionsResponse>(
    API.OPERATING_ENTITY_OPTIONS_URL,
    { params },
  );

export const loadOperatingEntityOptionsCached = async (
  status: "active" | "disabled" | "all" = "active",
  forceRefresh = false,
): Promise<OperatingEntityOption[]> => {
  if (!forceRefresh && optionsCache.has(status)) {
    return optionsCache.get(status) || [];
  }
  const res = await reqOperatingEntityOptions({ status });
  if (res.code === 200) {
    const list = res.data ?? [];
    optionsCache.set(status, list);
    return list;
  }
  return [];
};

export const reqAddOrUpdateOperatingEntity = async (
  data: OperatingEntitySaveRequest,
) => {
  const res =
    !data.id || data.id.trim().length === 0
      ? await request.post<any, OperatingEntitySaveResponse>(
          API.OPERATING_ENTITY_URL,
          data,
        )
      : await request.put<any, OperatingEntitySaveResponse>(
          API.OPERATING_ENTITY_URL,
          data,
        );
  if (res.code === 200) {
    invalidateOperatingEntityOptionsCache();
  }
  return res;
};

export const reqChangeOperatingEntityStatus = async (
  data: OperatingEntityStatusRequest,
) => {
  const res = await request.patch<any, baseResponse>(
    API.OPERATING_ENTITY_STATUS_URL,
    data,
  );
  if (res.code === 200) {
    invalidateOperatingEntityOptionsCache();
  }
  return res;
};

export const reqSetDefaultOperatingEntity = async (
  data: OperatingEntityDefaultRequest,
) => {
  const res = await request.patch<any, baseResponse>(
    API.OPERATING_ENTITY_DEFAULT_URL,
    data,
  );
  if (res.code === 200) {
    invalidateOperatingEntityOptionsCache();
  }
  return res;
};

export const reqRemoveOperatingEntity = async (
  params: OperatingEntityRemoveRequest,
) => {
  const res = await request.delete<any, baseResponse>(
    API.OPERATING_ENTITY_URL,
    { params },
  );
  if (res.code === 200) {
    invalidateOperatingEntityOptionsCache();
  }
  return res;
};
