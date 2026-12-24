<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { ElMessage } from "element-plus";
import { reqMaterials } from "@/api/material";
import type { Material, MaterialsRequest } from "@/api/material/types.ts";

defineOptions({ name: "MaterialPickerDialog" });

export interface MaterialFilterFields {
  model: string;
  name: string;
  specification: string;
}

const props = withDefaults(
  defineProps<{
    modelValue: boolean;
    selectedIds: string[];
    initialFilters?: Partial<MaterialFilterFields>;
    title?: string;
    elderly?: boolean;
  }>(),
  {
    initialFilters: () => ({}),
    title: "查询并选择货物",
    elderly: true,
  },
);

const emit = defineEmits<{
  "update:modelValue": [value: boolean];
  toggle: [material: Material];
  "update:filters": [filters: MaterialFilterFields];
}>();

const ossDomain = import.meta.env.VITE_OSS_DOMAIN as string;

const createQuery = (filters?: Partial<MaterialFilterFields>): MaterialsRequest => ({
  page: 1,
  size: 10,
  model: (filters?.model || "").trim(),
  name: (filters?.name || "").trim(),
  specification: (filters?.specification || "").trim(),
  image: "",
  material: "",
  surface_treatment: "",
  strength_grade: "",
});

const query = ref<MaterialsRequest>(createQuery(props.initialFilters));
const list = ref<Material[]>([]);
const total = ref(0);
const loading = ref(false);
let requestSeq = 0;

const dialogVisible = computed({
  get: () => props.modelValue,
  set: (val: boolean) => emit("update:modelValue", val),
});

const selectedSet = computed(() => new Set(props.selectedIds));
const controlSize = computed(() => (props.elderly ? "large" : "default"));

const syncFiltersUp = () => {
  emit("update:filters", {
    model: query.value.model,
    name: query.value.name,
    specification: query.value.specification,
  });
};

const fetchMaterials = async () => {
  const seq = ++requestSeq;
  loading.value = true;
  try {
    const res = await reqMaterials(query.value);
    if (seq !== requestSeq) return;
    if (res.code === 200) {
      list.value = res.data.list ?? [];
      total.value = res.data.total ?? 0;
    } else {
      list.value = [];
      total.value = 0;
      if (res.code !== 401) {
        ElMessage.error(res.msg || "查询物料失败");
      }
    }
  } finally {
    if (seq === requestSeq) {
      loading.value = false;
    }
  }
};

const handleSearch = async () => {
  query.value.page = 1;
  syncFiltersUp();
  await fetchMaterials();
};

const handleReset = async () => {
  query.value = createQuery();
  syncFiltersUp();
  await fetchMaterials();
};

const handleRowClick = (row: Material) => {
  emit("toggle", row);
};

const rowClassName = ({ row }: { row: Material }) =>
  selectedSet.value.has(row.id) ? "picker-row-selected" : "";

watch(
  () => props.modelValue,
  (open) => {
    if (!open) return;
    query.value = createQuery(props.initialFilters);
    void fetchMaterials();
  },
);
</script>

<template>
  <el-dialog
    v-model="dialogVisible"
    :title="title"
    append-to-body
    draggable
    align-center
    :close-on-click-modal="false"
    width="min(1120px, calc(100vw - 32px))"
    class="material-picker-dialog"
  >
    <div :class="{ 'is-elderly': elderly }">
      <el-form
        :inline="true"
        :model="query"
        :size="controlSize"
        class="picker-filter-form"
        @submit.prevent="handleSearch"
      >
        <el-form-item label="型号" prop="model">
          <el-input
            v-model.trim="query.model"
            clearable
            placeholder="请填写型号"
            class="picker-input"
          />
        </el-form-item>
        <el-form-item label="名称" prop="name">
          <el-input
            v-model.trim="query.name"
            clearable
            placeholder="请填写名称"
            class="picker-input"
          />
        </el-form-item>
        <el-form-item label="规格" prop="specification">
          <el-input
            v-model.trim="query.specification"
            clearable
            placeholder="请填写规格"
            class="picker-input"
          />
        </el-form-item>
        <el-form-item class="picker-form-actions">
          <el-button type="primary" native-type="submit" icon="Search">查询</el-button>
          <el-button icon="RefreshRight" @click="handleReset">重置</el-button>
        </el-form-item>
      </el-form>

      <div class="picker-hint-bar">
        <span class="hint-text">点击列表行或右侧按钮即可选中 / 取消，支持连续换条件查找多种货物</span>
        <el-tag :size="controlSize" type="success" effect="dark">
          当前已选 {{ selectedIds.length }} 种
        </el-tag>
      </div>

      <el-table
        v-loading="loading"
        :data="list"
        border
        stripe
        max-height="420"
        :row-class-name="rowClassName"
        class="picker-table"
        @row-click="handleRowClick"
      >
        <template #empty>
          <el-empty description="没有找到匹配的物料，请调整型号、名称或规格后重新查询" :image-size="68" />
        </template>
        <el-table-column label="图片" width="82" align="center">
          <template #default="{ row }">
            <div @click.stop>
              <el-image
                v-if="row.image"
                class="picker-thumb"
                fit="contain"
                :src="row.image.endsWith('.svg') ? `${ossDomain}${row.image}` : `${ossDomain}${row.image}_148x148`"
                :preview-src-list="[`${ossDomain}${row.image}`]"
                hide-on-click-modal
                preview-teleported
              />
              <span v-else class="picker-no-img">-</span>
            </div>
          </template>
        </el-table-column>
        <el-table-column label="型号" prop="model" min-width="170">
          <template #default="{ row }">
            <span class="cell-model">{{ row.model || "-" }}</span>
          </template>
        </el-table-column>
        <el-table-column label="物料名称" prop="name" min-width="180">
          <template #default="{ row }">
            <span class="cell-name">{{ row.name || "-" }}</span>
          </template>
        </el-table-column>
        <el-table-column label="规格" prop="specification" min-width="180">
          <template #default="{ row }">
            <span>{{ row.specification || "-" }}</span>
          </template>
        </el-table-column>
        <el-table-column label="单位" prop="unit" width="84" align="center" />
        <el-table-column label="操作" width="132" align="center" fixed="right">
          <template #default="{ row }">
            <el-button
              :size="elderly ? 'default' : 'small'"
              :type="selectedSet.has(row.id) ? 'success' : 'primary'"
              :plain="!selectedSet.has(row.id)"
              @click.stop="emit('toggle', row)"
            >
              {{ selectedSet.has(row.id) ? "✓ 已选" : "+ 选择" }}
            </el-button>
          </template>
        </el-table-column>
      </el-table>

      <div class="picker-footer">
        <el-pagination
          v-model:current-page="query.page"
          v-model:page-size="query.size"
          :page-sizes="[10, 20, 30]"
          background
          layout="total, sizes, prev, pager, next"
          :disabled="loading"
          :total="total"
          @size-change="fetchMaterials"
          @current-change="fetchMaterials"
        />
        <el-button
          type="primary"
          :size="controlSize"
          class="done-btn"
          @click="dialogVisible = false"
        >
          完成选择（已选 {{ selectedIds.length }} 种）
        </el-button>
      </div>
    </div>
  </el-dialog>
</template>

<style scoped lang="scss">
.picker-filter-form {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  padding: 12px 14px 2px;
  margin-bottom: 10px;
  background-color: var(--zs-surface-subtle);
  border: 1px solid var(--zs-border);
  border-radius: var(--zs-radius-md);

  :deep(.el-form-item) {
    margin-right: 14px;
    margin-bottom: 10px;
  }
}

.picker-input {
  width: 200px;
}

.picker-form-actions {
  margin-right: 0 !important;
}

.picker-hint-bar {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 10px;
}

.hint-text {
  font-size: 13px;
  color: var(--zs-ink-secondary);
}

.picker-table {
  cursor: pointer;

  :deep(.picker-row-selected) {
    --el-table-tr-bg-color: var(--zs-success-soft);
  }
}

.picker-thumb {
  width: 48px;
  height: 48px;
  background-color: var(--zs-surface-subtle);
  border-radius: var(--zs-radius-sm);
}

.picker-no-img {
  color: var(--zs-ink-muted);
}

.cell-model {
  font-weight: 700;
  color: var(--zs-ink);
}

.cell-name {
  color: var(--zs-ink-secondary);
}

.picker-footer {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
  align-items: center;
  justify-content: space-between;
  margin-top: 14px;
}

.is-elderly {
  .picker-filter-form :deep(.el-form-item__label) {
    font-size: 15px;
    font-weight: 600;
    color: var(--zs-ink);
  }

  .hint-text {
    font-size: 14px;
  }

  .picker-table {
    font-size: 15px;

    :deep(.el-table__cell) {
      padding: 10px 8px;
    }
  }

  .cell-model {
    font-size: 16px;
  }

  .done-btn {
    min-width: 180px;
    font-size: 15px;
    font-weight: 600;
  }
}
</style>
