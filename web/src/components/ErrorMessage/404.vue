<script setup lang="ts">
import { useRouter } from "vue-router";

defineOptions({ name: "Error404" });

const router = useRouter();
</script>

<template>
  <div class="zs-error-page">
    <div class="zs-error-card">
      <div class="zs-error-emblem">
        <span class="zs-error-code">404</span>
        <span class="zs-error-seal is-brand">查无此页</span>
      </div>
      <div class="zs-error-body">
        <h2 class="zs-error-title">未找到您访问的页面</h2>
        <p class="zs-error-desc">
          页面地址可能已变更、输入有误，或对应菜单尚未挂载。请返回工作台从左侧导航重新进入。
        </p>
        <div class="zs-error-actions">
          <el-button type="primary" @click="router.push('/')">返回工作台</el-button>
          <el-button @click="router.back()">返回上一页</el-button>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped lang="scss">
@use "./index";
</style>
