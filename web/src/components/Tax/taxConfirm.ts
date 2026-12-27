import { ElMessage } from "element-plus";
import { reqSetCustomerDefaultTaxMode } from "@/api/customer";
import { reqSetSupplierDefaultTaxMode } from "@/api/supplier";
import {
  type DocumentTaxMode,
  type PartnerDefaultTaxMode,
  partnerTaxModeShortLabel,
} from "@/enums/tax.ts";

export interface TaxConfirmSummary {
  partnerKind: "customer" | "supplier";
  partnerName: string;
  partnerDefaultTaxMode: PartnerDefaultTaxMode;
  headerTaxMode: DocumentTaxMode;
  includedLineCount: number;
  excludedLineCount: number;
  includedAmount: number;
  excludedAmount: number;
  canSavePartnerDefault: boolean;
  extraWarning?: string;
  confirmButtonText?: string;
}

export interface TaxConfirmResult {
  confirmed: boolean;
  savePartnerDefaultMode?: PartnerDefaultTaxMode;
}

export interface TaxConfirmDialogExpose {
  open: (summary: TaxConfirmSummary) => Promise<TaxConfirmResult>;
}

export const applyPartnerDefaultTaxMode = async (
  partnerKind: "customer" | "supplier",
  partnerId: string,
  partnerName: string,
  mode: PartnerDefaultTaxMode,
): Promise<boolean> => {
  if (!partnerId) return false;
  try {
    const res =
      partnerKind === "customer"
        ? await reqSetCustomerDefaultTaxMode({ id: partnerId, default_tax_mode: mode })
        : await reqSetSupplierDefaultTaxMode({ id: partnerId, default_tax_mode: mode });
    if (res.code === 200) {
      ElMessage.success(
        `已同步将${partnerKind === "customer" ? "客户" : "供应商"}「${partnerName}」默认计税方式设为「${partnerTaxModeShortLabel(mode)}」`,
      );
      return true;
    }
    ElMessage.warning(
      `单据已提交成功，但更新默认计税方式失败：${res.msg || "请稍后在往来单位档案中手动设置"}`,
    );
    return false;
  } catch {
    ElMessage.warning("单据已提交成功，但同步默认计税方式未完成，请稍后在往来单位档案中核对");
    return false;
  }
};
