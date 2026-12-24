import type {
  OperatingEntityOption,
  OperatingEntityStatus,
  OperatingEntityTaxpayerType,
} from "@/api/operating_entity/types.ts";

export const OPERATING_ENTITY_STATUS_OPTIONS: Array<{
  label: string;
  value: OperatingEntityStatus;
}> = [
  { label: "启用", value: "active" },
  { label: "停用", value: "disabled" },
];

export const OPERATING_ENTITY_TAXPAYER_OPTIONS: Array<{
  label: string;
  value: Exclude<OperatingEntityTaxpayerType, "">;
}> = [
  { label: "一般纳税人", value: "general_taxpayer" },
  { label: "小规模纳税人", value: "small_scale" },
  { label: "个体工商户", value: "individual" },
  { label: "其他", value: "other" },
];

export const getOperatingEntityStatusTagType = (status?: string) =>
  status === "disabled" ? "info" : "success";

export const getTaxpayerTypeLabel = (type?: string) => {
  const matched = OPERATING_ENTITY_TAXPAYER_OPTIONS.find(
    (item) => item.value === type,
  );
  return matched ? matched.label : "";
};

export const formatOperatingEntityDisplay = (
  name?: string,
  shortName?: string,
) => {
  const s = (shortName || "").trim();
  if (s) return s;
  return (name || "").trim();
};

export const formatOperatingEntityOptionLabel = (
  opt: Pick<OperatingEntityOption, "name" | "short_name" | "is_default" | "status">,
) => {
  const base = formatOperatingEntityDisplay(opt.name, opt.short_name);
  const tags: string[] = [];
  if (opt.is_default) tags.push("默认");
  if (opt.status === "disabled") tags.push("已停用");
  return tags.length > 0 ? `${base}（${tags.join("/")}）` : base;
};
