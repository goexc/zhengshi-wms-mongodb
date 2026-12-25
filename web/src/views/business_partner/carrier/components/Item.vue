<script setup lang="ts">
import {nextTick, ref, reactive} from "vue";
import {ElMessage, FormInstance, FormRules} from "element-plus";
import {reqAddOrUpdateCarrier} from "@/api/carrier";
import {Carrier, CarrierRequest} from "@/api/carrier/types.ts";
import { CarrierTypes} from "@/enums/carrier.ts";

defineOptions({
  name: "Item"
})

//获取父组件传递过来的全部路由数组
const props = defineProps(['carrier'])

const form = ref<Carrier>(JSON.parse(JSON.stringify(props.carrier)))
const formRef = ref<FormInstance>()
const submitting = ref(false)
const emit = defineEmits(['success', 'cancel'])

//图片域名
const oss_domain = ref<string>(import.meta.env.VITE_OSS_DOMAIN)

//更换承运商图片
const handleSelect = (image: string) => {
  form.value.image = image
}

const handleRemove = (image: string) => {
  console.log('handleRemove:', image)
}

const rules = reactive<FormRules>({
  type: [
    {
      required: true,
      message: '请选择承运商类型',
      type: 'string',
      trigger: ['blur', 'change'],
    }
  ],
  name: [
    {
      required: true,
      message: '请填写承运商名称',
      type: 'string',
      trigger: ['blur', 'change'],
    }
  ],
  code: [
    {
      required: true,
      message: '请填写承运商编号',
      type: 'string',
      trigger: ['blur', 'change'],
    },
    {
      min: 6,
      max: 32,
      message: '承运商编号长度需为 6 ~ 32 个字符',
      trigger: ['blur', 'change'],
    }
  ],
  legal_representative: [
    {
      required: true,
      message: '请填写法定代表人',
      type: 'string',
      trigger: ['blur', 'change'],
    }
  ],
  unified_social_credit_identifier: [
    {
      required: true,
      message: '请填写统一社会信用代码',
      type: 'string',
      trigger: ['blur', 'change'],
    },
    {
      max: 18,
      message: '统一社会信用代码不超过 18 位',
      trigger: ['blur', 'change'],
    }
  ],
  contact: [
    {
      validator: (_rule, value, callback) => {
        const trimmed = typeof value === 'string' ? value.trim() : ''
        if (!trimmed) {
          callback()
          return
        }
        if (!/^1[3-9]\d{9}$/.test(trimmed)) {
          callback(new Error('请填写正确的 11 位手机号码'))
          return
        }
        callback()
      },
      trigger: ['blur', 'change'],
    }
  ],
  email: [
    {
      required: false,
      message: 'Email格式错误',
      type: 'email',
      trigger: ['blur', 'change'],
    }
  ],
  remark: [
    {
      min: 0,
      max: 125,
      message: '备注字数 ≤ 125',
      type: 'string',
      trigger: ['blur', 'change'],
    }
  ]

})

//关闭表单
const cancel = () => {
  nextTick(() => {
    formRef.value?.clearValidate()
  })
  emit('cancel')
}
//提交表单
const submit = async () => {
  if (submitting.value) return
  //1.表单校验
  const valid = await formRef.value?.validate().catch(() => false)

  if (!valid) {
    return
  }

  submitting.value = true
  try {
    const res = await reqAddOrUpdateCarrier(<CarrierRequest>{
      id: form.value.id,
      type: form.value.type,
      level: form.value.level,
      name: form.value.name,
      code: form.value.code,
      image: form.value.image,
      legal_representative: form.value.legal_representative,
      unified_social_credit_identifier: form.value.unified_social_credit_identifier,
      manager: form.value.manager || '',
      contact: form.value.contact || '',
      email: form.value.email,
      address: form.value.address,
      remark: form.value.remark,
      operating_entity_id: form.value.operating_entity_id || '',
    })

    if (res.code === 200) {
      await nextTick(() => {
        formRef.value?.clearValidate()
      })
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
      label-width="130px"
      style="width:460px"
      :model="form"
      ref="formRef"
      :rules="rules"
  >
    <el-form-item label="承运商图片" prop="image">
      <ImageUpload
          @select="handleSelect"
          @remove="handleRemove"
          :multiple="false"
          :limit="1"
          :url="form.image"
      />
    </el-form-item>
    <el-form-item label="">
      <el-image
          v-if="form.image&&form.image.endsWith('.svg')"
          :src="`${ oss_domain }${form.image}`"
          :infinite="true"
          :preview-teleported="true"
          :preview-src-list="[`${ oss_domain }${form.image}`]"
          style="width: 148px;height: 148px;"
      ></el-image>
      <el-image
          v-if="form.image&&!form.image.endsWith('.svg')"
          :src="`${ oss_domain }${form.image}_148x148`"
          :infinite="true"
          :preview-teleported="true"
          :preview-src-list="[`${ oss_domain }${form.image}`]"
          style="width: 148px;height: 148px;"
      ></el-image>
    </el-form-item>
    <el-form-item label="承运商类型" prop="type">
      <el-select filterable
          v-model.trim="form.type"
          placeholder="请选择承运商类型"
          clearable
      >
        <el-option v-for="(one, idx) in CarrierTypes" :key="idx" :label="one" :value="one"/>
      </el-select>
    </el-form-item>
    <el-form-item label="承运商名称" prop="name">
      <el-input v-model.trim="form.name" clearable/>
    </el-form-item>
    <el-form-item label="承运商编号" prop="code">
      <el-input v-model.trim="form.code" clearable/>
    </el-form-item>
    <el-form-item label="法定代表人" prop="legal_representative">
      <el-input v-model.trim="form.legal_representative" clearable/>
    </el-form-item>
    <el-form-item label="统一社会信用代码" prop="unified_social_credit_identifier">
      <el-input v-model.trim="form.unified_social_credit_identifier" clearable/>
    </el-form-item>
    <el-form-item label="负责人" prop="manager">
      <el-input v-model.trim="form.manager" clearable/>
    </el-form-item>
    <el-form-item label="联系方式" prop="contact">
      <el-input v-model.trim="form.contact" clearable/>
    </el-form-item>
    <el-form-item label="Email" prop="email">
      <el-input v-model.trim="form.email" clearable/>
    </el-form-item>
    <el-form-item label="地址" prop="address">
      <el-input v-model.trim="form.address" clearable/>
    </el-form-item>
    <el-form-item label="我方交易主体" prop="operating_entity_id">
      <OperatingEntitySelect
        v-model="form.operating_entity_id"
        :auto-select-default="!form.id"
        :fallback-name="form.operating_entity_name || form.operating_entity_short_name"
        placeholder="请选择与该承运商交易时的默认我方主体"
      />
    </el-form-item>
    <el-form-item label="备注" prop="remark">
      <el-input v-model.trim="form.remark" clearable/>
    </el-form-item>
    <el-form-item>
      <el-button plain :disabled="submitting" @click="cancel">取消</el-button>
      <el-button type="primary" plain :loading="submitting" @click="submit">提交</el-button>
    </el-form-item>
  </el-form>
</template>

<style scoped lang="scss">
.el-image {
  border: 1px dashed var(--el-border-color);
  border-radius: 6px;
  cursor: pointer;
  position: relative;
  overflow: hidden;
  transition: var(--el-transition-duration-fast);
}

.el-image:hover {
  border-color: var(--el-color-primary);
}

.image-slot {
  display: flex;
  justify-content: center;
  align-items: center;
  font-size: 28px;
  color: #8c939d;
  width: 178px;
  height: 178px;
  text-align: center;
}
</style>