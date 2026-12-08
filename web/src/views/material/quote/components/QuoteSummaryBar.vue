<script setup lang="ts">
import { computed } from "vue";
import {
  MONEY_DECIMALS,
  MONEY_STEP,
  RATE_DECIMALS,
  RATE_STEP,
  percentText,
  priceText,
} from "./quoteCalculator.ts";

const props = defineProps<{
  quoteMode: string;
  simpleQuotePrice: number;
  totalCost: number;
  profitRate: number;
  taxAmount: number;
  computedFinalPrice: number;
  profitAmount: number;
  taxRatePercent: number;
  finalPrice: number;
}>();

const emit = defineEmits<{
  (event: "update:profitAmount", value: number): void;
  (event: "update:taxRatePercent", value: number): void;
  (event: "update:finalPrice", value: number): void;
}>();

const profitAmountModel = computed({
  get: () => props.profitAmount,
  set: (value: number | undefined) => emit("update:profitAmount", Number(value || 0)),
});

const taxRatePercentModel = computed({
  get: () => props.taxRatePercent,
  set: (value: number | undefined) => emit("update:taxRatePercent", Number(value || 0)),
});

const finalPriceModel = computed({
  get: () => props.finalPrice,
  set: (value: number | undefined) => emit("update:finalPrice", Number(value || 0)),
});
</script>

<template>
  <section
    class="quote-summary"
    :class="{ 'is-simple': props.quoteMode === 'simple' }"
  >
    <template v-if="props.quoteMode === 'simple'">
      <div class="summary-panel summary-total">
        <span class="summary-title">非税报价</span>
        <strong class="summary-value">{{
          priceText(props.simpleQuotePrice)
        }}</strong>
      </div>
      <div class="summary-panel">
        <span class="summary-title">税率/税额</span>
        <div class="summary-row has-suffix">
          <span>税率</span>
          <el-input-number
            v-model="taxRatePercentModel"
            :min="0"
            :precision="RATE_DECIMALS"
            :step="RATE_STEP"
            :controls="false"
            class="decimal-input"
          />
          <span class="summary-suffix">%</span>
        </div>
        <div class="summary-row">
          <span>税额</span>
          <strong>{{ priceText(props.taxAmount) }}</strong>
        </div>
      </div>
      <div class="summary-panel summary-price summary-price-wide">
        <span class="summary-title">定价结果</span>
        <div class="summary-row">
          <span>测算单价</span>
          <strong>{{ priceText(props.computedFinalPrice) }}</strong>
        </div>
        <div class="summary-row final-price-row">
          <span>最终定价</span>
          <el-input-number
            v-model="finalPriceModel"
            :min="0"
            :precision="MONEY_DECIMALS"
            :step="MONEY_STEP"
            :controls="false"
            class="decimal-input"
          />
        </div>
      </div>
    </template>
    <template v-else>
      <div class="summary-panel summary-total">
        <span class="summary-title">成本合计</span>
        <strong class="summary-value">{{ priceText(props.totalCost) }}</strong>
      </div>
      <div class="summary-panel">
        <span class="summary-title">利润/利润率</span>
        <div class="summary-row">
          <span>利润</span>
          <el-input-number
            v-model="profitAmountModel"
            :min="0"
            :precision="MONEY_DECIMALS"
            :step="MONEY_STEP"
            :controls="false"
            class="decimal-input"
          />
        </div>
        <div class="summary-row">
          <span>利润率</span>
          <strong>{{ percentText(props.profitRate) }}%</strong>
        </div>
      </div>
      <div class="summary-panel">
        <span class="summary-title">税率/税额</span>
        <div class="summary-row has-suffix">
          <span>税率</span>
          <el-input-number
            v-model="taxRatePercentModel"
            :min="0"
            :precision="RATE_DECIMALS"
            :step="RATE_STEP"
            :controls="false"
            class="decimal-input"
          />
          <span class="summary-suffix">%</span>
        </div>
        <div class="summary-row">
          <span>税额</span>
          <strong>{{ priceText(props.taxAmount) }}</strong>
        </div>
      </div>
      <div class="summary-panel summary-price">
        <span class="summary-title">定价结果</span>
        <div class="summary-row">
          <span>测算单价</span>
          <strong>{{ priceText(props.computedFinalPrice) }}</strong>
        </div>
        <div class="summary-row final-price-row">
          <span>最终定价</span>
          <el-input-number
            v-model="finalPriceModel"
            :min="0"
            :precision="MONEY_DECIMALS"
            :step="MONEY_STEP"
            :controls="false"
            class="decimal-input"
          />
        </div>
      </div>
    </template>
  </section>
</template>

<style scoped lang="scss">
.quote-summary {
  position: sticky;
  bottom: 0;
  z-index: 2;
  display: grid;
  grid-template-columns:
    minmax(150px, 0.9fr) repeat(2, minmax(220px, 1.2fr))
    minmax(280px, 1.6fr);
  gap: 10px;
  min-width: 0;
  padding: 10px;
  margin-top: 12px;
  background: linear-gradient(
    180deg,
    rgb(255 255 255 / 96%),
    var(--el-bg-color)
  );
  border: 1px solid var(--el-border-color-light);
  border-radius: 6px;
  box-shadow: 0 -4px 14px rgb(0 0 0 / 5%);

  &.is-simple {
    grid-template-columns:
      minmax(170px, 0.8fr) minmax(220px, 1.2fr)
      minmax(280px, 1.6fr);
  }

  :deep(.el-input__wrapper) {
    background: var(--el-bg-color);
  }

  :deep(input[type="number"]::-webkit-outer-spin-button),
  :deep(input[type="number"]::-webkit-inner-spin-button) {
    margin: 0;
  }

  :deep(input[type="number"]) {
    font-variant-numeric: tabular-nums;
  }

  :deep(.el-input__suffix) {
    color: var(--el-text-color-secondary);
  }
}

.summary-panel {
  box-sizing: border-box;
  display: flex;
  flex-direction: column;
  gap: 8px;
  min-width: 0;
  padding: 8px 10px;
  background: var(--el-fill-color-lighter);
  border-left: 3px solid var(--el-border-color);
  border-radius: 4px;
}

.summary-total {
  background: var(--el-color-primary-light-9);
  border-left-color: var(--el-color-primary);
}

.summary-price {
  background: var(--el-color-success-light-9);
  border-left-color: var(--el-color-success);
}

.summary-price-wide {
  min-width: 0;
}

.summary-title {
  font-size: 12px;
  line-height: 1;
  color: var(--el-text-color-secondary);
  word-break: keep-all;
}

.summary-value {
  min-width: 0;
  font-size: 22px;
  font-weight: 700;
  font-variant-numeric: tabular-nums;
  line-height: 32px;
  color: var(--el-color-primary);
}

.summary-row {
  display: grid;
  grid-template-columns: 72px minmax(0, 1fr);
  gap: 8px;
  align-items: center;
  min-height: 32px;

  span {
    font-size: 12px;
    color: var(--el-text-color-secondary);
    word-break: keep-all;
  }

  strong {
    min-width: 0;
    overflow: hidden;
    font-size: 16px;
    font-variant-numeric: tabular-nums;
    text-align: right;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  &.has-suffix {
    grid-template-columns: 72px minmax(0, 1fr) 16px;
    gap: 6px;
  }

  :deep(.el-input),
  :deep(.el-input-number) {
    width: 100%;
  }

  :deep(.el-input__inner) {
    text-align: right;
  }
}

.summary-suffix {
  text-align: right;
}

.summary-price .summary-row strong {
  font-weight: 700;
  color: var(--el-color-success);
}

.summary-panel:not(.summary-total, .summary-price) strong {
  color: var(--el-text-color-primary);
}

.final-price-row {
  :deep(.el-input__wrapper) {
    box-shadow: 0 0 0 1px var(--el-color-success) inset;
  }
}

.decimal-input {
  width: 100%;

  :deep(.el-input__inner) {
    text-align: right;
  }
}

@media (width <= 1200px) {
  .quote-summary {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}

@media (width <= 768px) {
  .quote-summary {
    grid-template-columns: 1fr;
  }
}
</style>
