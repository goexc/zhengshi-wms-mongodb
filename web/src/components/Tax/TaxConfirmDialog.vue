<script setup lang="ts">
import { computed, ref } from "vue";
import {
  type PartnerDefaultTaxMode,
  partnerTaxModeShortLabel,
  partnerTaxModeTagType,
} from "@/enums/tax.ts";
import type { TaxConfirmResult, TaxConfirmSummary } from "./taxConfirm.ts";

defineOptions({ name: "TaxConfirmDialog" });

const visible = ref(false);
const summary = ref<TaxConfirmSummary | null>(null);
const saveChoice = ref<"" | PartnerDefaultTaxMode>("");

let pendingResolve: ((res: TaxConfirmResult) => void) | null = null;

const partnerRoleLabel = computed(() =>
  summary.value?.partnerKind === "supplier" ? "供应商" : "客户",
);

const isUnsetPartner = computed(
  () => summary.value?.partnerDefaultTaxMode === "tax_unset",
);

const showQuickSaveOptions = computed(
  () => Boolean(summary.value?.canSavePartnerDefault && isUnsetPartner.value),
);

const alertTitle = computed(() => {
  if (!summary.value) return "";
  if (isUnsetPartner.value) {
    return `${partnerRoleLabel.value}「${summary.value.partnerName}」尚未设置默认计税方式，请再次确认本单含税/未税口径后再提交。`;
  }
  return `${partnerRoleLabel.value}「${summary.value.partnerName}」为「混合（按单确认）」往来单位，请再次核对本单含税/未税金额后再提交。`;
});

const open = (payload: TaxConfirmSummary): Promise<TaxConfirmResult> => {
  if (pendingResolve) {
    pendingResolve({ confirmed: false });
    pendingResolve = null;
  }
  summary.value = payload;
  saveChoice.value = "";
  visible.value = true;
  return new Promise<TaxConfirmResult>((resolve) => {
    pendingResolve = resolve;
  });
};

const finish = (confirmed: boolean) => {
  visible.value = false;
  const resolve = pendingResolve;
  pendingResolve = null;
  if (resolve) {
    resolve({
      confirmed,
      savePartnerDefaultMode:
        confirmed && showQuickSaveOptions.value && saveChoice.value
          ? saveChoice.value
          : undefined,
    });
  }
};

const handleClosed = () => {
  if (pendingResolve) {
    const resolve = pendingResolve;
    pendingResolve = null;
    resolve({ confirmed: false });
  }
};

defineExpose({ open });
</script>

<template>
  <el-dialog
    v-model="visible"
    title="含税 / 未税二次确认"
    width="540px"
    append-to-body
    draggable
    :close-on-click-modal="false"
    @closed="handleClosed"
  >
    <div v-if="summary" class="tax-confirm-body">
      <el-alert
        type="warning"
        :closable="false"
        show-icon
        :title="alertTitle"
        class="mb-3"
      />

      <div class="tax-summary-card">
        <div class="summary-row">
          <span class="summary-label">{{ partnerRoleLabel }}</span>
          <span class="summary-value">
            <b>{{ summary.partnerName }}</b>
            <el-tag
              :type="partnerTaxModeTagType(summary.partnerDefaultTaxMode)"
              :effect="isUnsetPartner ? 'dark' : 'light'"
              size="small"
              class="ml-2"
            >
              {{ partnerTaxModeShortLabel(summary.partnerDefaultTaxMode) }}
            </el-tag>
          </span>
        </div>
        <div class="summary-row">
          <span class="summary-label">含税行（入开票池）</span>
          <span class="summary-value zs-num">
            <b>{{ summary.includedLineCount }}</b> 行 ·
            <b class="amount-included">¥ {{ summary.includedAmount.toFixed(3) }}</b>
          </span>
        </div>
        <div class="summary-row">
          <span class="summary-label">未税行（不入开票池）</span>
          <span class="summary-value zs-num">
            <b>{{ summary.excludedLineCount }}</b> 行 ·
            <b class="amount-excluded">¥ {{ summary.excludedAmount.toFixed(3) }}</b>
          </span>
        </div>
      </div>

      <el-alert
        v-if="summary.extraWarning"
        type="info"
        :closable="false"
        show-icon
        :title="summary.extraWarning"
        class="mt-3"
      />

      <div v-if="showQuickSaveOptions" class="quick-save-box">
        <div class="quick-save-title">
          顺手补全该{{ partnerRoleLabel }}的默认计税方式（可选）：
        </div>
        <el-radio-group v-model="saveChoice" class="quick-save-radios">
          <el-radio value="">暂不修改档案（下次继续提醒）</el-radio>
          <el-radio value="tax_included">设为「默认含税（需开票）」</el-radio>
          <el-radio value="tax_excluded">设为「默认未税（不开票）」</el-radio>
          <el-radio value="tax_mixed">
            设为「混合（按单确认）」（后续每单必选，不再提示未配置）
          </el-radio>
        </el-radio-group>
      </div>
    </div>

    <template #footer>
      <el-button @click="finish(false)">返回检查</el-button>
      <el-button type="primary" @click="finish(true)">
        {{ summary?.confirmButtonText || "确认提交" }}
      </el-button>
    </template>
  </el-dialog>
</template>

<style scoped lang="scss">
.tax-confirm-body {
  display: flex;
  flex-direction: column;
}

.tax-summary-card {
  padding: 12px 14px;
  border-radius: 8px;
  background: var(--el-fill-color-light);
  border: 1px solid var(--el-border-color-lighter);
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.summary-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  font-size: 14px;
}

.summary-label {
  color: var(--el-text-color-secondary);
}

.summary-value {
  color: var(--el-text-color-primary);
}

.amount-included {
  color: var(--el-color-primary);
}

.amount-excluded {
  color: var(--el-text-color-regular);
}

.quick-save-box {
  margin-top: 14px;
  padding: 12px 14px;
  border-radius: 8px;
  background: var(--el-color-warning-light-9);
  border: 1px solid var(--el-color-warning-light-5);
}

.quick-save-title {
  font-size: 13px;
  font-weight: 600;
  color: var(--el-text-color-primary);
  margin-bottom: 8px;
}

.quick-save-radios {
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: 6px;
}
</style>
