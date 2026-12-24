<script setup lang="ts">
defineOptions({
  name: "VoucherStamp",
});

withDefaults(
  defineProps<{
    label: string;
    tone?: "verified" | "pending" | "danger" | "voided" | "brand";
    size?: "default" | "small";
  }>(),
  {
    tone: "verified",
    size: "default",
  },
);
</script>

<template>
  <span class="zs-voucher-stamp" :class="[`tone-${tone}`, `size-${size}`]">
    <span class="stamp-inner">{{ label }}</span>
  </span>
</template>

<style scoped lang="scss">
.zs-voucher-stamp {
  display: inline-flex;
  flex-shrink: 0;
  padding: 2px;
  user-select: none;
  border: 2px solid currentcolor;
  border-radius: 4px;
  opacity: 0.92;
  transform: rotate(-3deg);

  .stamp-inner {
    display: inline-block;
    padding: 2px 9px;
    font-family: var(--zs-font-serif);
    font-size: 13px;
    font-weight: 700;
    line-height: 1.25;
    letter-spacing: 2px;
    border: 1px dashed currentcolor;
    border-radius: 2px;
  }

  &.size-small .stamp-inner {
    padding: 1px 7px;
    font-size: 12px;
    letter-spacing: 1.2px;
  }

  &.tone-verified {
    color: var(--zs-success);
  }

  &.tone-pending {
    color: var(--zs-warning);
  }

  &.tone-danger {
    color: var(--zs-danger);
  }

  &.tone-brand {
    color: var(--zs-brand);
  }

  &.tone-voided {
    color: var(--zs-info);
  }
}
</style>
