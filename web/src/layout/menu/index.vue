<script setup lang="ts">
import { getNavigationTitle } from "@/utils/menu.ts";
//获取父组件传递过来的全部路由数组
defineProps(['menus'])

//声明组件名称，以便递归调用
defineOptions({
  name: "LayoutMenu"
})

const visibleChildren = (menu: any) =>
  Array.isArray(menu?.children)
    ? menu.children.filter((child: any) => !child?.meta?.hidden)
    : []

</script>

<template>
  <template v-for="(menu) in menus" :key="menu.path">
    <template v-if="!menu.meta?.hidden">
      <!--  没有可见子路由  -->
      <el-menu-item v-if="visibleChildren(menu).length === 0" :index="menu.path">
        <el-icon>
          <component :is="menu.meta?.icon"></component>
        </el-icon>
        <template #title>
          <span>{{ getNavigationTitle(menu) }}</span>
        </template>
      </el-menu-item>

      <!--  只有一个可见子路由  -->
      <el-menu-item v-else-if="visibleChildren(menu).length === 1" :index="visibleChildren(menu)[0].path">
        <el-icon>
          <component :is="visibleChildren(menu)[0].meta?.icon"></component>
        </el-icon>
        <template #title>
          <span>{{ getNavigationTitle(visibleChildren(menu)[0]) }}</span>
        </template>
      </el-menu-item>
      <!--  有多个可见子路由  -->
      <el-sub-menu v-else :index="menu.path">
        <template #title>
          <el-icon>
            <component :is="menu.meta?.icon"></component>
          </el-icon>
          <span>{{ getNavigationTitle(menu) }}</span>
        </template>
        <!--   递归调用   -->
        <LayoutMenu :menus="visibleChildren(menu)"></LayoutMenu>
      </el-sub-menu>
    </template>
  </template>
</template>

<style scoped lang="scss">
.el-menu-item.is-active{
  color: #009688 !important;
  background-color: #e6f5f3 !important;

  &::before {
    position: absolute;
    top: 0;
    bottom: 0;
    left: 0;
    width: 4px;
    content: "";
    background-color: #009688;
  }

}

</style>
