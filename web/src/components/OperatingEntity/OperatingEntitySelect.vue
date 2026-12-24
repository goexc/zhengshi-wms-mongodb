<script setup lang="ts">
import { computed, onMounted, ref } from "vue";
import { loadOperatingEntityOptionsCached } from "@/api/operating_entity";
import type { OperatingEntityOption } from "@/api/operating_entity/types.ts";
import {
  formatOperatingEntityDisplay,
  formatOperatingEntityOptionLabel,
} from "@/enums/operating_entity.ts";

defineOptions({ name: "OperatingEntitySelect" });

const props = withDefaults(
  defineProps<{
    modelValue?: string;
    status?: "active" | "disabled" | "all";
    placeholder?: string;
    clearable?: boolean;
    disabled?: boolean;
    autoSelectDefault?: boolean;
    size?: "large" | "default" | "small";
    width?: string;
    fallbackName?: string;
  }>(),
  {
    modelValue: "",
    status: "active",
    placeholder: "请选择我方交易主体",
    clearable: true,
    disabled: false,
    autoSelectDefault: false,
    size: "default",
    width: "100%",
    fallbackName: "",
  },
);

const emit = defineEmits<{
  "update:modelValue": [value: string];
  change: [option: OperatingEntityOption | undefined];
  loaded: [options: OperatingEntityOption[]];
}>();

const loading = ref(false);
const options = ref<OperatingEntityOption[]>([]);

const displayOptions = computed(() => {
  const list = [...options.value];
  const current = (props.modelValue || "").trim();
  if (current && !list.some((item) => item.id === current)) {
    const label = (props.fallbackName || "").trim() || "历史主体（已停用）";
    list.push({
      id: current,
      code: "",
      name: label,
      short_name: label,
      taxpayer_type: "",
      is_default: false,
      status: "disabled",
      sort_id: 999999,
    });
  }
  return list;
});

const handleChange = (val: string) => {
  const next = (val || "").trim();
  emit("update:modelValue", next);
  const found = displayOptions.value.find((item) => item.id === next);
  emit("change", found);
};

onMounted(async () => {
  loading.value = true;
  try {
    options.value = await loadOperatingEntityOptionsCached(props.status);
    emit("loaded", options.value);
    if (props.autoSelectDefault && !(props.modelValue || "").trim() && options.value.length > 0) {
      const def =
        options.value.find((item) => item.is_default && item.status === "active") ||
        options.value.find((item) => item.status === "active") ||
        options.value[0];
      if (def) {
        emit("update:modelValue", def.id);
        emit("change", def);
      }
    }
  } finally {
    loading.value = false;
  }
});
</script>

<template>
  <el-select
    :model-value="modelValue"
    :placeholder="placeholder"
    :clearable="clearable"
    :disabled="disabled"
    :loading="loading"
    :size="size"
    filterable
    :style="{ width }"
    @update:model-value="handleChange"
  >
    <el-option
      v-for="item in displayOptions"
      :key="item.id"
      :label="formatOperatingEntityOptionLabel(item)"
      :value="item.id"
    >
      <div class="oe-option-row">
        <span class="oe-option-main">{{ formatOperatingEntityDisplay(item.name, item.short_name) }}</span>
        <span class="oe-option-tags">
          <el-tag v-if="item.is_default" size="small" type="warning" effect="plain">默认</el-tag>
          <el-tag v-if="item.status === 'disabled'" size="small" type="info" effect="plain">已停用</el-tag>
        </span>
      </div>
      <div v-if="item.short_name && item.name && item.short_name !== item.name" class="oe-option-sub">
        {{ item.name }}
      </div>
    </el-option>
  </el-select>
</template>

<style scoped lang="scss">
.oe-option-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.oe-option-main {
  font-weight: 500;
  color: var(--el-text-color-primary);
}

.oe-option-tags {
  display: inline-flex;
  align-items: center;
  gap: 4px;
}

.oe-option-sub {
  font-size: 12px;
  color: var(--el-text-color-secondary);
  line-height: 1.3;
  margin-top: 2px;
}
</style>
