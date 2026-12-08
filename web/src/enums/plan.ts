import type { PlanStatus, PlanType } from "@/api/plan/types.ts";

export const PLAN_TYPE_OPTIONS: { label: string; value: PlanType }[] = [
  { label: "采购计划", value: "采购计划" },
  { label: "生产计划", value: "生产计划" },
];

export const PLAN_STATUS_OPTIONS: {
  label: string;
  value: PlanStatus;
  tagType: "warning" | "success";
}[] = [
  { label: "执行中", value: "执行中", tagType: "warning" },
  { label: "已完成", value: "已完成", tagType: "success" },
];

export const getPlanStatusTagType = (status: string): "warning" | "success" | "info" => {
  const matched = PLAN_STATUS_OPTIONS.find((item) => item.value === status);
  return matched ? matched.tagType : "info";
};
