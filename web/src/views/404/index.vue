<script setup lang="ts">
import Error404 from "@/components/ErrorMessage/404.vue";

defineOptions({ name: "PageNotFound" });
</script>

<template>
  <div class="not-found-shell">
    <Error404 />
  </div>
</template>

<style scoped lang="scss">
.not-found-shell {
  display: flex;
  width: 100vw;
  min-height: 100vh;
  background-color: var(--zs-canvas);
}
</style>