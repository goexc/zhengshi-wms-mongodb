<script setup lang="ts">
import { computed } from "vue";
import { MaterialQuoteCostItem } from "@/api/material/types.ts";
import {
  MONEY_DECIMALS,
  MONEY_STEP,
  computeSectionTotal,
  costSections,
  getSectionCostItems,
  priceText,
} from "./quoteCalculator.ts";

const props = defineProps<{
  costItems: MaterialQuoteCostItem[];
}>();

const emit = defineEmits<{
  (event: "add", section: { code: string; name: string }): void;
  (event: "remove", item: MaterialQuoteCostItem): void;
}>();

const costGroups = computed(() =>
  costSections.map((section) => ({
    ...section,
    items: getSectionCostItems(props.costItems, section.code),
    subtotal: computeSectionTotal(props.costItems, section.code),
  })),
);
</script>

<template>
  <div class="cost-sections">
    <section
      v-for="section in costGroups"
      :key="section.code"
      class="cost-section"
    >
      <div class="section-head">
        <h3>{{ section.name }}</h3>
        <div>
          <span>小计 {{ priceText(section.subtotal) }}</span>
          <el-button
            link
            type="primary"
            icon="Plus"
            @click="emit('add', section)"
            >增加</el-button
          >
        </div>
      </div>
      <el-table
        :data="section.items"
        border
        class="cost-table"
        empty-text="暂无成本项"
      >
        <el-table-column label="启用" width="58" align="center">
          <template #default="{ row }">
            <el-switch v-model="row.enabled" />
          </template>
        </el-table-column>
        <el-table-column label="序号" width="58" align="center">
          <template #default="{ $index }">
            <span class="cost-index">{{ $index + 1 }}</span>
          </template>
        </el-table-column>
        <el-table-column label="成本项" min-width="120">
          <template #default="{ row }">
            <el-input v-model.trim="row.name" placeholder="成本项名称" />
          </template>
        </el-table-column>
        <el-table-column label="金额" width="120">
          <template #default="{ row }">
            <el-input-number
              v-model="row.amount"
              :min="0"
              :precision="MONEY_DECIMALS"
              :step="MONEY_STEP"
              :controls="false"
              class="decimal-input"
            />
          </template>
        </el-table-column>
        <el-table-column label="备注" min-width="120">
          <template #default="{ row }">
            <el-input v-model.trim="row.remark" placeholder="备注" />
          </template>
        </el-table-column>
        <el-table-column label="操作" width="64" align="center">
          <template #default="{ row }">
            <el-button
              link
              type="danger"
              icon="Delete"
              @click="emit('remove', row)"
              >删除</el-button
            >
          </template>
        </el-table-column>
      </el-table>
    </section>
  </div>
</template>

<style scoped lang="scss">
.cost-sections {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px;
  align-items: start;
  min-width: 0;
}

.cost-section {
  box-sizing: border-box;
  min-width: 0;
  padding: 10px;
  background: var(--el-fill-color-blank);
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
}

.section-head {
  display: flex;
  gap: 8px;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 8px;

  h3 {
    margin: 0;
    font-size: 15px;
    font-weight: 600;
  }

  div {
    display: flex;
    gap: 8px;
    align-items: center;
    color: var(--el-text-color-secondary);
    white-space: nowrap;
  }

  span {
    word-break: keep-all;
  }
}

.cost-table {
  width: 100%;

  :deep(.cell) {
    padding: 0 6px;
  }

  :deep(.el-table__cell) {
    padding: 6px 0;
  }

  :deep(.el-input__inner[type="number"]) {
    text-align: right;
  }

  :deep(input[type="number"]::-webkit-outer-spin-button),
  :deep(input[type="number"]::-webkit-inner-spin-button) {
    margin: 0;
  }

  :deep(input[type="number"]) {
    font-variant-numeric: tabular-nums;
  }
}

.cost-index {
  display: inline-block;
  min-width: 24px;
  font-variant-numeric: tabular-nums;
  color: var(--el-text-color-regular);
}

.decimal-input {
  width: 100%;

  :deep(.el-input__inner) {
    text-align: right;
  }
}

.cost-section :deep(.el-table__header-wrapper th) {
  background: var(--el-fill-color-light);
}

.cost-section :deep(.el-button.is-link) {
  padding: 0;
}

.cost-section :deep(.el-table__empty-block) {
  min-height: 42px;
}

.cost-section :deep(.el-switch) {
  vertical-align: middle;
}

.cost-section :deep(.el-table__body-wrapper) {
  overflow-x: auto;
}

@media (width <= 1200px) {
  .cost-sections {
    grid-template-columns: 1fr;
  }
}
</style>
