<script setup lang="ts">
import { computed, reactive, ref, watch } from "vue";
import { useRouter } from "vue-router";
import axios from "axios";
import { ElMessage } from "element-plus";
import type { FormInstance, FormRules } from "element-plus";
import { reqChangePassword } from "@/api/user";
import { clearLocalSession } from "@/utils/authSession.ts";

const props = defineProps<{
  modelValue: boolean;
}>();

const emit = defineEmits<{
  (e: "update:modelValue", value: boolean): void;
}>();

const router = useRouter();
const formRef = ref<FormInstance>();
const submitting = ref(false);

const dialogVisible = computed({
  get: () => props.modelValue,
  set: (value: boolean) => emit("update:modelValue", value),
});

const initForm = () => ({
  old_password: "",
  password: "",
  confirm_password: "",
});

const form = ref(initForm());

const resetForm = () => {
  form.value = initForm();
  formRef.value?.clearValidate();
};

watch(
  () => props.modelValue,
  (visible) => {
    if (!visible) {
      resetForm();
    }
  },
);

const validateNewPassword = (
  _rule: unknown,
  value: string,
  callback: (error?: Error) => void,
) => {
  const trimmed = (value || "").trim();
  if (!trimmed) {
    callback(new Error("请输入新密码"));
    return;
  }
  if (trimmed.length < 6) {
    callback(new Error("新密码至少需要 6 个字符"));
    return;
  }
  if (trimmed === form.value.old_password.trim()) {
    callback(new Error("新密码不能与原密码相同"));
    return;
  }
  if (form.value.confirm_password) {
    formRef.value?.validateField("confirm_password").catch(() => {});
  }
  callback();
};

const validateConfirmPassword = (
  _rule: unknown,
  value: string,
  callback: (error?: Error) => void,
) => {
  const trimmed = (value || "").trim();
  if (!trimmed) {
    callback(new Error("请再次输入新密码"));
    return;
  }
  if (trimmed !== form.value.password.trim()) {
    callback(new Error("两次输入的新密码不一致"));
    return;
  }
  callback();
};

const rules = reactive<FormRules>({
  old_password: [
    { required: true, message: "请输入原密码", trigger: ["blur", "change"] },
  ],
  password: [
    { required: true, validator: validateNewPassword, trigger: ["blur", "change"] },
  ],
  confirm_password: [
    { required: true, validator: validateConfirmPassword, trigger: ["blur", "change"] },
  ],
});

const handleClose = () => {
  if (submitting.value) return;
  dialogVisible.value = false;
};

const handleSubmit = async () => {
  if (submitting.value) return;
  const valid = await formRef.value?.validate().catch(() => false);
  if (!valid) return;

  submitting.value = true;
  try {
    const res = await reqChangePassword({
      old_password: form.value.old_password.trim(),
      password: form.value.password.trim(),
    });
    if (res.code === 200) {
      ElMessage.success("密码修改成功，请使用新密码重新登录");
      dialogVisible.value = false;
      clearLocalSession();
      await router.replace({ path: "/login" });
    } else {
      ElMessage.error(res.msg || "修改密码失败");
    }
  } catch (error) {
    if (!axios.isCancel(error)) {
      // 网络/HTTP 异常已由响应拦截器提示
    }
  } finally {
    submitting.value = false;
  }
};
</script>

<template>
  <el-dialog
    v-model="dialogVisible"
    title="修改密码"
    width="440px"
    draggable
    :close-on-click-modal="false"
    :close-on-press-escape="!submitting"
    :show-close="!submitting"
    destroy-on-close
  >
    <el-form
      ref="formRef"
      :model="form"
      :rules="rules"
      label-width="92px"
      @keyup.enter="handleSubmit"
    >
      <el-form-item label="原密码" prop="old_password">
        <el-input
          v-model.trim="form.old_password"
          type="password"
          show-password
          autocomplete="current-password"
          placeholder="请输入原密码"
          :disabled="submitting"
        />
      </el-form-item>
      <el-form-item label="新密码" prop="password">
        <el-input
          v-model.trim="form.password"
          type="password"
          show-password
          autocomplete="new-password"
          placeholder="请输入至少 6 位新密码"
          :disabled="submitting"
        />
      </el-form-item>
      <el-form-item label="确认新密码" prop="confirm_password">
        <el-input
          v-model.trim="form.confirm_password"
          type="password"
          show-password
          autocomplete="new-password"
          placeholder="请再次输入新密码"
          :disabled="submitting"
        />
      </el-form-item>
    </el-form>
    <template #footer>
      <el-button :disabled="submitting" @click="handleClose">取消</el-button>
      <el-button type="primary" :loading="submitting" @click="handleSubmit">
        确认修改
      </el-button>
    </template>
  </el-dialog>
</template>
