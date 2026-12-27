<script setup lang="ts">
import {nextTick, ref, reactive} from "vue";
import {ElMessage, FormInstance, FormRules} from "element-plus";
import {reqAddOrUpdateCustomer} from "@/api/customer";
import {Customer, CustomerRequest} from "@/api/customer/types.ts";
import {CustomerTypes} from "@/enums/customer.ts";
import {PARTNER_TAX_MODE_OPTIONS, normalizePartnerTaxMode} from "@/enums/tax.ts";

defineOptions({
  name: "Item"
})

//获取父组件传递过来的全部路由数组
const props = defineProps(['customer'])

const form = ref<Customer>(JSON.parse(JSON.stringify(props.customer)))
form.value.default_tax_mode = normalizePartnerTaxMode(form.value.default_tax_mode)
const formRef = ref<FormInstance>()
const submitting = ref(false)
const emit = defineEmits(['success', 'cancel'])

//图片域名
const oss_domain = ref<string>(import.meta.env.VITE_OSS_DOMAIN)

//更换客户图片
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
      message: '请选择客户类型',
      type: 'string',
      trigger: ['blur', 'change'],
    }
  ],
  name: [
    {
      required: true,
      message: '请填写客户名称',
      type: 'string',
      trigger: ['blur', 'change'],
    }
  ],
  code: [
    {
      required: true,
      message: '请填写客户编号',
      type: 'string',
      trigger: ['blur', 'change'],
    },
    {
      min: 6,
      max: 32,
      message: '客户编号长度需为 6 ~ 32 个字符',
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
      message: '统一社会信用代码/身份证号码不超过 18 位',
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
  ],
  receivable_balance: [
    {
      required: true,
      type: 'number',
      min: 0,
      message: '请填写应收账款余额',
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
    const res = await reqAddOrUpdateCustomer(<CustomerRequest>{
      id: form.value.id,
      type: form.value.type,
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
      default_tax_mode: normalizePartnerTaxMode(form.value.default_tax_mode),
      operating_entity_id: form.value.operating_entity_id || '',
      receivable_balance: form.value.id ? 0 : form.value.receivable_balance,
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
    <el-form-item label="客户图片" prop="image">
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
    <el-form-item label="客户类型" prop="type">
      <el-select filterable
          v-model.trim="form.type"
          placeholder="请选择客户类型"
          clearable
      >
        <el-option v-for="(one, idx) in CustomerTypes" :key="idx" :label="one" :value="one"/>
      </el-select>
    </el-form-item>
    <el-form-item label="客户名称" prop="name">
      <el-input v-model.trim="form.name" clearable/>
    </el-form-item>
    <el-form-item label="客户编号" prop="code">
      <el-input v-model.trim="form.code" clearable/>
    </el-form-item>
    <el-form-item label="法定代表人" prop="legal_representative">
      <el-input v-model.trim="form.legal_representative" clearable/>
    </el-form-item>
    <el-form-item v-if="form.type === '个人'" label="身份证号码" prop="unified_social_credit_identifier">
      <el-input v-model.trim="form.unified_social_credit_identifier" clearable/>
    </el-form-item>
    <el-form-item v-if="form.type !== '个人'" label="统一社会信用代码" prop="unified_social_credit_identifier">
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
        placeholder="请选择与该客户交易时的默认我方主体"
      />
    </el-form-item>
    <el-form-item label="默认计税方式" prop="default_tax_mode">
      <el-select v-model="form.default_tax_mode" style="width: 100%" placeholder="请选择默认计税方式">
        <el-option
          v-for="opt in PARTNER_TAX_MODE_OPTIONS"
          :key="opt.value"
          :label="opt.label"
          :value="opt.value"
        >
          <div style="display: flex; align-items: center; justify-content: space-between; gap: 10px">
            <span>{{ opt.label }}</span>
            <span style="font-size: 12px; color: var(--el-text-color-secondary)">{{ opt.description }}</span>
          </div>
        </el-option>
      </el-select>
    </el-form-item>
    <el-form-item label="备注" prop="remark">
      <el-input v-model.trim="form.remark" clearable/>
    </el-form-item>
    <el-form-item v-if="!form.id" label="期初应收账款" prop="receivable_balance">
      <el-input v-model.number="form.receivable_balance" clearable/>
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
