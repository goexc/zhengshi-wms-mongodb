<script setup lang="ts">
import { computed } from "vue";

defineOptions({
  name: "MoneyText",
});

const props = withDefaults(
  defineProps<{
    value?: number | string | null;
    precision?: number;
    prefix?: string;
    tone?: "default" | "primary" | "success" | "danger" | "warning" | "muted";
    bold?: boolean;
    signed?: boolean;
  }>(),
  {
    value: 0,
    precision: 2,
    prefix: "¥ ",
    tone: "default",
    bold: false,
    signed: false,
  },
);

const numericValue = computed(() => {
  const n = Number(props.value ?? 0);
  return Number.isFinite(n) ? n : 0;
});

const formatted = computed(() => {
  const n = numericValue.value;
  const sign = props.signed && n > 0 ? "+" : n < 0 ? "-" : "";
  const absText = Math.abs(n).toLocaleString("zh-CN", {
    minimumFractionDigits: props.precision,
    maximumFractionDigits: props.precision,
  });
  return `${sign}${props.prefix}${absText}`;
});
</script>

<template>
  <span
    class="zs-money"
    :class="[`tone-${tone}`, { 'is-bold': bold }]"
  >{{ formatted }}</span>
</template>

<style scoped lang="scss">
.zs-money {
  font-family: var(--zs-font-num);
  font-variant-numeric: tabular-nums;
  white-space: nowrap;

  &.is-bold {
    font-weight: 700;
  }

  &.tone-default {
    color: var(--zs-ink);
  }

  &.tone-primary {
    color: var(--zs-brand);
  }

  &.tone-success {
    color: var(--zs-success);
  }

  &.tone-danger {
    color: var(--zs-danger);
  }

  &.tone-warning {
    color: var(--zs-warning);
  }

  &.tone-muted {
    color: var(--zs-ink-muted);
  }
}
</style>
