<script setup lang="ts">
import {reactive, ref} from "vue";
import { OutboundOrderPackRequest} from "@/api/outbound/types.ts";
import {ElMessage, FormRules} from "element-plus";
import {reqPackOutboundOrder} from "@/api/outbound";
import dayjs from "dayjs";

defineOptions({
  name: 'Pack'
})

const props= defineProps(['code'])
const emit = defineEmits(['success', 'cancel'])

const form = ref<OutboundOrderPackRequest>({
  code: props.code,
  packing_time: 0,
})

const formRef = ref()
const submitting = ref(false)
const rules = reactive<FormRules>({
  packing_time: [
    {
      required: true,
      message: "必填",
      trigger: ["blur", "change"],
    },
    {
      message: '请选择打包日期',
      type: "number",
      min: 1,
      trigger: ['blur', 'change']
    },
    {
      validator: (_rule, value, callback) => {
        if (Number(value) > dayjs().unix()) {
          callback(new Error('打包日期不能超过当前时间'))
          return
        }
        callback()
      },
      trigger: ['blur', 'change']
    }
  ]
})

//确认打包
const pack = async () => {
  if (submitting.value) return
  //参数校验
  const valid = await formRef.value?.validate().catch(() => false)

  if (!valid) {
    return
  }

  //确认打包,发送请求确认
  submitting.value = true
  try {
    const res = await reqPackOutboundOrder({code:form.value.code,packing_time: form.value.packing_time})
    if (res.code === 200) {
      ElMessage.success(res.msg)
      emit('success')
    } else {
      ElMessage.error(res.msg)
    }
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <el-form
    :model="form"
    ref="formRef"
    :rules="rules"
  >
    <el-form-item label="打包日期" prop="packing_time">
      <el-date-picker
          v-model.number="form.packing_time"
          type="date"
          placeholder="请选择打包日期"
          size="default"
          value-format="X"
      />
    </el-form-item>
    <el-form-item>
      <el-button :disabled="submitting" @click="emit('cancel')">取消</el-button>
      <el-button type="primary" :loading="submitting" @click="pack">确认</el-button>
    </el-form-item>
  </el-form>
</template>

<style scoped lang="scss">

</style>