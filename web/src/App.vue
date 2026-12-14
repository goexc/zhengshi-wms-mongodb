<script setup lang="ts">
import { onMounted } from "vue";
import zhCn from "element-plus/dist/locale/zh-cn.mjs";
import useSettingStore from "@/store/modules/setting.ts";

const settingStore = useSettingStore();

onMounted(() => {
  //设置主题、颜色
  settingStore.initSetting();
});
</script>

<template>
  <el-config-provider :locale="zhCn" size="large">
    <router-view></router-view>
  </el-config-provider>
</template>

<style scoped lang="scss">

</style>
