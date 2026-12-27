export type DocumentTaxMode = "tax_included" | "tax_excluded";

export type PartnerDefaultTaxMode =
  | "tax_unset"
  | "tax_included"
  | "tax_excluded"
  | "tax_mixed";

export type TaxTagType = "primary" | "success" | "info" | "warning" | "danger";

export interface PartnerTaxModeOption {
  value: PartnerDefaultTaxMode;
  label: string;
  shortLabel: string;
  description: string;
  tagType: TaxTagType;
}

export const PARTNER_DEFAULT_TAX_MODES: PartnerDefaultTaxMode[] = [
  "tax_unset",
  "tax_included",
  "tax_excluded",
  "tax_mixed",
];

export const PARTNER_TAX_MODE_OPTIONS: PartnerTaxModeOption[] = [
  {
    value: "tax_unset",
    label: "未设置",
    shortLabel: "未设置",
    description: "新建默认，财务录单/核价时需显性选择并二次确认",
    tagType: "warning",
  },
  {
    value: "tax_included",
    label: "默认含税（需开票）",
    shortLabel: "默认含税",
    description: "录单自动预选含税，可随时单张或逐行改未税",
    tagType: "primary",
  },
  {
    value: "tax_excluded",
    label: "默认未税（不开票）",
    shortLabel: "默认未税",
    description: "录单自动预选未税，可随时单张或逐行改含税",
    tagType: "info",
  },
  {
    value: "tax_mixed",
    label: "混合（按单确认）",
    shortLabel: "混合按单",
    description: "既有含税单又有未税单，每次录单均强制选择并核对",
    tagType: "success",
  },
];

export const normalizePartnerTaxMode = (mode?: string | null): PartnerDefaultTaxMode => {
  switch ((mode || "").trim()) {
    case "tax_included":
      return "tax_included";
    case "tax_excluded":
      return "tax_excluded";
    case "tax_mixed":
      return "tax_mixed";
    default:
      return "tax_unset";
  }
};

export const isExplicitDocumentTaxMode = (mode?: string | null): mode is DocumentTaxMode =>
  mode === "tax_included" || mode === "tax_excluded";

export const partnerRequiresExplicitTaxConfirm = (mode?: string | null): boolean => {
  const norm = normalizePartnerTaxMode(mode);
  return norm === "tax_unset" || norm === "tax_mixed";
};

export const partnerTaxModeOption = (mode?: string | null): PartnerTaxModeOption => {
  const norm = normalizePartnerTaxMode(mode);
  return (
    PARTNER_TAX_MODE_OPTIONS.find((item) => item.value === norm) ||
    PARTNER_TAX_MODE_OPTIONS[0]
  );
};

export const partnerTaxModeLabel = (mode?: string | null): string =>
  partnerTaxModeOption(mode).label;

export const partnerTaxModeShortLabel = (mode?: string | null): string =>
  partnerTaxModeOption(mode).shortLabel;

export const partnerTaxModeTagType = (mode?: string | null): TaxTagType =>
  partnerTaxModeOption(mode).tagType;

export const documentTaxModeLabel = (mode?: string | null): string => {
  if (mode === "tax_excluded") return "未税（不开票）";
  if (mode === "tax_included") return "含税（需开票）";
  return "待核价确认";
};

export const documentTaxModeShortLabel = (mode?: string | null): string => {
  if (mode === "tax_excluded") return "未税";
  if (mode === "tax_included") return "含税";
  return "待确认";
};
