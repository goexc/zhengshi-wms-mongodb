<script setup lang="ts">
import { nextTick, reactive, ref } from "vue";
import { ElMessage, type FormInstance, type FormRules } from "element-plus";
import { reqAddOrUpdateOperatingEntity } from "@/api/operating_entity";
import type {
  OperatingEntity,
  OperatingEntitySaveRequest,
} from "@/api/operating_entity/types.ts";
import { OPERATING_ENTITY_TAXPAYER_OPTIONS } from "@/enums/operating_entity.ts";

defineOptions({ name: "OperatingEntityItem" });

const props = defineProps<{
  entity: OperatingEntity;
}>();

const emit = defineEmits<{
  success: [];
  cancel: [];
}>();

const form = ref<OperatingEntity>(JSON.parse(JSON.stringify(props.entity)));
if (!form.value.taxpayer_type) {
  form.value.taxpayer_type = "general_taxpayer";
}
const formRef = ref<FormInstance>();
const submitting = ref(false);

const rules = reactive<FormRules>({
  name: [
    {
      required: true,
      message: "请填写经营主体全称（将用于送货单与对账单抬头）",
      trigger: ["blur", "change"],
    },
    { max: 100, message: "经营主体全称不超过 100 字", trigger: ["blur", "change"] },
  ],
  short_name: [
    { max: 40, message: "主体简称不超过 40 字", trigger: ["blur", "change"] },
  ],
  code: [
    { max: 32, message: "主体编码不超过 32 个字符", trigger: ["blur", "change"] },
  ],
  unified_social_credit_identifier: [
    { max: 32, message: "统一社会信用代码/税号不超过 32 位", trigger: ["blur", "change"] },
  ],
  remark: [
    { max: 500, message: "备注不超过 500 字", trigger: ["blur", "change"] },
  ],
});

const cancel = () => {
  nextTick(() => formRef.value?.clearValidate());
  emit("cancel");
};

const submit = async () => {
  if (submitting.value) return;
  const valid = await formRef.value?.validate().catch(() => false);
  if (!valid) return;

  submitting.value = true;
  try {
    const payload: OperatingEntitySaveRequest = {
      id: form.value.id || undefined,
      code: (form.value.code || "").trim(),
      name: (form.value.name || "").trim(),
      short_name: (form.value.short_name || "").trim(),
      taxpayer_type: form.value.taxpayer_type || "general_taxpayer",
      unified_social_credit_identifier: (
        form.value.unified_social_credit_identifier || ""
      ).trim(),
      legal_representative: (form.value.legal_representative || "").trim(),
      address: (form.value.address || "").trim(),
      contact: (form.value.contact || "").trim(),
      bank_name: (form.value.bank_name || "").trim(),
      bank_account: (form.value.bank_account || "").trim(),
      is_default: Boolean(form.value.is_default),
      sort_id: Number(form.value.sort_id || 0),
      remark: (form.value.remark || "").trim(),
    };
    const res = await reqAddOrUpdateOperatingEntity(payload);
    if (res.code === 200) {
      ElMessage.success(res.msg || "保存成功");
      emit("success");
    } else {
      ElMessage.error(res.msg || "保存经营主体失败");
    }
  } finally {
    submitting.value = false;
  }
};
</script>

<template>
  <el-form
    ref="formRef"
    :model="form"
    :rules="rules"
    label-width="135px"
    class="oe-form"
  >
    <el-row :gutter="16">
      <el-col :span="24">
        <el-form-item label="经营主体全称" prop="name">
          <el-input
            v-model.trim="form.name"
            placeholder="例如：XX金属制品有限公司（用于送货单、对账单抬头）"
            clearable
          />
        </el-form-item>
      </el-col>
      <el-col :span="12">
        <el-form-item label="主体简称" prop="short_name">
          <el-input
            v-model.trim="form.short_name"
            placeholder="列表与下拉展示用，留空默认同全称"
            clearable
          />
        </el-form-item>
      </el-col>
      <el-col :span="12">
        <el-form-item label="主体编码" prop="code">
          <el-input
            v-model.trim="form.code"
            placeholder="留空自动生成（如 OE-001）"
            clearable
          />
        </el-form-item>
      </el-col>
      <el-col :span="12">
        <el-form-item label="纳税人类型" prop="taxpayer_type">
          <el-select v-model="form.taxpayer_type" style="width: 100%">
            <el-option
              v-for="item in OPERATING_ENTITY_TAXPAYER_OPTIONS"
              :key="item.value"
              :label="item.label"
              :value="item.value"
            />
          </el-select>
        </el-form-item>
      </el-col>
      <el-col :span="12">
        <el-form-item label="税号/信用代码" prop="unified_social_credit_identifier">
          <el-input
            v-model.trim="form.unified_social_credit_identifier"
            placeholder="统一社会信用代码/纳税人识别号"
            clearable
          />
        </el-form-item>
      </el-col>
      <el-col :span="12">
        <el-form-item label="法定代表人" prop="legal_representative">
          <el-input v-model.trim="form.legal_representative" placeholder="选填" clearable />
        </el-form-item>
      </el-col>
      <el-col :span="12">
        <el-form-item label="联系电话" prop="contact">
          <el-input v-model.trim="form.contact" placeholder="选填" clearable />
        </el-form-item>
      </el-col>
      <el-col :span="24">
        <el-form-item label="注册/办公地址" prop="address">
          <el-input v-model.trim="form.address" placeholder="选填" clearable />
        </el-form-item>
      </el-col>
      <el-col :span="12">
        <el-form-item label="开户银行" prop="bank_name">
          <el-input v-model.trim="form.bank_name" placeholder="选填" clearable />
        </el-form-item>
      </el-col>
      <el-col :span="12">
        <el-form-item label="银行账号" prop="bank_account">
          <el-input v-model.trim="form.bank_account" placeholder="选填" clearable />
        </el-form-item>
      </el-col>
      <el-col :span="12">
        <el-form-item label="排序号" prop="sort_id">
          <el-input-number v-model="form.sort_id" :min="0" :max="99999" style="width: 100%" />
        </el-form-item>
      </el-col>
      <el-col :span="12">
        <el-form-item label="默认主体" prop="is_default">
          <el-switch
            v-model="form.is_default"
            :disabled="form.id !== '' && form.is_default"
            active-text="设为默认"
            inactive-text="否"
          />
        </el-form-item>
      </el-col>
      <el-col :span="24">
        <el-form-item label="备注" prop="remark">
          <el-input
            v-model.trim="form.remark"
            type="textarea"
            :rows="2"
            placeholder="可记录适用业务线或开票说明"
          />
        </el-form-item>
      </el-col>
    </el-row>
    <div class="oe-form-actions">
      <el-button plain :disabled="submitting" @click="cancel">取消</el-button>
      <el-button type="primary" :loading="submitting" @click="submit">保存</el-button>
    </div>
  </el-form>
</template>

<style scoped lang="scss">
.oe-form {
  padding-right: 8px;
}

.oe-form-actions {
  display: flex;
  justify-content: flex-end;
  gap: 10px;
  margin-top: 8px;
}
</style>
