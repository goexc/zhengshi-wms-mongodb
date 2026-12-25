<script setup lang="ts">
import { computed, ref } from "vue";
import type { Material } from "@/api/material/types.ts";
import MaterialPickerDialog from "./MaterialPickerDialog.vue";

defineOptions({ name: "MaterialSelectStep" });

export interface SelectedMaterialSummary {
  material_id: string;
  model: string;
  name: string;
  specification: string;
  unit: string;
}

const props = withDefaults(
  defineProps<{
    selectedItems: SelectedMaterialSummary[];
    sectionTitle?: string;
    emptyText?: string;
    pickerTitle?: string;
    elderly?: boolean;
  }>(),
  {
    sectionTitle: "已选货物",
    emptyText: "暂未选择任何货物，请点击右上方「添加货物」查询并选择",
    pickerTitle: "查询并选择货物",
    elderly: true,
  },
);

const emit = defineEmits<{
  toggle: [material: Material];
  remove: [materialId: string];
  clear: [];
}>();

const pickerVisible = ref(false);

const selectedIds = computed(() => props.selectedItems.map((item) => item.material_id));
const controlSize = computed(() => (props.elderly ? "large" : "default"));

const openPicker = () => {
  pickerVisible.value = true;
};

defineExpose({ openPicker });
</script>

<template>
  <div class="material-select-step" :class="{ 'is-elderly': elderly }">
    <div class="selected-section">
      <div class="selected-section-head">
        <div class="selected-head-left">
          <span class="selected-title">{{ sectionTitle }}</span>
          <el-tag
            :size="controlSize"
            :type="selectedItems.length > 0 ? 'success' : 'info'"
            :effect="selectedItems.length > 0 ? 'dark' : 'plain'"
          >
            共 {{ selectedItems.length }} 种
          </el-tag>
        </div>
        <div class="selected-head-right">
          <el-button
            type="primary"
            :plain="selectedItems.length > 0"
            :size="controlSize"
            icon="Plus"
            @click="openPicker"
          >
            {{ selectedItems.length > 0 ? "继续添加货物" : "添加货物" }}
          </el-button>
          <el-popconfirm
            v-if="selectedItems.length > 0"
            title="确认清空当前已选的全部货物？"
            confirm-button-text="确认清空"
            cancel-button-text="取消"
            @confirm="emit('clear')"
          >
            <template #reference>
              <el-button type="danger" plain :size="controlSize">
                清空已选
              </el-button>
            </template>
          </el-popconfirm>
        </div>
      </div>

      <div v-if="selectedItems.length === 0" class="selected-empty">
        <el-empty :description="emptyText" :image-size="72" />
      </div>

      <el-table
        v-else
        :data="selectedItems"
        border
        stripe
        max-height="360"
        class="selected-table"
      >
        <el-table-column type="index" label="序号" width="74" align="center" />
        <el-table-column label="型号" prop="model" min-width="180">
          <template #default="{ row }">
            <span class="selected-model">{{ row.model || "-" }}</span>
          </template>
        </el-table-column>
        <el-table-column label="物料名称" prop="name" min-width="190">
          <template #default="{ row }">
            <span class="selected-name">{{ row.name || "-" }}</span>
          </template>
        </el-table-column>
        <el-table-column label="规格" prop="specification" min-width="180">
          <template #default="{ row }">
            <span>{{ row.specification || "-" }}</span>
          </template>
        </el-table-column>
        <el-table-column label="单位" prop="unit" width="88" align="center" />
        <el-table-column label="操作" width="110" align="center">
          <template #default="{ row }">
            <el-button
              type="danger"
              plain
              :size="elderly ? 'default' : 'small'"
              @click="emit('remove', row.material_id)"
            >
              移出
            </el-button>
          </template>
        </el-table-column>
      </el-table>
    </div>

    <MaterialPickerDialog
      v-model="pickerVisible"
      :selected-ids="selectedIds"
      :title="pickerTitle"
      :elderly="elderly"
      @toggle="emit('toggle', $event)"
    />
  </div>
</template>

<style scoped lang="scss">
.material-select-step {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.selected-section {
  padding: 14px 16px;
  background-color: var(--zs-surface);
  border: 1.5px solid var(--zs-success-border);
  border-radius: var(--zs-radius-md);
}

.selected-section-head {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 12px;
}

.selected-head-left {
  display: flex;
  gap: 10px;
  align-items: center;
}

.selected-title {
  font-size: 16px;
  font-weight: 700;
  color: var(--zs-ink);
}

.selected-head-right {
  display: flex;
  gap: 8px;
  align-items: center;
}

.selected-empty {
  padding: 12px 0 6px;
}

.selected-model {
  font-family: var(--zs-font-num);
  font-weight: 700;
  color: var(--zs-ink);
}

.selected-name {
  color: var(--zs-ink-secondary);
}

.is-elderly {
  .selected-title {
    font-size: 18px;
  }

  .selected-table {
    font-size: 16px;

    :deep(.el-table__cell) {
      padding: 12px 8px;
    }
  }

  .selected-model {
    font-size: 17px;
  }
}
</style>
