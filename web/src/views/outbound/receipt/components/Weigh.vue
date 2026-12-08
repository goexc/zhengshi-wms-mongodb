<script setup lang="ts">

import {onMounted, ref} from "vue";
import {OutboundOrderMaterial, OutboundOrderWeighRequest} from "@/api/outbound/types.ts";
import {reqOutboundOrderMaterials, reqWeighOutboundOrder} from "@/api/outbound";
import {ElMessage, FormInstance, FormRules} from "element-plus";
import dayjs from "dayjs";

defineOptions({
  'name': 'Weigh'
})
const props = defineProps(['code'])
const emit = defineEmits(['success'])

const materials = ref<OutboundOrderMaterial[]>([])
//查询发货单物料列表
const getMaterials = async (order_code: string) => {
  const res = await reqOutboundOrderMaterials({order_code: order_code})
  if (res.code === 200) {
    materials.value = res.data || []
    form.value.materials = materials.value.map((item) => ({
      material_id: item.material_id,
      weight: Number(item.weight ?? 0),
    }))
  } else {
    ElMessage.error(res.msg)
  }
}

const form = ref<OutboundOrderWeighRequest>({code: props.code, weighing_time: 0, materials: []})
const submitting = ref(false)

const formRef = ref<FormInstance>()

const rules = ref<FormRules>({
  weighing_time: [
    {
      required: true,
      message: "必填",
      trigger: ["blur", "change"],
    },
    {
      message: '请选择称重日期',
      type: "number",
      min: 1,
      trigger: ['blur', 'change']
    },
    {
      validator: (_rule, value, callback) => {
        if (typeof value === 'number' && value > dayjs().unix()) {
          callback(new Error('称重日期不能超过当前时间'))
        } else {
          callback()
        }
      },
      trigger: ['blur', 'change']
    }
  ],
  weight: [
      {type: 'number', min: 0, message: '请输入≥0的数字', trigger: ['blur','change']},
  ]
})

//提交
const handleSubmit = async () => {
  if (submitting.value) return
  const valid = await formRef.value?.validate().catch(() => false)
  if (!valid) {
    return
  }

  // 重建提交明细，避免校验/提交失败重试时重复 push 物料
  form.value.materials = materials.value.map((item, idx) => ({
    material_id: item.material_id,
    weight: Number(form.value.materials[idx]?.weight ?? item.weight ?? 0),
  }))

  submitting.value = true
  try {
    const res = await reqWeighOutboundOrder(form.value)
    if (res.code === 200) {
      emit('success')
    } else {
      ElMessage.error(res.msg)
    }
  } finally {
    submitting.value = false
  }
}

onMounted(async ()=>{
  await getMaterials(props.code)
})
</script>

<template>
  <div>
    <el-form
    inline
    ref="formRef"
    :rules="rules"
    :model="form"
    size="default"
    label-width="80px"
    >
      <el-form-item label="称重日期" prop="weighing_time">
        <el-date-picker
            v-model.number="form.weighing_time"
            type="date"
            placeholder="请选择称重日期"
            size="default"
            value-format="X"
        />
      </el-form-item>
      <div v-for="(material, idx) in materials" :key="idx">
        <el-form-item label="物料名称">
          <el-input disabled :placeholder="material.name"/>
        </el-form-item>
        <el-form-item label="物料编码">
          <el-input disabled :placeholder="material.model"/>
        </el-form-item>
        <el-form-item label="数量">
          <el-input disabled :placeholder="material.quantity.toString()">
            <template #append>{{ material.unit }}</template>
          </el-input>
        </el-form-item>
        <el-form-item v-if="form.materials[idx]" label="重量(kg)" :prop="`materials.${idx}.weight`" :rules="rules.weight">
          <el-input-number
              v-model="form.materials[idx].weight"
              :controls="false"
              :min="0"
          >
            <template #append>Kg</template>
          </el-input-number>
        </el-form-item>
      </div>
      <div>
        <el-form-item >
          <el-button type="primary" :loading="submitting" @click="handleSubmit">提交</el-button>
        </el-form-item>
      </div>
    </el-form>
  </div>
</template>

<style scoped lang="scss">

</style>