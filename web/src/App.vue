<script setup lang="ts">
import { onMounted } from "vue";
import zhCn from "element-plus/dist/locale/zh-cn.mjs";
import useSettingStore from "@/store/modules/setting.ts";

const settingStore = useSettingStore();

onMounted(() => {
  // 初始化日间案台 / 护眼夜间主题
  settingStore.initSetting();
});
</script>

<template>
  <el-config-provider :locale="zhCn" size="default">
    <router-view />
  </el-config-provider>
</template>

<style scoped lang="scss"></style>
