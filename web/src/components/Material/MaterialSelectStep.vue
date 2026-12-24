<script setup lang="ts">
import { computed, reactive, ref } from "vue";
import type { Material } from "@/api/material/types.ts";
import MaterialPickerDialog, {
  type MaterialFilterFields,
} from "./MaterialPickerDialog.vue";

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
    emptyText: "暂未选择任何货物，请在上方输入型号、名称或规格后点击「查询」选择货物",
    pickerTitle: "查询并选择货物",
    elderly: true,
  },
);

const emit = defineEmits<{
  toggle: [material: Material];
  remove: [materialId: string];
  clear: [];
}>();

const filterForm = reactive<MaterialFilterFields>({
  model: "",
  name: "",
  specification: "",
});
const pickerVisible = ref(false);

const selectedIds = computed(() => props.selectedItems.map((item) => item.material_id));
const controlSize = computed(() => (props.elderly ? "large" : "default"));

const openPicker = () => {
  pickerVisible.value = true;
};

const openPickerAll = () => {
  filterForm.model = "";
  filterForm.name = "";
  filterForm.specification = "";
  pickerVisible.value = true;
};

const resetFilters = () => {
  filterForm.model = "";
  filterForm.name = "";
  filterForm.specification = "";
};

const handleSyncFilters = (next: MaterialFilterFields) => {
  filterForm.model = next.model;
  filterForm.name = next.name;
  filterForm.specification = next.specification;
};

defineExpose({ resetFilters, openPicker });
</script>

<template>
  <div class="material-select-step" :class="{ 'is-elderly': elderly }">
    <!-- 参照物料页面的精简筛选表单：仅提供型号、名称、规格 -->
    <el-form
      :inline="true"
      :model="filterForm"
      :size="controlSize"
      class="step-filter-form"
      @submit.prevent="openPicker"
    >
      <el-form-item label="型号" prop="model">
        <el-input
          v-model.trim="filterForm.model"
          clearable
          placeholder="请填写型号"
          class="step-filter-input"
        />
      </el-form-item>
      <el-form-item label="名称" prop="name">
        <el-input
          v-model.trim="filterForm.name"
          clearable
          placeholder="请填写名称"
          class="step-filter-input"
        />
      </el-form-item>
      <el-form-item label="规格" prop="specification">
        <el-input
          v-model.trim="filterForm.specification"
          clearable
          placeholder="请填写规格"
          class="step-filter-input"
        />
      </el-form-item>
      <el-form-item class="step-filter-actions">
        <el-button type="primary" native-type="submit" icon="Search">查询选货</el-button>
        <el-button icon="RefreshRight" @click="resetFilters">重置</el-button>
      </el-form-item>
    </el-form>

    <!-- 筛选表单下方仅展示用户已选择的物料 -->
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
            v-if="selectedItems.length > 0"
            type="primary"
            plain
            :size="elderly ? 'default' : 'small'"
            icon="Plus"
            @click="openPicker"
          >
            继续添加货物
          </el-button>
          <el-popconfirm
            v-if="selectedItems.length > 0"
            title="确认清空当前已选的全部货物？"
            confirm-button-text="确认清空"
            cancel-button-text="取消"
            @confirm="emit('clear')"
          >
            <template #reference>
              <el-button type="danger" plain :size="elderly ? 'default' : 'small'">
                清空已选
              </el-button>
            </template>
          </el-popconfirm>
        </div>
      </div>

      <div v-if="selectedItems.length === 0" class="selected-empty">
        <el-empty :description="emptyText" :image-size="72">
          <el-button type="primary" :size="controlSize" icon="Search" @click="openPickerAll">
            浏览全部货物并选择
          </el-button>
        </el-empty>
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
      :initial-filters="filterForm"
      :title="pickerTitle"
      :elderly="elderly"
      @toggle="emit('toggle', $event)"
      @update:filters="handleSyncFilters"
    />
  </div>
</template>

<style scoped lang="scss">
.material-select-step {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.step-filter-form {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  padding: 14px 16px 4px;
  background-color: var(--zs-surface-subtle);
  border: 1px solid var(--zs-border);
  border-radius: var(--zs-radius-md);

  :deep(.el-form-item) {
    margin-right: 16px;
    margin-bottom: 10px;
  }
}

.step-filter-input {
  width: 210px;
}

.step-filter-actions {
  margin-right: 0 !important;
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
  .step-filter-form :deep(.el-form-item__label) {
    font-size: 16px;
    font-weight: 600;
    color: var(--zs-ink);
  }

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
