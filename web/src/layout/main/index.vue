<script setup lang="ts">
import { nextTick, ref, watch } from "vue";
import useLayoutSettingStore from "@/store/modules/layout";

defineOptions({
  name: "LayoutMain",
});

const layoutSettingStore = useLayoutSettingStore();
const flag = ref<boolean>(true);

watch(
  () => layoutSettingStore.refresh,
  () => {
    flag.value = false;
    nextTick(() => {
      flag.value = true;
    });
  },
);
</script>

<template>
  <div class="main-stage">
    <router-view v-slot="{ Component }">
      <transition name="page-fade" mode="out-in">
        <component :is="Component" v-if="flag" />
      </transition>
    </router-view>
  </div>
</template>

<style scoped lang="scss">
.main-stage {
  min-height: 100%;
}

.page-fade-enter-active {
  transition: opacity 0.18s cubic-bezier(0.22, 1, 0.36, 1), transform 0.18s cubic-bezier(0.22, 1, 0.36, 1);
}

.page-fade-leave-active {
  transition: opacity 0.12s ease;
}

.page-fade-enter-from {
  opacity: 0;
  transform: translateY(4px);
}

.page-fade-leave-to {
  opacity: 0;
}
</style>
