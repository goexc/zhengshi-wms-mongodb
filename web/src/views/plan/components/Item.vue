<script setup lang="ts">
import { computed, reactive, ref } from "vue";
import { ElMessage } from "element-plus";
import type { FormInstance, FormRules } from "element-plus";
import { reqAddPlan, reqUpdatePlan } from "@/api/plan";
import type { Plan, PlanAddRequest } from "@/api/plan/types.ts";
import { PLAN_TYPE_OPTIONS } from "@/enums/plan.ts";
import { DateFormat, beijingStartOfDayUnix } from "@/utils/time.ts";
import CustomerPageItem from "@/components/Customer/CustomerPageItem.vue";
import SupplierPageItem from "@/components/Supplier/SupplierPageItem.vue";
import MaterialPageItem from "@/components/Material/MaterialPageItem.vue";

const props = defineProps<{
  plan: Plan;
}>();

const emit = defineEmits<{
  (e: "success"): void;
  (e: "cancel"): void;
}>();

const isEdit = computed(() => props.plan.id.trim().length > 0);
const formRef = ref<FormInstance>();
const submitting = ref(false);

const form = ref<PlanAddRequest>({
  id: props.plan.id || "",
  type: props.plan.type || "采购计划",
  customer_id: props.plan.customer_id || "",
  supplier_id: props.plan.supplier_id || "",
  material_id: props.plan.material_id || "",
  material_quantity: props.plan.material_quantity || 1,
  deadline: props.plan.deadline
    ? DateFormat(props.plan.deadline)
    : DateFormat(beijingStartOfDayUnix()),
});

const rules = reactive<FormRules<PlanAddRequest>>({
  type: [{ required: true, message: "请选择计划类型", trigger: ["blur", "change"] }],
  material_id: [{ required: true, message: "请选择关联物料", trigger: ["blur", "change"] }],
  material_quantity: [
    { required: true, message: "请输入计划数量", trigger: ["blur", "change"] },
    {
      validator: (_rule, value: number, callback) => {
        if (!Number.isFinite(Number(value)) || Number(value) <= 0) {
          callback(new Error("计划数量必须大于 0"));
          return;
        }
        callback();
      },
      trigger: ["blur", "change"],
    },
  ],
  deadline: [{ required: true, message: "请选择截止日期", trigger: ["blur", "change"] }],
});

const handleTypeChange = () => {
  if (form.value.type === "采购计划") {
    form.value.customer_id = "";
  } else {
    form.value.supplier_id = "";
  }
};

const submit = async () => {
  const valid = await formRef.value?.validate().catch(() => false);
  if (!valid) return;
  submitting.value = true;
  try {
    const res = isEdit.value
      ? await reqUpdatePlan({
          id: form.value.id,
          material_quantity: Number(form.value.material_quantity),
          deadline: (form.value.deadline || "").trim(),
        })
      : await reqAddPlan({
          ...form.value,
          material_quantity: Number(form.value.material_quantity),
          deadline: (form.value.deadline || "").trim(),
        });
    if (res.code === 200) {
      ElMessage.success(res.msg || "保存成功");
      emit("success");
    } else {
      ElMessage.error(res.msg || "保存失败");
    }
  } finally {
    submitting.value = false;
  }
};
</script>

<template>
  <el-form ref="formRef" :model="form" :rules="rules" label-width="100px">
    <el-form-item label="计划类型" prop="type">
      <el-radio-group v-model="form.type" :disabled="isEdit" @change="handleTypeChange">
        <el-radio-button
          v-for="opt in PLAN_TYPE_OPTIONS"
          :key="opt.value"
          :value="opt.value"
        >
          {{ opt.label }}
        </el-radio-button>
      </el-radio-group>
    </el-form-item>

    <template v-if="!isEdit">
      <SupplierPageItem v-if="form.type === '采购计划'" :form="form" />
      <CustomerPageItem v-else :form="form" />
      <MaterialPageItem :form="form" />
    </template>
    <template v-else>
      <el-form-item label="关联物料">
        <span>
          {{ props.plan.material_name }}
          <span v-if="props.plan.material_model">（{{ props.plan.material_model }}）</span>
        </span>
      </el-form-item>
      <el-form-item v-if="props.plan.supplier_name" label="供应商">
        <span>{{ props.plan.supplier_name }}</span>
      </el-form-item>
      <el-form-item v-if="props.plan.customer_name" label="客户">
        <span>{{ props.plan.customer_name }}</span>
      </el-form-item>
    </template>

    <el-form-item label="计划数量" prop="material_quantity">
      <QuantityInput
        v-model="form.material_quantity"
        :min="0.001"
        :step="1"
        controls-position="right"
        style="width: 220px"
      />
    </el-form-item>

    <el-form-item label="截止日期" prop="deadline">
      <el-date-picker
        v-model="form.deadline"
        type="date"
        value-format="YYYY-MM-DD"
        placeholder="请选择截止日期"
        style="width: 220px"
      />
    </el-form-item>

    <div class="dialog-footer">
      <el-button @click="emit('cancel')">取消</el-button>
      <el-button type="primary" :loading="submitting" @click="submit">保存</el-button>
    </div>
  </el-form>
</template>

<style scoped lang="scss">
.dialog-footer {
  display: flex;
  gap: 10px;
  justify-content: flex-end;
  margin-top: 16px;
}
</style>
