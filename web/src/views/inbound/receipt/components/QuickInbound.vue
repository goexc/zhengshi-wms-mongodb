<script setup lang="ts">
import { computed, onMounted, reactive, ref } from "vue";
import { ElMessage, FormInstance, FormRules } from "element-plus";
import dayjs from "dayjs";
import { InboundReceiptTypes } from "@/enums/inbound.ts";
import {
  reqAddInboundReceipt,
  reqUpdateInboundReceipt,
} from "@/api/inbound";
import type { InboundReceipt } from "@/api/inbound/types.ts";
import type { Material } from "@/api/material/types.ts";
import SupplierListItem from "@/components/Supplier/SupplierListItem.vue";
import CustomerListItem from "@/components/Customer/CustomerListItem.vue";
import MaterialPickerDialog, {
  type MaterialFilterFields,
} from "@/components/Material/MaterialPickerDialog.vue";
import { beijingStartOfDayUnix } from "@/utils/time.ts";

defineOptions({ name: "QuickInbound" });

const props = defineProps<{
  mode: "add" | "edit";
  receipt?: InboundReceipt;
}>();

const emit = defineEmits<{
  success: [];
  cancel: [];
}>();

const ossDomain = import.meta.env.VITE_OSS_DOMAIN as string;
const formRef = ref<FormInstance>();
const submitting = ref(false);

interface SimpleLine {
  material_id: string;
  name: string;
  model: string;
  specification: string;
  unit: string;
  quantity: number;
}

const form = reactive({
  id: "",
  revision_no: 0,
  code: "",
  type: "采购入库",
  supplier_id: "",
  customer_id: "",
  operating_entity_id: "",
  receiving_date: beijingStartOfDayUnix(),
  annex: [] as string[],
  remark: "",
});

const lines = ref<SimpleLine[]>([]);
const pickerVisible = ref(false);
const materialFilter = reactive<MaterialFilterFields>({
  model: "",
  name: "",
  specification: "",
});

const isReturn = computed(() => form.type === "退货入库");
const selectedIds = computed(() => lines.value.map((l) => l.material_id));

const rules = reactive<FormRules>({
  type: [{ required: true, message: "请选择入库类型", trigger: ["blur", "change"] }],
  supplier_id: [
    {
      validator: (_rule, value, callback) => {
        if (!isReturn.value && !String(value || "").trim()) {
          callback(new Error("请选择供应商"));
        } else {
          callback();
        }
      },
      trigger: ["blur", "change"],
    },
  ],
  customer_id: [
    {
      validator: (_rule, value, callback) => {
        if (isReturn.value && !String(value || "").trim()) {
          callback(new Error("请选择客户"));
        } else {
          callback();
        }
      },
      trigger: ["blur", "change"],
    },
  ],
  receiving_date: [
    {
      validator: (_rule, value, callback) => {
        if (!value || Number(value) <= 0) {
          callback(new Error("请选择入库日期"));
        } else if (Number(value) > dayjs().unix() + 60) {
          callback(new Error("入库日期不能超过当前时间"));
        } else {
          callback();
        }
      },
      trigger: ["blur", "change"],
    },
  ],
});

const handleTypeChange = () => {
  if (isReturn.value) {
    form.supplier_id = "";
  } else {
    form.customer_id = "";
  }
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

const toggleMaterial = (target: Material) => {
  const idx = lines.value.findIndex((l) => l.material_id === target.id);
  if (idx >= 0) {
    lines.value.splice(idx, 1);
    return;
  }
  lines.value.push({
    material_id: target.id,
    name: target.name,
    model: target.model,
    specification: target.specification || "",
    unit: target.unit,
    quantity: 1,
  });
};

const removeLine = (index: number) => {
  lines.value.splice(index, 1);
};

const handleAnnexSelect = (key: string) => {
  if (key && !form.annex.includes(key)) {
    form.annex.push(key);
  }
};

const handleAnnexRemove = (key: string) => {
  form.annex = form.annex.filter((u) => u !== key);
};

const submit = async () => {
  if (submitting.value) return;
  const valid = await formRef.value?.validate().catch(() => false);
  if (!valid) return;
  if (lines.value.length === 0) {
    ElMessage.error("请至少添加一项实收入库物料");
    return;
  }
  const invalidQty = lines.value.find((l) => !Number.isFinite(Number(l.quantity)) || Number(l.quantity) <= 0);
  if (invalidQty) {
    ElMessage.error(`物料「${invalidQty.name}」实收数量必须大于 0`);
    return;
  }

  submitting.value = true;
  try {
    const materialsPayload = lines.value.map((l) => ({
      material_id: l.material_id,
      quantity: Number(l.quantity),
    }));
    if (props.mode === "edit") {
      const res = await reqUpdateInboundReceipt({
        id: form.id,
        revision_no: form.revision_no,
        type: form.type,
        supplier_id: isReturn.value ? undefined : form.supplier_id,
        customer_id: isReturn.value ? form.customer_id : undefined,
        operating_entity_id: form.operating_entity_id || undefined,
        receiving_date: Number(form.receiving_date),
        materials: materialsPayload,
        annex: form.annex,
        remark: form.remark.trim(),
      });
      if (res.code === 200) {
        ElMessage.success(res.msg || "修改成功");
        emit("success");
      } else {
        ElMessage.error(res.msg || "修改失败");
      }
    } else {
      const res = await reqAddInboundReceipt({
        code: form.code.trim() || undefined,
        type: form.type,
        supplier_id: isReturn.value ? undefined : form.supplier_id,
        customer_id: isReturn.value ? form.customer_id : undefined,
        operating_entity_id: form.operating_entity_id || undefined,
        receiving_date: Number(form.receiving_date),
        materials: materialsPayload,
        annex: form.annex,
        remark: form.remark.trim(),
      });
      if (res.code === 200) {
        ElMessage.success(res.msg || `入库单 ${res.data?.code || ""} 登记成功`);
        emit("success");
      } else {
        ElMessage.error(res.msg || "入库登记失败");
      }
    }
  } finally {
    submitting.value = false;
  }
};

onMounted(() => {
  if (props.mode === "edit" && props.receipt) {
    form.id = props.receipt.id;
    form.revision_no = props.receipt.revision_no || 0;
    form.code = props.receipt.code || "";
    form.type = props.receipt.type || "采购入库";
    form.supplier_id = props.receipt.supplier_id || "";
    form.customer_id = props.receipt.customer_id || "";
    form.operating_entity_id = props.receipt.operating_entity_id || "";
    form.receiving_date = props.receipt.receiving_date || beijingStartOfDayUnix();
    form.annex = [...(props.receipt.annex || [])];
    form.remark = props.receipt.remark || "";
    lines.value = (props.receipt.materials || []).map((m) => ({
      material_id: m.id,
      name: m.name,
      model: m.model,
      specification: m.specification || "",
      unit: m.unit,
      quantity: Number(m.quantity || m.actual_quantity || m.estimated_quantity || 0),
    }));
  }
});
</script>

<template>
  <div class="quick-inbound">
    <el-alert
      v-if="mode === 'edit' && receipt?.reject_reason"
      type="error"
      :closable="false"
      show-icon
      class="mb-3"
      :title="`财务退回原因：${receipt.reject_reason}`"
      description="核对实收数量或送货单附件并保存后，单据将重新进入财务待核价队列。"
    />
    <el-alert
      v-else
      type="info"
      :closable="false"
      show-icon
      class="mb-3"
      title="仓库一步入库（无价、免选仓位）：填写实际到货数量并上传供应商送货单/退货单照片，保存后自动进入财务待核价队列。"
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
              placeholder="选择实际入库日期"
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
            @select="(s: any) => { if (s?.operating_entity_id) form.operating_entity_id = s.operating_entity_id }"
          />
          <CustomerListItem
            v-else
            :form="form"
            @select="(c: any) => { if (c?.operating_entity_id) form.operating_entity_id = c.operating_entity_id }"
          />
        </el-col>
        <el-col :span="12">
          <el-form-item label="我方交易主体">
            <OperatingEntitySelect
              v-model="form.operating_entity_id"
              :auto-select-default="mode !== 'edit'"
              :fallback-name="receipt?.operating_entity_name || receipt?.operating_entity_short_name"
              placeholder="选往来单位后自动带出，可按需切换"
            />
          </el-form-item>
        </el-col>
      </el-row>

      <el-row :gutter="16">
        <el-col :span="12">
          <el-form-item label="入库单号">
            <el-input
              v-model.trim="form.code"
              :disabled="mode === 'edit'"
              placeholder="留空自动生成 I-YYYYMMDD-001"
              clearable
            />
          </el-form-item>
        </el-col>
      </el-row>

      <!-- 实收入库明细 -->
      <el-form-item label="实收物料">
        <div style="width: 100%">
          <div class="filter-bar">
            <div class="filter-field">
              <span class="filter-label">型号</span>
              <el-input
                v-model.trim="materialFilter.model"
                size="default"
                clearable
                placeholder="请填写型号"
                style="width: 160px"
                @keyup.enter="pickerVisible = true"
              />
            </div>
            <div class="filter-field">
              <span class="filter-label">名称</span>
              <el-input
                v-model.trim="materialFilter.name"
                size="default"
                clearable
                placeholder="请填写名称"
                style="width: 160px"
                @keyup.enter="pickerVisible = true"
              />
            </div>
            <div class="filter-field">
              <span class="filter-label">规格</span>
              <el-input
                v-model.trim="materialFilter.specification"
                size="default"
                clearable
                placeholder="请填写规格"
                style="width: 160px"
                @keyup.enter="pickerVisible = true"
              />
            </div>
            <el-button type="primary" icon="Search" @click="pickerVisible = true">查询选货</el-button>
            <el-button icon="RefreshRight" @click="resetMaterialFilter">重置</el-button>
            <el-text type="info" size="small" class="count-text">已选 {{ lines.length }} 项物料</el-text>
          </div>
          <el-table :data="lines" border stripe size="small" max-height="300">
            <template #empty>
              <el-empty description="暂未选择实收物料，请在上方输入型号、名称或规格后点击「查询选货」" :image-size="56" />
            </template>
            <el-table-column type="index" label="#" width="50" align="center" />
            <el-table-column label="型号" prop="model" min-width="140" />
            <el-table-column label="物料名称" prop="name" min-width="150" />
            <el-table-column label="规格" prop="specification" min-width="110" />
            <el-table-column label="实收数量" width="180" align="center">
              <template #default="{ row }">
                <el-input-number
                  v-model="row.quantity"
                  :controls="false"
                  :precision="3"
                  :min="0.001"
                  size="small"
                  style="width: 115px"
                />
                <span class="ml-1">{{ row.unit }}</span>
              </template>
            </el-table-column>
            <el-table-column label="操作" width="70" align="center">
              <template #default="{ $index }">
                <el-button type="danger" link size="small" @click="removeLine($index)">删除</el-button>
              </template>
            </el-table-column>
          </el-table>
        </div>
      </el-form-item>

      <!-- 送货单拍照附件 -->
      <el-form-item label="送货单附件">
        <div style="width: 100%">
          <ImageUpload
            scope="inbound_receipt"
            title="上传供应商送货单/退货单照片"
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
              <el-button
                type="danger"
                icon="Delete"
                circle
                size="small"
                class="thumb-del"
                @click="handleAnnexRemove(img)"
              />
            </div>
          </div>
        </div>
      </el-form-item>

      <el-form-item label="备注">
        <el-input
          v-model.trim="form.remark"
          type="textarea"
          :rows="2"
          maxlength="500"
          show-word-limit
          placeholder="可选，如车牌号、送货单号、异常说明"
        />
      </el-form-item>
    </el-form>

    <div class="footer-actions">
      <el-button @click="emit('cancel')">取消</el-button>
      <el-button type="primary" :loading="submitting" @click="submit">
        {{ mode === "edit" ? "保存修改" : "确认入库并提交核价" }}
      </el-button>
    </div>

    <MaterialPickerDialog
      v-model="pickerVisible"
      :selected-ids="selectedIds"
      :initial-filters="materialFilter"
      title="查询并选择入库物料"
      :elderly="false"
      @toggle="toggleMaterial"
      @update:filters="syncMaterialFilter"
    />
  </div>
</template>

<style scoped lang="scss">
.quick-inbound {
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
    width: 84px;
    height: 84px;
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
