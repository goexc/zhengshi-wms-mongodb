<script setup lang="ts">
import { computed, reactive, ref } from "vue";
import { ElMessage, FormInstance, FormRules } from "element-plus";
import NP from "number-precision";
import dayjs from "dayjs";
import { InboundReceiptTypes } from "@/enums/inbound.ts";
import {
  reqFastInboundReceipt,
  reqInboundLatestPrices,
} from "@/api/inbound";
import type { TaxMode } from "@/api/inbound/types.ts";
import type { Material } from "@/api/material/types.ts";
import SupplierListItem from "@/components/Supplier/SupplierListItem.vue";
import CustomerListItem from "@/components/Customer/CustomerListItem.vue";
import CarrierPageItem from "@/components/Carrier/CarrierPageItem.vue";
import MaterialPickerDialog, {
  type MaterialFilterFields,
} from "@/components/Material/MaterialPickerDialog.vue";
import { beijingStartOfDayUnix } from "@/utils/time.ts";

defineOptions({ name: "FastInbound" });

const emit = defineEmits<{
  success: [];
  cancel: [];
}>();

const ossDomain = import.meta.env.VITE_OSS_DOMAIN as string;
const formRef = ref<FormInstance>();
const submitting = ref(false);

interface FastLine {
  material_id: string;
  name: string;
  model: string;
  specification: string;
  unit: string;
  quantity: number;
  price: number;
  tax_mode: TaxMode;
}

const form = reactive({
  code: "",
  type: "采购入库",
  supplier_id: "",
  customer_id: "",
  operating_entity_id: "",
  receiving_date: beijingStartOfDayUnix(),
  tax_mode: "tax_included" as TaxMode,
  carrier_id: "",
  carrier_cost: 0,
  other_cost: 0,
  annex: [] as string[],
  remark: "",
});

const lines = ref<FastLine[]>([]);
const pickerVisible = ref(false);
const materialFilter = reactive<MaterialFilterFields>({
  model: "",
  name: "",
  specification: "",
});
const selectedIds = computed(() => lines.value.map((l) => l.material_id));

const isReturn = computed(() => form.type === "退货入库");

const totalAmount = computed(() =>
  lines.value.reduce((s, r) => NP.plus(s, NP.times(Number(r.quantity || 0), Number(r.price || 0))), 0),
);
const taxableAmount = computed(() =>
  lines.value.reduce(
    (s, r) => (r.tax_mode === "tax_excluded" ? s : NP.plus(s, NP.times(Number(r.quantity || 0), Number(r.price || 0)))),
    0,
  ),
);

const rules = reactive<FormRules>({
  type: [{ required: true, message: "请选择入库类型", trigger: ["blur", "change"] }],
  supplier_id: [
    {
      validator: (_rule, value, callback) => {
        if (!isReturn.value && !String(value || "").trim()) callback(new Error("请选择供应商"));
        else callback();
      },
      trigger: ["blur", "change"],
    },
  ],
  customer_id: [
    {
      validator: (_rule, value, callback) => {
        if (isReturn.value && !String(value || "").trim()) callback(new Error("请选择客户"));
        else callback();
      },
      trigger: ["blur", "change"],
    },
  ],
  receiving_date: [
    {
      validator: (_rule, value, callback) => {
        if (!value || Number(value) <= 0) callback(new Error("请选择入库日期"));
        else if (Number(value) > dayjs().unix() + 60) callback(new Error("入库日期不能超过当前时间"));
        else callback();
      },
      trigger: ["blur", "change"],
    },
  ],
});

const handleTypeChange = () => {
  if (isReturn.value) form.supplier_id = "";
  else form.customer_id = "";
};

const applyDefaultTax = (mode?: string) => {
  const next: TaxMode = mode === "tax_excluded" ? "tax_excluded" : "tax_included";
  form.tax_mode = next;
  lines.value.forEach((l) => {
    l.tax_mode = next;
  });
};

const resetMaterialFilter = () => {
  materialFilter.model = "";
  materialFilter.name = "";
  materialFilter.specification = "";
};

const syncMaterialFilter = (next: MaterialFilterFields) => {
  materialFilter.model = next.model;
  materialFilter.name = next.name;
  materialFilter.specification = next.specification;
};

const toggleMaterial = async (target: Material) => {
  const existingIndex = lines.value.findIndex((l) => l.material_id === target.id);
  if (existingIndex >= 0) {
    lines.value.splice(existingIndex, 1);
    return;
  }
  const line: FastLine = {
    material_id: target.id,
    name: target.name,
    model: target.model,
    specification: target.specification || "",
    unit: target.unit,
    quantity: 1,
    price: 0,
    tax_mode: form.tax_mode,
  };
  lines.value.push(line);

  // 自动回填参考价
  if ((isReturn.value && form.customer_id) || (!isReturn.value && form.supplier_id)) {
    const res = await reqInboundLatestPrices({
      type: form.type,
      supplier_id: isReturn.value ? undefined : form.supplier_id,
      customer_id: isReturn.value ? form.customer_id : undefined,
      material_ids: [target.id],
    });
    const refItem = res.code === 200 ? res.data?.[0] : undefined;
    if (refItem && refItem.price > 0) {
      line.price = refItem.price;
      if (refItem.tax_mode) line.tax_mode = refItem.tax_mode;
    }
  }
};

const handleAnnexSelect = (key: string) => {
  if (key && !form.annex.includes(key)) form.annex.push(key);
};
const handleAnnexRemove = (key: string) => {
  form.annex = form.annex.filter((u) => u !== key);
};

const submit = async () => {
  if (submitting.value) return;
  const valid = await formRef.value?.validate().catch(() => false);
  if (!valid) return;
  if (lines.value.length === 0) {
    ElMessage.error("请至少添加一项入库物料");
    return;
  }
  submitting.value = true;
  try {
    const res = await reqFastInboundReceipt({
      code: form.code.trim() || undefined,
      type: form.type,
      supplier_id: isReturn.value ? undefined : form.supplier_id,
      customer_id: isReturn.value ? form.customer_id : undefined,
      operating_entity_id: form.operating_entity_id || undefined,
      receiving_date: Number(form.receiving_date),
      tax_mode: form.tax_mode,
      carrier_id: form.carrier_id || undefined,
      carrier_cost: Number(form.carrier_cost || 0),
      other_cost: Number(form.other_cost || 0),
      annex: form.annex,
      remark: form.remark.trim(),
      materials: lines.value.map((l) => ({
        material_id: l.material_id,
        quantity: Number(l.quantity),
        price: Number(l.price || 0),
        tax_mode: l.tax_mode,
      })),
    });
    if (res.code === 200) {
      ElMessage.success(res.msg || "一步入库并入账成功");
      emit("success");
    } else {
      ElMessage.error(res.msg || "提交失败");
    }
  } finally {
    submitting.value = false;
  }
};
</script>

<template>
  <div class="fast-inbound">
    <el-alert
      type="warning"
      :closable="false"
      show-icon
      class="mb-3"
      title="财务一步带价录单：保存后直接为「已核验入账」状态；采购/外协全定价自动增加供应商应付（仅计物料金额，不含第三方运费），退货全定价自动冲减客户应收。"
    />

    <el-form ref="formRef" :model="form" :rules="rules" label-width="96px" size="default">
      <el-row :gutter="16">
        <el-col :span="12">
          <el-form-item label="入库类型" prop="type">
            <el-radio-group v-model="form.type" @change="handleTypeChange">
              <el-radio-button v-for="t in InboundReceiptTypes" :key="t" :value="t" :label="t" />
            </el-radio-group>
          </el-form-item>
        </el-col>
        <el-col :span="12">
          <el-form-item label="入库日期" prop="receiving_date">
            <el-date-picker
              v-model.number="form.receiving_date"
              type="date"
              value-format="X"
              placeholder="选择入库日期"
              style="width: 100%"
            />
          </el-form-item>
        </el-col>
      </el-row>

      <el-row :gutter="16">
        <el-col :span="12">
          <SupplierListItem
            v-if="!isReturn"
            :form="form"
            @select="(s: any) => { applyDefaultTax(s?.default_tax_mode); if (s?.operating_entity_id) form.operating_entity_id = s.operating_entity_id }"
          />
          <CustomerListItem
            v-else
            :form="form"
            @select="(c: any) => { applyDefaultTax(c?.default_tax_mode); if (c?.operating_entity_id) form.operating_entity_id = c.operating_entity_id }"
          />
        </el-col>
        <el-col :span="12">
          <el-form-item label="我方交易主体">
            <OperatingEntitySelect
              v-model="form.operating_entity_id"
              :auto-select-default="true"
              placeholder="选往来单位后自动带出，可按需切换"
            />
          </el-form-item>
        </el-col>
      </el-row>

      <el-row :gutter="16">
        <el-col :span="12">
          <el-form-item label="入库单号">
            <el-input v-model.trim="form.code" placeholder="留空自动生成 I-YYYYMMDD-001" clearable />
          </el-form-item>
        </el-col>
        <el-col :span="12">
          <el-form-item label="表头计税">
            <el-checkbox
              :model-value="form.tax_mode === 'tax_included'"
              @update:model-value="(v: any) => applyDefaultTax(v ? 'tax_included' : 'tax_excluded')"
            >含税价（纳入发票差额对账池）</el-checkbox>
          </el-form-item>
        </el-col>
      </el-row>

      <el-row :gutter="16">
        <el-col :span="12">
          <CarrierPageItem :form="form" />
        </el-col>
      </el-row>

      <el-row :gutter="16">
        <el-col :span="8">
          <el-form-item label="运费(独立)">
            <el-input-number v-model="form.carrier_cost" :min="0" :precision="2" :controls="false" style="width: 100%" />
          </el-form-item>
        </el-col>
        <el-col :span="8">
          <el-form-item label="其他费用">
            <el-input-number v-model="form.other_cost" :min="0" :precision="2" :controls="false" style="width: 100%" />
          </el-form-item>
        </el-col>
        <el-col :span="8">
          <el-form-item label="合计概览">
            <span>
              物料 <b>￥{{ totalAmount.toFixed(2) }}</b>
              <span class="ml-2 text-blue-600">入票池 ￥{{ taxableAmount.toFixed(2) }}</span>
            </span>
          </el-form-item>
        </el-col>
      </el-row>

      <el-form-item label="入库物料">
        <div style="width: 100%">
          <div class="filter-bar">
            <div class="filter-field">
              <span class="filter-label">型号</span>
              <el-input
                v-model.trim="materialFilter.model"
                clearable
                placeholder="请填写型号"
                style="width: 155px"
                @keyup.enter="pickerVisible = true"
              />
            </div>
            <div class="filter-field">
              <span class="filter-label">名称</span>
              <el-input
                v-model.trim="materialFilter.name"
                clearable
                placeholder="请填写名称"
                style="width: 155px"
                @keyup.enter="pickerVisible = true"
              />
            </div>
            <div class="filter-field">
              <span class="filter-label">规格</span>
              <el-input
                v-model.trim="materialFilter.specification"
                clearable
                placeholder="请填写规格"
                style="width: 155px"
                @keyup.enter="pickerVisible = true"
              />
            </div>
            <el-button type="primary" icon="Search" @click="pickerVisible = true">查询选货</el-button>
            <el-button icon="RefreshRight" @click="resetMaterialFilter">重置</el-button>
            <el-text type="info" size="small" class="count-text">已选 {{ lines.length }} 项</el-text>
          </div>

          <el-table :data="lines" border stripe size="small" max-height="280">
            <template #empty>
              <el-empty description="暂未选择入库物料，请在上方输入型号、名称或规格后点击「查询选货」" :image-size="56" />
            </template>
            <el-table-column type="index" label="#" width="46" align="center" />
            <el-table-column label="型号" prop="model" min-width="120" />
            <el-table-column label="名称" prop="name" min-width="140" />
            <el-table-column label="规格" prop="specification" min-width="110" />
            <el-table-column label="实收数量" width="145" align="center">
              <template #default="{ row }">
                <el-input-number v-model="row.quantity" :controls="false" :precision="3" :min="0.001" size="small" style="width: 90px" />
                <span class="ml-1">{{ row.unit }}</span>
              </template>
            </el-table-column>
            <el-table-column label="单价" width="135" align="center">
              <template #default="{ row }">
                <el-input-number v-model="row.price" :controls="false" :precision="3" :min="0" size="small" style="width: 105px" />
              </template>
            </el-table-column>
            <el-table-column label="含税" width="76" align="center">
              <template #default="{ row }">
                <el-checkbox
                  :model-value="row.tax_mode === 'tax_included'"
                  @update:model-value="(v: any) => (row.tax_mode = v ? 'tax_included' : 'tax_excluded')"
                />
              </template>
            </el-table-column>
            <el-table-column label="小计" width="105" align="right">
              <template #default="{ row }">
                ￥{{ NP.times(Number(row.quantity || 0), Number(row.price || 0)).toFixed(2) }}
              </template>
            </el-table-column>
            <el-table-column label="操作" width="60" align="center">
              <template #default="{ $index }">
                <el-button type="danger" link size="small" @click="lines.splice($index, 1)">删</el-button>
              </template>
            </el-table-column>
          </el-table>
        </div>
      </el-form-item>

      <el-form-item label="送货单附件">
        <div style="width: 100%">
          <ImageUpload
            scope="inbound_receipt"
            title="上传送货单/退货单照片"
            :multiple="true"
            :limit="10"
            :urls="form.annex"
            @select="handleAnnexSelect"
            @remove="handleAnnexRemove"
          />
          <div v-if="form.annex.length > 0" class="thumb-grid">
            <div v-for="(img, idx) in form.annex" :key="img" class="thumb-card">
              <el-image
                :src="img.endsWith('.svg') ? `${ossDomain}${img}` : `${ossDomain}${img}_148x148`"
                :preview-src-list="form.annex.map((u) => `${ossDomain}${u}`)"
                :initial-index="idx"
                preview-teleported
                fit="cover"
                class="thumb-img"
              />
              <el-button type="danger" icon="Delete" circle size="small" class="thumb-del" @click="handleAnnexRemove(img)" />
            </div>
          </div>
        </div>
      </el-form-item>

      <el-form-item label="备注">
        <el-input v-model.trim="form.remark" type="textarea" :rows="2" maxlength="500" show-word-limit />
      </el-form-item>
    </el-form>

    <div class="footer-actions">
      <el-button @click="emit('cancel')">取消</el-button>
      <el-button type="primary" :loading="submitting" @click="submit">确认录单并入账</el-button>
    </div>

    <MaterialPickerDialog
      v-model="pickerVisible"
      :selected-ids="selectedIds"
      :initial-filters="materialFilter"
      title="查询并选择入库物料（自动带出参考价）"
      :elderly="false"
      @toggle="toggleMaterial"
      @update:filters="syncMaterialFilter"
    />
  </div>
</template>

<style scoped lang="scss">
.fast-inbound {
  .filter-bar {
    display: flex;
    flex-wrap: wrap;
    gap: 10px;
    align-items: center;
    padding: 10px 12px;
    margin-bottom: 10px;
    background-color: var(--zs-surface-subtle);
    border: 1px solid var(--zs-border);
    border-radius: var(--zs-radius-sm);
  }

  .filter-field {
    display: inline-flex;
    gap: 6px;
    align-items: center;
  }

  .filter-label {
    font-size: 13px;
    color: var(--zs-ink-secondary);
    white-space: nowrap;
  }

  .count-text {
    margin-left: auto;
  }

  .thumb-grid {
    display: flex;
    flex-wrap: wrap;
    gap: 10px;
    margin-top: 8px;
  }

  .thumb-card {
    position: relative;
    width: 78px;
    height: 78px;
    overflow: hidden;
    border: 1px solid var(--zs-border);
    border-radius: var(--zs-radius-sm);
  }

  .thumb-img {
    width: 100%;
    height: 100%;
  }

  .thumb-del {
    position: absolute;
    top: 2px;
    right: 2px;
  }

  .footer-actions {
    display: flex;
    gap: 10px;
    justify-content: flex-end;
    padding-top: 12px;
    margin-top: 12px;
    border-top: 1px solid var(--zs-border);
  }
}
</style>
