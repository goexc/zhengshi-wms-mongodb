import request from "@/utils/request.ts";
import { baseResponse } from "@/api/types.ts";
import type {
  PlanAddRequest,
  PlanStatusRequest,
  PlanUpdateRequest,
  PlansRequest,
  PlansResponse,
} from "@/api/plan/types.ts";

enum API {
  PLAN_URL = "/plan",
  PLAN_STATUS_URL = "/plan/status",
}

export const reqPlans = (params: PlansRequest) =>
  request.get<unknown, PlansResponse>(API.PLAN_URL, { params });

export const reqAddPlan = (data: PlanAddRequest) =>
  request.post<unknown, baseResponse>(API.PLAN_URL, data);

export const reqUpdatePlan = (data: PlanUpdateRequest) =>
  request.put<unknown, baseResponse>(API.PLAN_URL, data);

export const reqChangePlanStatus = (data: PlanStatusRequest) =>
  request.patch<unknown, baseResponse>(API.PLAN_STATUS_URL, data);

export const reqRemovePlan = (id: string) =>
  request.delete<unknown, baseResponse>(API.PLAN_URL, { data: { id } });
