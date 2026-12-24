<script setup lang="ts">
defineOptions({
  name: "ListPage",
});
</script>

<template>
  <div class="zs-list-page">
    <el-card v-if="$slots.filter" shadow="never" class="zs-filter-card">
      <slot name="filter" />
    </el-card>

    <div v-if="$slots.summary" class="zs-summary-slot">
      <slot name="summary" />
    </div>

    <el-card shadow="never" class="zs-data-card">
      <div v-if="$slots.toolbar || $slots['toolbar-right']" class="zs-toolbar">
        <div class="zs-toolbar-left">
          <slot name="toolbar" />
        </div>
        <div v-if="$slots['toolbar-right']" class="zs-toolbar-right">
          <slot name="toolbar-right" />
        </div>
      </div>

      <div v-if="$slots.notice" class="zs-notice-slot">
        <slot name="notice" />
      </div>

      <slot />

      <slot name="pagination" />
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.zs-list-page {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.zs-filter-card {
  :deep(.el-card__body) {
    padding: 16px 18px 6px;
  }
}

.zs-toolbar {
  display: flex;
  flex-wrap: wrap;
  gap: 10px 14px;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 14px;
}

.zs-toolbar-left,
.zs-toolbar-right {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  align-items: center;
}

.zs-notice-slot {
  margin-bottom: 12px;
}
</style>
