<script setup lang="ts">
import { useRouter } from "vue-router";

defineOptions({ name: "Error403" });

const router = useRouter();
</script>

<template>
  <div class="zs-error-page">
    <div class="zs-error-card">
      <div class="zs-error-emblem">
        <span class="zs-error-code">403</span>
        <span class="zs-error-seal">无权查阅</span>
      </div>
      <div class="zs-error-body">
        <h2 class="zs-error-title">当前账号无权访问该页面</h2>
        <p class="zs-error-desc">
          该账簿或操作未向您的角色开放。如需开通权限，请联系系统管理员在「角色管理」中配置。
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
