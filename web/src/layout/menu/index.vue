<script setup lang="ts">
import { getNavigationTitle } from "@/utils/menu.ts";

defineProps(["menus"]);

defineOptions({
  name: "LayoutMenu",
});

const visibleChildren = (menu: any) =>
  Array.isArray(menu?.children)
    ? menu.children.filter((child: any) => !child?.meta?.hidden)
    : [];
</script>

<template>
  <template v-for="menu in menus" :key="menu.path">
    <template v-if="!menu.meta?.hidden">
      <!-- 没有可见子路由 -->
      <el-menu-item v-if="visibleChildren(menu).length === 0" :index="menu.path">
        <el-icon>
          <component :is="menu.meta?.icon" />
        </el-icon>
        <template #title>
          <span class="menu-label">{{ getNavigationTitle(menu) }}</span>
        </template>
      </el-menu-item>

      <!-- 只有一个可见子路由 -->
      <el-menu-item
        v-else-if="visibleChildren(menu).length === 1"
        :index="visibleChildren(menu)[0].path"
      >
        <el-icon>
          <component :is="visibleChildren(menu)[0].meta?.icon" />
        </el-icon>
        <template #title>
          <span class="menu-label">{{ getNavigationTitle(visibleChildren(menu)[0]) }}</span>
        </template>
      </el-menu-item>

      <!-- 有多个可见子路由 -->
      <el-sub-menu v-else :index="menu.path">
        <template #title>
          <el-icon>
            <component :is="menu.meta?.icon" />
          </el-icon>
          <span class="menu-label">{{ getNavigationTitle(menu) }}</span>
        </template>
        <LayoutMenu :menus="visibleChildren(menu)" />
      </el-sub-menu>
    </template>
  </template>
</template>

<style scoped lang="scss">
.menu-label {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

:deep(.el-menu-item),
:deep(.el-sub-menu__title) {
  position: relative;
  font-size: 14px;
  color: var(--zs-rail-text);
  transition: background-color 0.16s ease, color 0.16s ease;

  .el-icon {
    font-size: 16px;
    color: var(--zs-rail-muted);
    transition: color 0.16s ease;
  }

  &:hover {
    color: var(--zs-rail-text-active);
    background-color: var(--zs-rail-hover);

    .el-icon {
      color: var(--zs-rail-text-active);
    }
  }
}

:deep(.el-sub-menu.is-active > .el-sub-menu__title) {
  font-weight: 600;
  color: var(--zs-rail-text-active);

  .el-icon {
    color: var(--zs-rail-accent);
  }
}

:deep(.el-sub-menu .el-menu) {
  background-color: var(--zs-rail-bg-deep);
}

:deep(.el-menu-item.is-active) {
  font-weight: 600;
  color: var(--zs-rail-text-active) !important;
  background-color: var(--zs-rail-active) !important;

  .el-icon {
    color: var(--zs-rail-accent);
  }

  &::before {
    position: absolute;
    top: 6px;
    bottom: 6px;
    left: 0;
    width: 3px;
    content: "";
    background-color: var(--zs-rail-accent);
    border-radius: 0 3px 3px 0;
  }
}
</style>
