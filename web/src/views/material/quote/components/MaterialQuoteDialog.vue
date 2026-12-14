<script setup lang="ts">
import { computed, ref, watch } from "vue";
import dayjs from "dayjs";
import NP from "number-precision";
import { ElMessage, ElMessageBox } from "element-plus";
import {
  MaterialQuote,
  MaterialQuoteCostItem,
  MaterialQuoteSaveRequest,
  NewCustomerMaterialItem,
} from "@/api/material/types.ts";
import {
  reqExportMaterialQuote,
  reqMaterialQuoteInfo,
  reqPriceMaterialQuote,
  reqSaveMaterialQuote,
  reqSubmitMaterialQuote,
  reqVoidMaterialQuote,
} from "@/api/material";
import QuoteCostBreakdown from "./QuoteCostBreakdown.vue";
import QuoteSummaryBar from "./QuoteSummaryBar.vue";
import {
  MONEY_DECIMALS,
  MONEY_STEP,
  RATE_DECIMALS,
  buildNormalizedCostItems,
  computeTotalCost,
  costAmount,
  getSectionCostItems,
  initQuoteForm,
  quoteStatusLabel,
  roundDecimal,
  roundMoney,
  roundRateFraction,
  toQuoteForm,
} from "./quoteCalculator.ts";

const props = defineProps<{
  modelValue: boolean;
  delivery: NewCustomerMaterialItem | null;
}>();

const emit = defineEmits<{
  (event: "update:modelValue", value: boolean): void;
  (event: "changed"): void;
}>();

const visible = computed({
  get: () => props.modelValue,
  set: (value: boolean) => emit("update:modelValue", value),
});
const selectedDelivery = computed(() => props.delivery);

const quoteLoading = ref(false);
const currentQuote = ref<MaterialQuote | null>(null);
const quoteValidRange = ref<string[]>([]);
const quoteForm = ref<MaterialQuoteSaveRequest>(initQuoteForm());
let quoteLoadSeq = 0;

const loadQuote = async (row: NewCustomerMaterialItem) => {
  const seq = ++quoteLoadSeq;
  currentQuote.value = null;
  quoteValidRange.value = [];
  quoteForm.value = initQuoteForm();
  quoteForm.value.delivery_id = row.id;

  if (!row.latest_quote_id) return;

  quoteLoading.value = true;
  try {
    const res = await reqMaterialQuoteInfo({ id: row.latest_quote_id });
    if (seq !== quoteLoadSeq) return;
    if (res.code === 200) {
      currentQuote.value = res.data;
      quoteForm.value = toQuoteForm(res.data);
      if (res.data.valid_from > 0 && res.data.valid_to > 0) {
        quoteValidRange.value = [
          String(res.data.valid_from),
          String(res.data.valid_to),
        ];
      }
    } else if (res.code !== 401) {
      ElMessage.warning(res.msg);
    }
  } finally {
    if (seq === quoteLoadSeq) quoteLoading.value = false;
  }
};

watch(
  () => [props.modelValue, props.delivery?.id, props.delivery?.latest_quote_id],
  ([isVisible]) => {
    if (isVisible && props.delivery) {
      loadQuote(props.delivery);
    }
  },
  { immediate: true },
);

const totalCost = computed(() => computeTotalCost(quoteForm.value.cost_items));
const profitAmount = computed(() =>
  roundMoney(Number(quoteForm.value.profit_amount || 0)),
);
const quoteBaseWithoutTax = computed(() =>
  roundMoney(NP.plus(totalCost.value, profitAmount.value)),
);
const profitRate = computed(() =>
  quoteBaseWithoutTax.value > 0
    ? roundRateFraction(NP.divide(profitAmount.value, quoteBaseWithoutTax.value))
    : 0,
);
const simpleQuotePrice = computed({
  get: () =>
    roundMoney(
      Number(
        quoteForm.value.simple_price ||
          (quoteForm.value.quote_mode === "simple"
            ? quoteForm.value.final_price
            : 0) ||
          0,
      ),
    ),
  set: (value: number | undefined) => {
    quoteForm.value.simple_price = roundMoney(Number(value || 0));
  },
});
const quoteBaseAmount = computed(() =>
  quoteForm.value.quote_mode === "simple"
    ? simpleQuotePrice.value
    : quoteBaseWithoutTax.value,
);
const taxAmount = computed(() =>
  roundMoney(
    NP.times(quoteBaseAmount.value, Number(quoteForm.value.tax_rate || 0)),
  ),
);
const computedFinalPrice = computed(() =>
  roundMoney(NP.plus(quoteBaseAmount.value, taxAmount.value)),
);
const taxRatePercent = computed({
  get: () =>
    roundDecimal(
      NP.times(Number(quoteForm.value.tax_rate || 0), 100),
      RATE_DECIMALS,
    ),
  set: (value: number | undefined) => {
    quoteForm.value.tax_rate = roundRateFraction(
      NP.divide(Number(value || 0), 100),
    );
  },
});

const renumberCostSection = (code: string) => {
  getSectionCostItems(quoteForm.value.cost_items, code).forEach(
    (item, index) => {
      item.index = index + 1;
    },
  );
};

const addCostItem = (section: { code: string; name: string }) => {
  quoteForm.value.cost_items.push({
    index: getSectionCostItems(quoteForm.value.cost_items, section.code).length + 1,
    category_code: section.code,
    category_name: section.name,
    name: "",
    enabled: true,
    custom: true,
    amount: 0,
    remark: "",
  });
  renumberCostSection(section.code);
};

const removeCostItem = (item: MaterialQuoteCostItem) => {
  const categoryCode = item.category_code;
  quoteForm.value.cost_items = quoteForm.value.cost_items.filter(
    (one) => one !== item,
  );
  renumberCostSection(categoryCode);
};

const buildQuotePayload = (): MaterialQuoteSaveRequest | null => {
  if (!selectedDelivery.value) {
    ElMessage.warning("请选择需要报价的新增物料");
    return null;
  }
  if (quoteValidRange.value?.length === 2) {
    quoteForm.value.valid_from = Number(quoteValidRange.value[0]);
    quoteForm.value.valid_to = Number(quoteValidRange.value[1]);
  } else {
    quoteForm.value.valid_from = 0;
    quoteForm.value.valid_to = 0;
  }
  const payload: MaterialQuoteSaveRequest = {
    ...quoteForm.value,
    cost_items: buildNormalizedCostItems(quoteForm.value.cost_items),
  };
  if (payload.quote_mode === "simple") {
    const price = simpleQuotePrice.value;
    if (price <= 0) {
      ElMessage.warning("简单报价必须填写非税报价");
      return null;
    }
    payload.simple_price = price;
    payload.profit_amount = 0;
    payload.tax_rate = roundRateFraction(payload.tax_rate);
    payload.final_price = roundMoney(payload.final_price);
    payload.cost_items = [];
  }
  if (payload.quote_mode === "detailed") {
    payload.simple_price = 0;
    payload.profit_amount = roundMoney(payload.profit_amount);
    payload.tax_rate = roundRateFraction(payload.tax_rate);
    payload.final_price = roundMoney(payload.final_price);
    const hasEnabledCost = payload.cost_items.some(
      (item) => item.enabled && costAmount(item) > 0,
    );
    if (!hasEnabledCost && payload.final_price <= 0) {
      ElMessage.warning("详细报价需要启用成本项，或填写最终报价单价");
      return null;
    }
  }
  return payload;
};

const saveQuote = async (silent = false): Promise<MaterialQuote | null> => {
  if (quoteLoading.value) return null;
  const payload = buildQuotePayload();
  if (!payload) return null;
  quoteLoading.value = true;
  try {
    const res = await reqSaveMaterialQuote(payload);
    if (res.code === 200) {
      quoteForm.value = toQuoteForm(res.data);
      currentQuote.value = res.data;
      if (!silent) ElMessage.success(res.msg);
      emit("changed");
      return res.data;
    }
    ElMessage.error(res.msg);
    return null;
  } finally {
    quoteLoading.value = false;
  }
};

const submitQuote = async () => {
  const quote = await saveQuote(true);
  if (!quote) return;
  quoteLoading.value = true;
  try {
    const res = await reqSubmitMaterialQuote({ id: quote.id });
    if (res.code === 200) {
      currentQuote.value = res.data;
      quoteForm.value = toQuoteForm(res.data);
      ElMessage.success(res.msg);
      emit("changed");
    } else {
      ElMessage.error(res.msg);
    }
  } finally {
    quoteLoading.value = false;
  }
};

const exportQuote = async () => {
  if (quoteLoading.value) return;
  let quote = currentQuote.value;
  if (!quote?.id) {
    quote = await saveQuote(true);
  }
  if (!quote?.id) return;
  quoteLoading.value = true;
  try {
    const body = await reqExportMaterialQuote({ id: quote.id });
    const blob =
      body instanceof Blob
        ? body
        : new Blob([body as unknown as string | ArrayBuffer | Blob], {
            type: "text/csv;charset=utf-8",
          });
    if (blob.type.includes("application/json")) {
      const text = await blob.text();
      let errMsg = "导出报价失败";
      try {
        const result = JSON.parse(text);
        if (result?.msg) errMsg = result.msg;
      } catch {
        // ignore non-JSON payload
      }
      ElMessage.error(errMsg);
      return;
    }
    const url = window.URL.createObjectURL(blob);
    const link = document.createElement("a");
    link.href = url;
    link.download = `${quote.quote_no || "material-quote"}.csv`;
    link.click();
    window.setTimeout(() => window.URL.revokeObjectURL(url), 1000);
  } finally {
    quoteLoading.value = false;
  }
};

const priceQuote = async () => {
  if (quoteLoading.value) return;
  const quote = currentQuote.value;
  if (!quote?.id) {
    ElMessage.warning("请先保存并提交报价");
    return;
  }
  if (quote.status !== "quoted") {
    ElMessage.warning("只有已报价状态可以转最终定价");
    return;
  }
  const result = await ElMessageBox.prompt(
    "请输入客户最终确认单价",
    "转最终定价",
    {
      inputValue: String(
        quote.final_price ||
          quoteForm.value.final_price ||
          computedFinalPrice.value,
      ),
      inputPattern: /^(0|[1-9]\d*)(\.\d+)?$/,
      inputErrorMessage: "请输入有效金额",
      confirmButtonText: "确认定价",
      cancelButtonText: "取消",
    },
  ).catch((reason) => reason);
  if (!result?.value) return;
  const finalPrice = Number(result.value);
  if (finalPrice <= 0) {
    ElMessage.error("最终定价必须大于0");
    return;
  }
  quoteLoading.value = true;
  try {
    const res = await reqPriceMaterialQuote({
      id: quote.id,
      final_price: finalPrice,
      effective_at: dayjs().unix(),
      remark: quoteForm.value.remark,
    });
    if (res.code === 200) {
      currentQuote.value = res.data;
      quoteForm.value = toQuoteForm(res.data);
      ElMessage.success(res.msg);
      emit("changed");
    } else {
      ElMessage.error(res.msg);
    }
  } finally {
    quoteLoading.value = false;
  }
};

const voidQuote = async () => {
  if (quoteLoading.value) return;
  const quote = currentQuote.value;
  if (!quote?.id) return;
  const result = await ElMessageBox.confirm(
    `确认作废报价单 ${quote.quote_no}？`,
    "作废报价",
    {
      type: "warning",
      confirmButtonText: "作废",
      cancelButtonText: "取消",
    },
  ).catch((reason) => reason);
  if (result !== "confirm") return;
  quoteLoading.value = true;
  try {
    const res = await reqVoidMaterialQuote({ id: quote.id });
    if (res.code === 200) {
      ElMessage.success(res.msg);
      visible.value = false;
      emit("changed");
    } else {
      ElMessage.error(res.msg);
    }
  } finally {
    quoteLoading.value = false;
  }
};
</script>

<template>
  <el-dialog
    v-model="visible"
    width="92%"
    top="3vh"
    :close-on-click-modal="false"
    destroy-on-close
    class="quote-dialog"
  >
    <template #header>
      <div class="dialog-title">
        <span>客户新增物料报价</span>
        <el-tag
          v-if="currentQuote"
          :type="currentQuote.status === 'priced' ? 'success' : 'info'"
        >
          {{ quoteStatusLabel(currentQuote.status) }}
        </el-tag>
      </div>
    </template>

    <div v-if="selectedDelivery" class="quote-layout">
      <section class="quote-meta">
        <div>
          <span class="meta-label">客户</span>
          <strong>{{ selectedDelivery.customer_name }}</strong>
        </div>
        <div>
          <span class="meta-label">物料</span>
          <strong>{{ selectedDelivery.material_name }}</strong>
        </div>
        <div>
          <span class="meta-label">型号</span>
          <strong>{{ selectedDelivery.material_model }}</strong>
        </div>
        <div>
          <span class="meta-label">首次出库</span>
          <strong>{{ selectedDelivery.first_delivery_order_code }}</strong>
        </div>
      </section>

      <el-form
        :model="quoteForm"
        label-width="96px"
        size="default"
        class="quote-form"
      >
        <div class="quote-toolbar">
          <el-form-item label="报价方式">
            <el-radio-group v-model="quoteForm.quote_mode">
              <el-radio-button label="detailed">详细报价</el-radio-button>
              <el-radio-button label="simple">简单报价</el-radio-button>
            </el-radio-group>
          </el-form-item>
          <el-form-item label="币种">
            <el-input
              v-model.trim="quoteForm.currency"
              class="currency-input"
            />
          </el-form-item>
          <el-form-item label="有效期">
            <el-date-picker
              v-model="quoteValidRange"
              type="datetimerange"
              value-format="X"
              start-placeholder="开始"
              end-placeholder="结束"
              class="valid-range-picker"
            />
          </el-form-item>
        </div>

        <template v-if="quoteForm.quote_mode === 'simple'">
          <div class="simple-quote">
            <el-form-item label="非税报价" class="simple-price-item">
              <el-input-number
                v-model="simpleQuotePrice"
                :min="0"
                :precision="MONEY_DECIMALS"
                :step="MONEY_STEP"
                :controls="false"
                class="decimal-input"
              />
            </el-form-item>
          </div>
        </template>

        <QuoteCostBreakdown
          v-else
          :cost-items="quoteForm.cost_items"
          @add="addCostItem"
          @remove="removeCostItem"
        />

        <el-form-item label="备注" class="remark-item">
          <el-input
            v-model.trim="quoteForm.remark"
            type="textarea"
            :rows="2"
            placeholder="报价备注"
          />
        </el-form-item>

        <QuoteSummaryBar
          :quote-mode="quoteForm.quote_mode"
          :simple-quote-price="simpleQuotePrice"
          :total-cost="totalCost"
          :profit-rate="profitRate"
          :tax-amount="taxAmount"
          :computed-final-price="computedFinalPrice"
          v-model:profit-amount="quoteForm.profit_amount"
          v-model:tax-rate-percent="taxRatePercent"
          v-model:final-price="quoteForm.final_price"
        />
      </el-form>
    </div>

    <template #footer>
      <el-button @click="visible = false">关闭</el-button>
      <el-button
        v-if="currentQuote?.id && currentQuote.status !== 'priced'"
        plain
        type="danger"
        icon="Delete"
        @click="voidQuote"
        >作废</el-button
      >
      <el-button
        v-if="currentQuote?.id"
        plain
        icon="Download"
        @click="exportQuote"
        >导出</el-button
      >
      <el-button
        v-if="currentQuote?.status === 'quoted'"
        plain
        type="success"
        icon="Money"
        @click="priceQuote"
      >
        转最终定价
      </el-button>
      <el-button
        :loading="quoteLoading"
        plain
        type="primary"
        icon="DocumentChecked"
        @click="saveQuote(false)"
      >
        保存草稿
      </el-button>
      <el-button
        :loading="quoteLoading"
        type="primary"
        icon="Promotion"
        @click="submitQuote"
      >
        提交报价
      </el-button>
    </template>
  </el-dialog>
</template>

<style scoped lang="scss">
.dialog-title {
  display: flex;
  gap: 12px;
  align-items: center;
  font-weight: 600;
}

.quote-dialog {
  :deep(.el-dialog) {
    max-width: 1680px;
  }

  :deep(.el-dialog__body) {
    padding-top: 8px;
  }
}

.quote-layout {
  max-height: 76vh;
  padding-right: 4px;
  overflow: auto;

  :deep(.el-textarea__inner) {
    resize: vertical;
  }

  :deep(.el-input__wrapper),
  :deep(.el-textarea__inner) {
    box-sizing: border-box;
  }

  :deep(.el-form-item__label) {
    line-height: 32px;
  }
}

.quote-meta {
  display: grid;
  grid-template-columns: repeat(4, minmax(160px, 1fr));
  gap: 10px 12px;
  padding: 8px 0 10px;
  margin-bottom: 12px;
  border-bottom: 1px solid var(--el-border-color-light);

  div {
    min-width: 0;
  }

  strong {
    display: block;
    min-width: 0;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
}

.meta-label {
  display: block;
  margin-bottom: 4px;
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.quote-form {
  :deep(.el-form-item) {
    margin-bottom: 10px;
  }

  :deep(.el-input),
  :deep(.el-input-number),
  :deep(.el-select),
  :deep(.el-date-editor) {
    max-width: 100%;
  }
}

.quote-toolbar {
  display: grid;
  grid-template-columns: minmax(250px, 1fr) 180px minmax(360px, 1.4fr);
  gap: 8px 12px;
  align-items: start;

  :deep(.el-form-item__content) {
    min-width: 0;
  }

  :deep(.el-date-editor.el-input__wrapper) {
    width: 100%;
  }
}

.simple-quote {
  display: grid;
  grid-template-columns: minmax(260px, 360px);
  gap: 8px 12px;
  max-width: 760px;

  :deep(.el-form-item__content) {
    min-width: 0;
  }
}

.simple-price-item {
  max-width: 460px;
}

.currency-input {
  width: 96px;
}

.valid-range-picker {
  width: 100%;
}

.remark-item {
  margin-top: 12px;
}

.decimal-input {
  width: 100%;

  :deep(.el-input__inner) {
    text-align: right;
  }
}

@media (width <= 1200px) {
  .quote-toolbar {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}

@media (width <= 768px) {
  .quote-meta,
  .quote-toolbar,
  .simple-quote {
    grid-template-columns: 1fr;
  }
}
</style>
