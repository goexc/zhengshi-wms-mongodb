<script setup lang="ts">
import { normalizeQuantity } from "@/utils/number";

defineOptions({
  name: "QuantityInput",
});

const props = withDefaults(
  defineProps<{
    modelValue?: number | null;
    min?: number;
    max?: number;
    step?: number;
    maxDecimals?: number;
    controls?: boolean;
    controlsPosition?: "" | "right";
    size?: "" | "large" | "default" | "small";
    disabled?: boolean;
    placeholder?: string;
    valueOnClear?: "min" | "max" | number | null;
  }>(),
  {
    modelValue: undefined,
    min: 0.001,
    max: Number.MAX_SAFE_INTEGER,
    step: 1,
    maxDecimals: 3,
    controls: true,
    controlsPosition: "",
    size: undefined,
    disabled: false,
    placeholder: "请输入",
    valueOnClear: null,
  },
);

const emit = defineEmits<{
  "update:modelValue": [value: number | undefined];
  change: [currentValue: number | undefined, oldValue: number | undefined];
  blur: [event: FocusEvent];
}>();

const handleUpdate = (val: number | null | undefined) => {
  emit("update:modelValue", val ?? undefined);
};

const handleChange = (
  cur: number | null | undefined,
  prev: number | null | undefined,
) => {
  const normalized = normalizeQuantity(cur, props.maxDecimals);
  if (normalized !== (cur ?? undefined)) {
    emit("update:modelValue", normalized);
  }
  emit("change", normalized, prev ?? undefined);
};

const handleBlur = (event: FocusEvent) => {
  const normalized = normalizeQuantity(props.modelValue, props.maxDecimals);
  if (
    normalized !== props.modelValue &&
    !(normalized === undefined && props.modelValue === null)
  ) {
    emit("update:modelValue", normalized);
  }
  emit("blur", event);
};
</script>

<template>
  <el-input-number
    :model-value="modelValue"
    :min="min"
    :max="max"
    :step="step"
    :controls="controls"
    :controls-position="controlsPosition"
    :size="size"
    :disabled="disabled"
    :placeholder="placeholder"
    :value-on-clear="valueOnClear"
    inputmode="decimal"
    disabled-scientific
    @update:model-value="handleUpdate"
    @change="handleChange"
    @blur="handleBlur"
  />
</template>
