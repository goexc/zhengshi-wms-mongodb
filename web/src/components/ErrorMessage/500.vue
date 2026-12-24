<script setup lang="ts">
import { useRouter } from "vue-router";

defineOptions({ name: "Error500" });

const router = useRouter();
</script>

<template>
  <div class="zs-error-page">
    <div class="zs-error-card">
      <div class="zs-error-emblem">
        <span class="zs-error-code">500</span>
        <span class="zs-error-seal is-warning">服务异常</span>
      </div>
      <div class="zs-error-body">
        <h2 class="zs-error-title">服务暂时无法响应</h2>
        <p class="zs-error-desc">
          当前网络连接中断或后端服务正在维护，请稍后刷新页面重试，或返回工作台继续其他操作。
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
