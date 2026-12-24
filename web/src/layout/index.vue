<script setup lang="ts">
import { computed } from "vue";
import { useRoute } from "vue-router";
import LayoutLogo from "@/layout/logo/index.vue";
import LayoutMenu from "@/layout/menu/index.vue";
import LayoutMain from "@/layout/main/index.vue";
import LayoutTabBar from "@/layout/tabbar/index.vue";
import useLayoutSettingStore from "@/store/modules/layout";
import { useAuthStore } from "@/store/modules/auth.ts";
import { ensureElementPlusIconsRegistered } from "@/plugins/element-plus";

defineOptions({
  name: "Layout",
});

void ensureElementPlusIconsRegistered();

const authStore = useAuthStore();
const route = useRoute();
const layoutSettingStore = useLayoutSettingStore();
const menus = computed(() => authStore.authMenuListGet);
const collapsed = computed(() => Boolean(layoutSettingStore.collapse));
</script>

<template>
  <div class="layout_container">
    <!-- 左侧深松墨绿账房导航栏 -->
    <aside class="layout_slider" :class="{ collapse: collapsed }">
      <LayoutLogo />
      <el-scrollbar class="scrollbar">
        <el-menu
          class="rail-menu"
          mode="vertical"
          :default-active="route.path"
          :router="true"
          :collapse="collapsed"
          :collapse-transition="false"
        >
          <LayoutMenu :menus="menus" />
        </el-menu>
      </el-scrollbar>
    </aside>

    <!-- 右侧工作台区：纯净顶栏 + 案台主画布 -->
    <div class="layout_body">
      <header class="layout_tabbar">
        <LayoutTabBar />
      </header>
      <main class="layout_main">
        <LayoutMain />
      </main>
    </div>
  </div>
</template>

<style scoped lang="scss">
.layout_container {
  display: flex;
  width: 100%;
  height: 100vh;
  overflow: hidden;
  color: var(--zs-ink);
  background-color: var(--zs-canvas);

  .layout_slider {
    display: flex;
    flex-shrink: 0;
    flex-direction: column;
    width: $base-menu-width;
    height: 100vh;
    color: var(--zs-rail-text);
    background-color: var(--zs-rail-bg);
    border-right: 1px solid var(--zs-rail-border);
    transition: width 0.2s cubic-bezier(0.22, 1, 0.36, 1);

    &.collapse {
      width: $base-menu-min-width;
    }

    .scrollbar {
      flex: 1;
      width: 100%;
      min-height: 0;
      padding: 8px 0;
    }

    .rail-menu {
      --el-menu-bg-color: transparent;
      --el-menu-text-color: var(--zs-rail-text);
      --el-menu-hover-bg-color: var(--zs-rail-hover);
      --el-menu-hover-text-color: var(--zs-rail-text-active);
      --el-menu-active-color: var(--zs-rail-text-active);
      --el-menu-item-height: 44px;
      --el-menu-sub-item-height: 40px;
      --el-menu-base-level-padding: 16px;
      --el-menu-level-padding: 16px;

      border-right: 0;
    }
  }

  .layout_body {
    display: flex;
    flex: 1;
    flex-direction: column;
    min-width: 0;
    height: 100vh;
    overflow: hidden;
    background-color: var(--zs-canvas);
  }

  .layout_tabbar {
    z-index: 10;
    flex-shrink: 0;
    height: $base-tabbar-height;
  }

  .layout_main {
    flex: 1;
    min-height: 0;
    padding: 18px 20px;
    overflow: auto;
  }
}
</style>
