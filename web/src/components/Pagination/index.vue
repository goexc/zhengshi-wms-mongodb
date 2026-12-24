<script setup lang="ts">
import { computed } from "vue";

defineOptions({
  name: "Pagination",
});

const props = withDefaults(
  defineProps<{
    page: number;
    size: number;
    total: number;
    pageSizes?: number[];
    disabled?: boolean;
    layout?: string;
    background?: boolean;
    pagerCount?: number;
  }>(),
  {
    pageSizes: () => [10, 20, 30, 50],
    disabled: false,
    layout: "total, sizes, prev, pager, next, jumper",
    background: true,
    pagerCount: 7,
  },
);

const emit = defineEmits<{
  "update:page": [value: number];
  "update:size": [value: number];
  change: [];
  "size-change": [value: number];
  "current-change": [value: number];
}>();

const currentPage = computed({
  get: () => props.page,
  set: (val: number) => emit("update:page", val),
});

const pageSize = computed({
  get: () => props.size,
  set: (val: number) => emit("update:size", val),
});

const handleSizeChange = (val: number) => {
  emit("size-change", val);
  emit("change");
};

const handleCurrentChange = (val: number) => {
  emit("current-change", val);
  emit("change");
};
</script>

<template>
  <div class="zs-pagination">
    <el-pagination
      v-model:current-page="currentPage"
      v-model:page-size="pageSize"
      :page-sizes="pageSizes"
      :total="total"
      :disabled="disabled"
      :layout="layout"
      :background="background"
      :pager-count="pagerCount"
      @size-change="handleSizeChange"
      @current-change="handleCurrentChange"
    />
  </div>
</template>

<style scoped lang="scss">
.zs-pagination {
  display: flex;
  flex-wrap: wrap;
  justify-content: flex-end;
  padding-top: 14px;
}
</style>
