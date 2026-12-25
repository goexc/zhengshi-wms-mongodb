<script setup lang="ts">
import { computed, onBeforeUnmount, reactive, ref, watch } from "vue";
import { reqMaterials } from "@/api/material";
import type { Material, MaterialsRequest } from "@/api/material/types.ts";

defineOptions({ name: "MaterialSelectStep" });

export interface SelectedMaterialSummary {
  material_id: string;
  model: string;
  name: string;
  specification: string;
  unit: string;
}

export interface FrequentMaterialSourceItem {
  material_id: string;
  name: string;
  model: string;
  specification: string;
  unit: string;
  material?: string;
  surface_treatment?: string;
  strength_grade?: string;
  history_count?: number;
}

interface SearchResultRow {
  material_id: string;
  model: string;
  name: string;
  specification: string;
  material: string;
  unit: string;
  history_count: number;
  raw: Material;
}

const PAGE_SIZE = 20;
const DEBOUNCE_MS = 280;

const props = withDefaults(
  defineProps<{
    selectedItems: SelectedMaterialSummary[];
    frequentItems?: FrequentMaterialSourceItem[];
    frequentLoading?: boolean;
    frequentLoaded?: boolean;
    frequentLabel?: string;
    active?: boolean;
    partnerKey?: string;
    sectionTitle?: string;
    emptyText?: string;
    elderly?: boolean;
  }>(),
  {
    frequentItems: () => [],
    frequentLoading: false,
    frequentLoaded: false,
    frequentLabel: "客户常拿",
    active: true,
    partnerKey: "",
    sectionTitle: "已选好的货物",
    emptyText: "还没有选货物\n请在左边按型号、名称或规格查找，点击明细行即可选上",
    elderly: true,
  },
);

const emit = defineEmits<{
  toggle: [material: Material];
  remove: [materialId: string];
  clear: [];
}>();

const filters = reactive({
  model: "",
  name: "",
  specification: "",
});

const isFullCatalogMode = ref(false);
const manualFullCatalogBrowse = ref(false);
const currentPage = ref(1);
const totalCount = ref(0);
const catalogItems = ref<Material[]>([]);
const catalogLoading = ref(false);
const errorMessage = ref("");

let suppressAutoSearch = false;
let debounceTimer: ReturnType<typeof setTimeout> | null = null;
let requestSeq = 0;

const selectedSet = computed(() => new Set(props.selectedItems.map((item) => item.material_id)));
const controlSize = computed(() => (props.elderly ? "large" : "default"));

const hasFilter = computed(
  () =>
    filters.model.trim().length > 0 ||
    filters.name.trim().length > 0 ||
    filters.specification.trim().length > 0,
);

const frequentCount = computed(() => props.frequentItems.length);
const frequentTabText = computed(() =>
  frequentCount.value > 0 ? `${props.frequentLabel} (${frequentCount.value})` : props.frequentLabel,
);

const frequentMap = computed(() => {
  const map = new Map<string, FrequentMaterialSourceItem>();
  for (const item of props.frequentItems) {
    if (item.material_id && !map.has(item.material_id)) {
      map.set(item.material_id, item);
    }
  }
  return map;
});

const toMaterialRecord = (item: FrequentMaterialSourceItem): Material => ({
  id: item.material_id,
  image: "",
  name: item.name || "",
  material: item.material || "",
  specification: item.specification || "",
  model: item.model || "",
  surface_treatment: item.surface_treatment || "",
  strength_grade: item.strength_grade || "",
  quantity: 0,
  unit: item.unit || "",
  remark: "",
  prices: [],
  creator: "",
  creator_name: "",
  created_at: 0,
  updated_at: 0,
});

const matchesFilters = (
  item: { model?: string; name?: string; specification?: string },
  modelKw: string,
  nameKw: string,
  specKw: string,
): boolean => {
  if (modelKw && !(item.model || "").toLowerCase().includes(modelKw)) return false;
  if (nameKw && !(item.name || "").toLowerCase().includes(nameKw)) return false;
  if (specKw && !(item.specification || "").toLowerCase().includes(specKw)) return false;
  return true;
};

const displayRows = computed<SearchResultRow[]>(() => {
  if (!isFullCatalogMode.value) {
    return props.frequentItems.map((item) => ({
      material_id: item.material_id,
      model: item.model || "",
      name: item.name || "",
      specification: item.specification || "",
      material: item.material || "",
      unit: item.unit || "",
      history_count: Number(item.history_count || 0),
      raw: toMaterialRecord(item),
    }));
  }

  const rows: SearchResultRow[] = [];
  const addedIds = new Set<string>();
  const apiItems = catalogItems.value;
  const modelKw = filters.model.trim().toLowerCase();
  const nameKw = filters.name.trim().toLowerCase();
  const specKw = filters.specification.trim().toLowerCase();

  // 第 1 页带条件查找时，将命中的该往来单位常拿货物置顶并保留完整物料快照
  if (currentPage.value === 1 && hasFilter.value && totalCount.value > 0 && props.frequentItems.length > 0) {
    const apiById = new Map<string, Material>();
    for (const mat of apiItems) {
      if (mat.id && !apiById.has(mat.id)) {
        apiById.set(mat.id, mat);
      }
    }

    for (const freq of props.frequentItems) {
      if (!freq.material_id || !matchesFilters(freq, modelKw, nameKw, specKw)) continue;
      if (addedIds.has(freq.material_id)) continue;
      addedIds.add(freq.material_id);
      const fullMat = apiById.get(freq.material_id);
      const raw = fullMat ?? toMaterialRecord(freq);
      rows.push({
        material_id: freq.material_id,
        model: raw.model || "",
        name: raw.name || "",
        specification: raw.specification || "",
        material: raw.material || "",
        unit: raw.unit || "",
        history_count: Number(freq.history_count || 0),
        raw,
      });
    }
  }

  for (const mat of apiItems) {
    if (!mat.id || addedIds.has(mat.id)) continue;
    addedIds.add(mat.id);
    const freq = frequentMap.value.get(mat.id);
    rows.push({
      material_id: mat.id,
      model: mat.model || "",
      name: mat.name || "",
      specification: mat.specification || "",
      material: mat.material || "",
      unit: mat.unit || "",
      history_count: Number(freq?.history_count || 0),
      raw: mat,
    });
  }

  return rows;
});

const isLoading = computed(() =>
  isFullCatalogMode.value ? catalogLoading.value : props.frequentLoading,
);
const totalPages = computed(() =>
  totalCount.value <= 0 ? 1 : Math.ceil(totalCount.value / PAGE_SIZE),
);
const showPaginationBar = computed(() => isFullCatalogMode.value && totalCount.value > 0);
const canGoPrevious = computed(
  () => isFullCatalogMode.value && !catalogLoading.value && currentPage.value > 1,
);
const canGoNext = computed(
  () => isFullCatalogMode.value && !catalogLoading.value && currentPage.value < totalPages.value,
);

const scopeHint = computed(() => {
  if (isLoading.value) {
    return isFullCatalogMode.value ? "正在全库查找货物…" : `正在加载${props.frequentLabel}…`;
  }
  if (errorMessage.value) {
    return errorMessage.value;
  }
  if (!isFullCatalogMode.value) {
    return frequentCount.value > 0
      ? `${props.frequentLabel}（${frequentCount.value} 种）· 输入型号、名称或规格直接搜全库，点击明细行即可选上`
      : `暂无${props.frequentLabel}记录 · 输入型号、名称或规格可搜索全库货物`;
  }
  if (hasFilter.value) {
    return `全库查找结果 · 共 ${totalCount.value} 条 · 点击明细行或「+ 选上」直接加入右侧`;
  }
  return frequentCount.value === 0 && props.frequentLoaded
    ? `暂无${props.frequentLabel}记录，已展示全库货物 · 共 ${totalCount.value} 条 · 点行即可选上`
    : `全库货物 · 共 ${totalCount.value} 条 · 点击明细行或「+ 选上」直接加入右侧`;
});

const emptyListText = computed(() => {
  if (hasFilter.value) {
    return "未在全库找到匹配货物，请调整型号、名称或规格条件，或点击「清空」";
  }
  return isFullCatalogMode.value
    ? "全库暂无货物档案"
    : `暂无${props.frequentLabel}记录，可点击上方「全库货物」或直接输入条件查找`;
});

const formatPrimaryTitle = (row: { model?: string; name?: string }): string =>
  (row.model || "").trim() || (row.name || "").trim() || "(未命名货物)";

const formatSearchSubLine = (row: SearchResultRow): string => {
  const parts: string[] = [];
  if (row.model.trim() && row.name.trim()) parts.push(row.name.trim());
  if (row.specification.trim()) parts.push(row.specification.trim());
  if (row.material.trim()) parts.push(row.material.trim());
  if (row.unit.trim()) parts.push(`单位:${row.unit.trim()}`);
  if (row.history_count > 0) parts.push(`历史 ${row.history_count} 次`);
  return parts.join(" · ");
};

const formatSelectedSubLine = (row: SelectedMaterialSummary): string => {
  const parts: string[] = [];
  if ((row.model || "").trim() && (row.name || "").trim()) parts.push(row.name.trim());
  if ((row.specification || "").trim()) parts.push(row.specification.trim());
  if ((row.unit || "").trim()) parts.push(`单位:${row.unit.trim()}`);
  return parts.join(" · ");
};

const clearDebounce = () => {
  if (debounceTimer !== null) {
    clearTimeout(debounceTimer);
    debounceTimer = null;
  }
};

const setFiltersSilently = (model: string, name: string, specification: string) => {
  suppressAutoSearch = true;
  filters.model = model;
  filters.name = name;
  filters.specification = specification;
  suppressAutoSearch = false;
};

const fetchCatalogPage = async (page: number) => {
  clearDebounce();
  const seq = ++requestSeq;
  isFullCatalogMode.value = true;
  currentPage.value = Math.max(1, page);
  catalogLoading.value = true;
  errorMessage.value = "";

  const req: MaterialsRequest = {
    page: currentPage.value,
    size: PAGE_SIZE,
    model: filters.model.trim(),
    name: filters.name.trim(),
    specification: filters.specification.trim(),
    image: "",
    material: "",
    surface_treatment: "",
    strength_grade: "",
  };

  try {
    const res = await reqMaterials(req);
    if (seq !== requestSeq) return;
    if (res.code === 200) {
      catalogItems.value = res.data.list ?? [];
      totalCount.value = res.data.total ?? 0;
    } else {
      catalogItems.value = [];
      totalCount.value = 0;
      if (res.code !== 401) {
        errorMessage.value = `全库查找失败：${res.msg || "查询物料失败"}`;
      }
    }
  } catch {
    if (seq !== requestSeq) return;
    catalogItems.value = [];
    totalCount.value = 0;
    errorMessage.value = "全库查找失败，请稍后重试";
  } finally {
    if (seq === requestSeq) {
      catalogLoading.value = false;
    }
  }
};

const handleSearch = async () => {
  clearDebounce();
  if (!hasFilter.value) {
    manualFullCatalogBrowse.value = true;
  }
  await fetchCatalogPage(1);
};

const handleReset = async () => {
  clearDebounce();
  ++requestSeq;
  setFiltersSilently("", "", "");
  errorMessage.value = "";
  if (!manualFullCatalogBrowse.value && frequentCount.value > 0) {
    catalogLoading.value = false;
    isFullCatalogMode.value = false;
    currentPage.value = 1;
    totalCount.value = 0;
    return;
  }
  await fetchCatalogPage(1);
};

const handleSwitchToFrequent = () => {
  clearDebounce();
  ++requestSeq;
  manualFullCatalogBrowse.value = false;
  setFiltersSilently("", "", "");
  errorMessage.value = "";
  catalogLoading.value = false;
  isFullCatalogMode.value = false;
  currentPage.value = 1;
  totalCount.value = 0;
};

const handleSwitchToFullCatalog = async () => {
  clearDebounce();
  manualFullCatalogBrowse.value = true;
  await fetchCatalogPage(1);
};

const handlePreviousPage = async () => {
  if (!canGoPrevious.value) return;
  await fetchCatalogPage(currentPage.value - 1);
};

const handleNextPage = async () => {
  if (!canGoNext.value) return;
  await fetchCatalogPage(currentPage.value + 1);
};

const handleToggleRow = (row: SearchResultRow) => {
  emit("toggle", row.raw);
};

const maybeAutoLoadFullCatalog = () => {
  if (
    props.active &&
    !props.frequentLoading &&
    props.frequentLoaded &&
    frequentCount.value === 0 &&
    !hasFilter.value &&
    !isFullCatalogMode.value
  ) {
    void fetchCatalogPage(1);
  }
};

watch(
  () => [filters.model, filters.name, filters.specification] as const,
  () => {
    if (suppressAutoSearch) return;
    clearDebounce();
    if (!hasFilter.value && !manualFullCatalogBrowse.value && frequentCount.value > 0) {
      ++requestSeq;
      catalogLoading.value = false;
      errorMessage.value = "";
      isFullCatalogMode.value = false;
      currentPage.value = 1;
      totalCount.value = 0;
      return;
    }
    debounceTimer = setTimeout(() => {
      debounceTimer = null;
      void fetchCatalogPage(1);
    }, DEBOUNCE_MS);
  },
);

watch(
  () => props.partnerKey,
  () => {
    clearDebounce();
    ++requestSeq;
    manualFullCatalogBrowse.value = false;
    setFiltersSilently("", "", "");
    errorMessage.value = "";
    catalogLoading.value = false;
    isFullCatalogMode.value = false;
    currentPage.value = 1;
    totalCount.value = 0;
    catalogItems.value = [];
  },
);

watch(
  () => [props.active, props.frequentLoading, props.frequentLoaded, frequentCount.value] as const,
  () => {
    if (frequentCount.value > 0 && !hasFilter.value && !manualFullCatalogBrowse.value) {
      isFullCatalogMode.value = false;
      return;
    }
    maybeAutoLoadFullCatalog();
  },
  { immediate: true },
);

onBeforeUnmount(() => {
  clearDebounce();
  ++requestSeq;
});
</script>

<template>
  <div class="material-select-step" :class="{ 'is-elderly': elderly }">
    <!-- 左侧：型号 / 名称 / 规格三项细化检索（替代全库弹窗） -->
    <section class="step-pane search-pane">
      <div class="pane-head">
        <div class="scope-tabs">
          <button
            type="button"
            class="scope-tab"
            :class="{ 'is-active': !isFullCatalogMode }"
            @click="handleSwitchToFrequent"
          >
            {{ frequentTabText }}
          </button>
          <button
            type="button"
            class="scope-tab"
            :class="{ 'is-active': isFullCatalogMode }"
            @click="handleSwitchToFullCatalog"
          >
            全库货物
          </button>
        </div>

        <div class="head-actions">
          <el-button type="primary" :size="controlSize" @click="handleSearch">
            查 找
          </el-button>
          <el-button :size="controlSize" @click="handleReset">
            清 空
          </el-button>
        </div>
      </div>

      <form class="search-form-card" @submit.prevent="handleSearch">
        <div class="search-field">
          <label class="search-label">型号</label>
          <el-input
            v-model="filters.model"
            :size="controlSize"
            clearable
            placeholder="搜型号…"
            @keydown.enter.prevent="handleSearch"
            @keydown.esc.prevent="hasFilter && handleReset()"
          />
        </div>
        <div class="search-field">
          <label class="search-label">名称</label>
          <el-input
            v-model="filters.name"
            :size="controlSize"
            clearable
            placeholder="搜名称…"
            @keydown.enter.prevent="handleSearch"
            @keydown.esc.prevent="hasFilter && handleReset()"
          />
        </div>
        <div class="search-field">
          <label class="search-label">规格</label>
          <el-input
            v-model="filters.specification"
            :size="controlSize"
            clearable
            placeholder="搜规格…"
            @keydown.enter.prevent="handleSearch"
            @keydown.esc.prevent="hasFilter && handleReset()"
          />
        </div>
      </form>

      <div class="scope-hint" :class="{ 'is-error': Boolean(errorMessage) }">
        {{ scopeHint }}
      </div>

      <div v-loading="isLoading" class="result-list-box">
        <template v-if="displayRows.length > 0">
          <button
            v-for="row in displayRows"
            :key="row.material_id"
            type="button"
            class="material-row"
            :class="{ 'is-picked': selectedSet.has(row.material_id) }"
            @click="handleToggleRow(row)"
          >
            <div class="row-main">
              <div class="row-title">{{ formatPrimaryTitle(row) }}</div>
              <div v-if="formatSearchSubLine(row)" class="row-sub">
                {{ formatSearchSubLine(row) }}
              </div>
            </div>

            <div class="row-right">
              <span
                v-if="isFullCatalogMode && row.history_count > 0"
                class="frequent-badge"
              >
                常拿
              </span>
              <span class="action-pill">
                {{ selectedSet.has(row.material_id) ? "✓ 已选" : "+ 选上" }}
              </span>
            </div>
          </button>
        </template>

        <div v-else-if="!isLoading && errorMessage" class="list-state">
          <p class="state-text is-error">{{ errorMessage }}</p>
          <el-button :size="controlSize" @click="handleSearch">重新查找</el-button>
        </div>

        <div v-else-if="!isLoading" class="list-state">
          <p class="state-text">{{ emptyListText }}</p>
          <el-button v-if="hasFilter" :size="controlSize" @click="handleReset">
            清空筛选条件
          </el-button>
          <el-button
            v-else-if="!isFullCatalogMode"
            type="primary"
            :size="controlSize"
            @click="handleSwitchToFullCatalog"
          >
            查看全库货物
          </el-button>
        </div>
      </div>

      <div v-if="showPaginationBar" class="pagination-bar">
        <div class="pager-buttons">
          <el-button
            :size="elderly ? 'default' : 'small'"
            :disabled="!canGoPrevious"
            @click="handlePreviousPage"
          >
            上一页
          </el-button>
          <el-button
            :size="elderly ? 'default' : 'small'"
            :disabled="!canGoNext"
            @click="handleNextPage"
          >
            下一页
          </el-button>
        </div>
        <span class="pager-summary">
          共 {{ totalCount }} 条 · 第 {{ currentPage }} / {{ totalPages }} 页
        </span>
      </div>
    </section>

    <!-- 右侧：已选好的货物 -->
    <section class="step-pane selected-pane">
      <div class="pane-head">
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

        <el-popconfirm
          v-if="selectedItems.length > 0"
          title="确认清空当前已选的全部货物？"
          confirm-button-text="确认清空"
          cancel-button-text="取消"
          @confirm="emit('clear')"
        >
          <template #reference>
            <el-button type="danger" plain :size="elderly ? 'default' : 'small'">
              全部清空
            </el-button>
          </template>
        </el-popconfirm>
      </div>

      <div class="selected-list-box">
        <template v-if="selectedItems.length > 0">
          <div
            v-for="item in selectedItems"
            :key="item.material_id"
            class="selected-row"
          >
            <div class="row-main">
              <div class="row-title">{{ formatPrimaryTitle(item) }}</div>
              <div v-if="formatSelectedSubLine(item)" class="row-sub">
                {{ formatSelectedSubLine(item) }}
              </div>
            </div>
            <el-button
              type="danger"
              plain
              :size="elderly ? 'default' : 'small'"
              @click="emit('remove', item.material_id)"
            >
              移除
            </el-button>
          </div>
        </template>

        <div v-else class="list-state">
          <p class="state-text state-multiline">{{ emptyText }}</p>
        </div>
      </div>
    </section>
  </div>
</template>

<style scoped lang="scss">
.material-select-step {
  display: grid;
  grid-template-columns: minmax(0, 5fr) minmax(0, 4fr);
  gap: 16px;
  align-items: stretch;
}

.step-pane {
  display: flex;
  flex-direction: column;
  min-width: 0;
  padding: 14px 16px;
  background-color: var(--zs-surface);
  border: 1px solid var(--zs-border);
  border-radius: var(--zs-radius-lg);
}

.selected-pane {
  border-color: var(--zs-success-border);
}

.pane-head {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 10px;
}

.scope-tabs {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  align-items: center;
}

.scope-tab {
  height: 36px;
  padding: 0 14px;
  font-size: 14px;
  font-weight: 600;
  color: var(--zs-ink-secondary);
  cursor: pointer;
  background-color: var(--zs-surface);
  border: 1.5px solid var(--zs-border-strong);
  border-radius: var(--zs-radius-md);
  transition: all 0.15s ease;

  &:hover {
    color: var(--zs-brand);
    background-color: var(--zs-brand-soft);
    border-color: var(--zs-brand);
  }

  &.is-active {
    font-weight: 700;
    color: #fff;
    background-color: var(--zs-brand);
    border-color: var(--zs-brand);
  }
}

.head-actions {
  display: flex;
  gap: 8px;
  align-items: center;
}

.search-form-card {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 10px;
  padding: 10px 12px 12px;
  margin-bottom: 8px;
  background-color: var(--zs-surface-subtle);
  border: 1px solid var(--zs-border);
  border-radius: var(--zs-radius-md);
}

.search-field {
  display: flex;
  flex-direction: column;
  gap: 5px;
  min-width: 0;
}

.search-label {
  font-size: 13px;
  font-weight: 600;
  color: var(--zs-ink-secondary);
}

.scope-hint {
  margin-bottom: 8px;
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: 13px;
  color: var(--zs-ink-muted);
  white-space: nowrap;

  &.is-error {
    font-weight: 600;
    color: var(--zs-danger);
  }
}

.result-list-box,
.selected-list-box {
  display: flex;
  flex: 1;
  flex-direction: column;
  min-height: 360px;
  max-height: 460px;
  overflow-y: auto;
  background-color: var(--zs-surface);
  border: 1px solid var(--zs-border);
  border-radius: var(--zs-radius-md);
}

.material-row {
  display: flex;
  gap: 12px;
  align-items: center;
  justify-content: space-between;
  width: 100%;
  padding: 10px 14px;
  text-align: left;
  cursor: pointer;
  background-color: var(--zs-surface);
  border: 0;
  border-bottom: 1px solid var(--zs-border);
  transition: background-color 0.15s ease;

  &:last-child {
    border-bottom: 0;
  }

  &:hover {
    background-color: var(--zs-surface-hover);

    .action-pill {
      color: var(--zs-brand);
      background-color: var(--zs-brand-soft);
      border-color: var(--zs-brand);
    }
  }

  &:focus-visible {
    outline: 2px solid var(--zs-brand);
    outline-offset: -2px;
  }

  &.is-picked {
    background-color: var(--zs-success-soft);

    .action-pill {
      color: var(--zs-success);
      background-color: var(--zs-success-soft);
      border-color: var(--zs-success);
    }
  }
}

.selected-row {
  display: flex;
  gap: 12px;
  align-items: center;
  justify-content: space-between;
  padding: 10px 14px;
  border-bottom: 1px solid var(--zs-border);

  &:last-child {
    border-bottom: 0;
  }
}

.row-main {
  flex: 1;
  min-width: 0;
}

.row-title {
  overflow: hidden;
  text-overflow: ellipsis;
  font-family: var(--zs-font-num);
  font-size: 16px;
  font-weight: 700;
  color: var(--zs-ink);
  white-space: nowrap;
}

.row-sub {
  margin-top: 3px;
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: 13px;
  color: var(--zs-ink-secondary);
  white-space: nowrap;
}

.row-right {
  display: flex;
  flex-shrink: 0;
  gap: 8px;
  align-items: center;
}

.frequent-badge {
  padding: 2px 7px;
  font-size: 12px;
  font-weight: 700;
  color: var(--zs-brand);
  background-color: var(--zs-brand-soft);
  border: 1px solid var(--zs-brand-border);
  border-radius: var(--zs-radius-sm);
}

.action-pill {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-width: 82px;
  height: 34px;
  padding: 0 12px;
  font-size: 14px;
  font-weight: 700;
  color: var(--zs-ink);
  background-color: var(--zs-surface);
  border: 1.5px solid var(--zs-border-strong);
  border-radius: var(--zs-radius-md);
  transition: all 0.15s ease;
}

.list-state {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: 12px;
  align-items: center;
  justify-content: center;
  padding: 28px 16px;
  text-align: center;
}

.state-text {
  margin: 0;
  font-size: 14px;
  line-height: 1.6;
  color: var(--zs-ink-muted);

  &.is-error {
    font-weight: 600;
    color: var(--zs-danger);
  }

  &.state-multiline {
    white-space: pre-line;
  }
}

.pagination-bar {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
  align-items: center;
  justify-content: space-between;
  margin-top: 10px;
}

.pager-buttons {
  display: flex;
  gap: 8px;
  align-items: center;
}

.pager-summary {
  font-size: 13.5px;
  font-weight: 600;
  color: var(--zs-ink-secondary);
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

.is-elderly {
  .scope-tab {
    height: 38px;
    font-size: 15px;
  }

  .search-label {
    font-size: 14px;
  }

  .selected-title {
    font-size: 17px;
  }

  .row-title {
    font-size: 16.5px;
  }

  .row-sub {
    font-size: 13.5px;
  }

  .action-pill {
    min-width: 88px;
    height: 36px;
    font-size: 15px;
  }

  .state-text {
    font-size: 15px;
  }
}

@media (width <= 960px) {
  .material-select-step {
    grid-template-columns: minmax(0, 1fr);
  }

  .search-form-card {
    grid-template-columns: minmax(0, 1fr);
  }
}
</style>
