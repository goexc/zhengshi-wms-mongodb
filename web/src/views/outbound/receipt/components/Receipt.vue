<script setup lang="ts">
import { computed, onMounted, reactive, ref } from "vue";
import { ElMessage, FormInstance, FormRules } from "element-plus";
import {
  reqOutboundOrderMaterials,
  reqReceiptOutboundOrder,
} from "@/api/outbound";
import type {
  OutboundOrder,
  OutboundOrderReceiptRequest,
} from "@/api/outbound/types.ts";
import { reqMaterials } from "@/api/material";
import type { Material } from "@/api/material/types.ts";
import {
  DateFormat,
  beijingStartOfDayUnix,
  parseBeijingDateStartUnix,
} from "@/utils/time.ts";
import dayjs from "dayjs";

defineOptions({
  name: "Receipt",
});

const props = defineProps<{
  order: OutboundOrder;
}>();
const emit = defineEmits<{
  success: [];
  cancel: [];
}>();

const oss_domain = ref<string>(import.meta.env.VITE_OSS_DOMAIN);
const loading = ref(false);
const submitting = ref(false);
const formRef = ref<FormInstance>();

interface ActualLine {
  material_id: string;
  name: string;
  model: string;
  specification: string;
  unit: string;
  planned_quantity: number;
  quantity?: number;
}

const form = reactive<{
  receipt_time: number;
  annex: string[];
  delivery_has_mark: boolean;
  delivery_remark: string;
}>({
  receipt_time: beijingStartOfDayUnix(),
  annex: [],
  delivery_has_mark: false,
  delivery_remark: "",
});

const receiptDateYmd = computed<string>({
  get: () => (form.receipt_time > 0 ? DateFormat(form.receipt_time) : ""),
  set: (ymd: string) => {
    form.receipt_time = ymd ? parseBeijingDateStartUnix(ymd) : 0;
  },
});

const lines = ref<ActualLine[]>([]);
const searchLoading = ref(false);
const searchOptions = ref<Material[]>([]);
const addMaterialId = ref("");

const hasAnyChange = computed(() => {
  const baseline = props.order.dispatch_materials || [];
  if (baseline.length === 0) return false;
  if (baseline.length !== lines.value.length) return true;
  const map = new Map(baseline.map((b) => [b.material_id, b.quantity]));
  return lines.value.some((l) => {
    const q = map.get(l.material_id);
    return q === undefined || l.quantity == null || Math.abs(q - Number(l.quantity)) > 1e-6;
  });
});

const rules = reactive<FormRules>({
  receipt_time: [
    { required: true, message: "请选择签收日期", trigger: ["blur", "change"] },
    {
      validator: (_rule, value, callback) => {
        if (typeof value !== "number" || value <= 0) {
          callback(new Error("请选择签收日期"));
        } else if (value > dayjs().unix()) {
          callback(new Error("签收日期不能超过当前时间"));
        } else {
          callback();
        }
      },
      trigger: ["blur", "change"],
    },
  ],
});

const handleSelect = (image: string) => {
  if (!form.annex.includes(image)) {
    form.annex.push(image);
  }
};

const handleRemove = (image: string) => {
  form.annex = form.annex.filter((item) => item !== image);
};

async function searchMaterials(query: string) {
  searchLoading.value = true;
  try {
    const kw = query.trim();
    const res = await reqMaterials({
      page: 1,
      size: 20,
      name: "",
      image: "",
      model: kw,
      material: "",
      specification: "",
      surface_treatment: "",
      strength_grade: "",
    });
    if (res.code === 200) {
      searchOptions.value = res.data.list || [];
    }
  } finally {
    searchLoading.value = false;
  }
}

function appendLine(materialId: string) {
  const m = searchOptions.value.find((item) => item.id === materialId);
  addMaterialId.value = "";
  if (!m) return;
  if (lines.value.some((l) => l.material_id === m.id)) {
    ElMessage.warning("该物料已在实交明细中");
    return;
  }
  lines.value.push({
    material_id: m.id,
    name: m.name,
    model: m.model,
    specification: m.specification,
    unit: m.unit,
    planned_quantity: 0,
    quantity: undefined,
  });
}

function removeLine(index: number) {
  lines.value.splice(index, 1);
}

const handleSubmit = async () => {
  if (submitting.value) return;
  const valid = await formRef.value?.validate().catch(() => false);
  if (!valid) return;
  if (lines.value.length === 0) {
    ElMessage.warning("实交物料明细不能为空");
    return;
  }
  for (let i = 0; i < lines.value.length; i++) {
    const line = lines.value[i];
    const qty = Number(line.quantity);
    if (line.quantity == null || !Number.isFinite(qty) || qty <= 0) {
      ElMessage.warning(
        line.quantity == null
          ? `请填写第 ${i + 1} 行「${line.name}」的实交数量`
          : `第 ${i + 1} 行「${line.name}」实交数量必须大于 0`,
      );
      return;
    }
  }

  submitting.value = true;
  try {
    const payload: OutboundOrderReceiptRequest = {
      code: props.order.code,
      revision_no: props.order.revision_no || 0,
      receipt_time: Number(form.receipt_time),
      annex: form.annex,
      materials: lines.value.map((l) => ({
        material_id: l.material_id,
        quantity: Number(l.quantity),
      })),
      delivery_has_mark: form.delivery_has_mark,
      delivery_remark: form.delivery_remark.trim(),
    };
    const res = await reqReceiptOutboundOrder(payload);
    if (res.code === 200) {
      ElMessage.success(res.msg || "签收成功，已流转至财务待核价");
      emit("success");
    } else {
      ElMessage.error(res.msg || "签收失败");
    }
  } finally {
    submitting.value = false;
  }
};

onMounted(async () => {
  loading.value = true;
  try {
    form.annex = [...(props.order.annex || [])];
    form.delivery_has_mark = Boolean(props.order.delivery_has_mark);
    form.delivery_remark = props.order.delivery_remark || "";
    const plannedMap = new Map(
      (props.order.dispatch_materials || []).map((d) => [d.material_id, d.quantity]),
    );
    const res = await reqOutboundOrderMaterials({ order_code: props.order.code });
    if (res.code === 200) {
      lines.value = (res.data || []).map((m) => ({
        material_id: m.material_id,
        name: m.name,
        model: m.model,
        specification: m.specification,
        unit: m.unit,
        planned_quantity: plannedMap.get(m.material_id) ?? m.quantity,
        quantity: m.quantity,
      }));
    }
  } finally {
    loading.value = false;
  }
});
</script>

<template>
  <div v-loading="loading">
    <el-alert
      v-if="order.reject_reason"
      type="error"
      :closable="false"
      show-icon
      class="mb-3"
      :title="`财务退回重签原因：${order.reject_reason}`"
    />

    <el-form ref="formRef" :model="form" :rules="rules" label-width="96px" size="default">
      <el-row :gutter="16">
        <el-col :span="12">
          <el-form-item label="送货单号">
            <el-text tag="b">{{ order.code }}</el-text>
            <el-tag size="small" class="ml-2">{{ order.customer_name }}</el-tag>
          </el-form-item>
        </el-col>
        <el-col :span="12">
          <el-form-item label="签收日期" prop="receipt_time">
            <el-date-picker
              v-model="receiptDateYmd"
              type="date"
              placeholder="请选择签收日期"
              value-format="YYYY-MM-DD"
              style="width: 100%"
            />
          </el-form-item>
        </el-col>
      </el-row>

      <el-form-item label="实交明细">
        <div style="width: 100%">
          <div class="table-toolbar">
            <span class="tip-text">
              如有现场增减或数量调整请直接修改
              <el-tag v-if="hasAnyChange" type="warning" size="small" class="ml-2">已检测到现场数量/物料变动</el-tag>
            </span>
            <el-select
              v-model="addMaterialId"
              filterable
              remote
              clearable
              size="small"
              style="width: 240px"
              placeholder="现场临时补加物料（按型号搜）"
              :remote-method="searchMaterials"
              :loading="searchLoading"
              @change="appendLine"
            >
              <el-option
                v-for="m in searchOptions"
                :key="m.id"
                :value="m.id"
                :label="`${m.model || m.name} / ${m.name}`"
              />
            </el-select>
          </div>
          <el-table :data="lines" border stripe size="small" max-height="280">
            <el-table-column type="index" label="#" width="46" align="center" />
            <el-table-column label="型号" prop="model" min-width="130" />
            <el-table-column label="物料名称" prop="name" min-width="130" />
            <el-table-column label="规格" prop="specification" min-width="110" />
            <el-table-column label="原发数量" width="95" align="center">
              <template #default="{ row }">
                <span v-if="row.planned_quantity > 0">{{ row.planned_quantity }} {{ row.unit }}</span>
                <el-tag v-else size="small" type="success">现场新增</el-tag>
              </template>
            </el-table-column>
            <el-table-column label="实交数量" width="165" align="center">
              <template #default="{ row }">
                <QuantityInput
                  v-model="row.quantity"
                  :controls="false"
                  :min="0.001"
                  size="small"
                  style="width: 105px"
                />
                <span class="ml-1">{{ row.unit }}</span>
              </template>
            </el-table-column>
            <el-table-column label="操作" width="66" align="center">
              <template #default="{ $index }">
                <el-button type="danger" link size="small" @click="removeLine($index)">删除</el-button>
              </template>
            </el-table-column>
          </el-table>
        </div>
      </el-form-item>

      <el-form-item label="签字回单">
        <div style="width: 100%">
          <ImageUpload
            scope="outbound_receipt"
            title="上传客户签字回单照片"
            :multiple="true"
            :limit="10"
            :urls="form.annex"
            @select="handleSelect"
            @remove="handleRemove"
          />
          <div v-if="form.annex.length > 0" class="thumb-grid">
            <div v-for="(img, idx) in form.annex" :key="idx" class="thumb-card">
              <el-image
                :src="img.endsWith('.svg') ? `${oss_domain}${img}` : `${oss_domain}${img}_148x148`"
                :preview-src-list="form.annex.map((u) => `${oss_domain}${u}`)"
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
                @click="handleRemove(img)"
              />
            </div>
          </div>
        </div>
      </el-form-item>

      <el-form-item label="涂改提醒">
        <el-checkbox v-model="form.delivery_has_mark">
          纸质送货单上有现场涂改/手写批注，请财务重点对照回单照片核对
        </el-checkbox>
      </el-form-item>

      <el-form-item label="交付备注">
        <el-input
          v-model.trim="form.delivery_remark"
          placeholder="选填，例如：客户退回 2 件或更换型号说明"
          maxlength="500"
        />
      </el-form-item>
    </el-form>

    <div class="footer-bar">
      <el-button @click="emit('cancel')">取消</el-button>
      <el-button type="primary" icon="Stamp" :loading="submitting" @click="handleSubmit">
        确认签收并提交财务核价
      </el-button>
    </div>
  </div>
</template>

<style scoped lang="scss">
.mb-3 {
  margin-bottom: 12px;
}

.ml-1 {
  margin-left: 4px;
}

.ml-2 {
  margin-left: 8px;
}

.table-toolbar {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 8px;
}

.tip-text {
  font-size: 12px;
  color: #606266;
}

.thumb-grid {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
  margin-top: 10px;
}

.thumb-card {
  position: relative;
  width: 110px;
  height: 110px;
  overflow: hidden;
  border: 1px solid #dcdfe6;
  border-radius: 6px;
}

.thumb-img {
  width: 100%;
  height: 100%;
}

.thumb-del {
  position: absolute;
  top: 4px;
  right: 4px;
}

.footer-bar {
  display: flex;
  gap: 10px;
  justify-content: flex-end;
  margin-top: 14px;
}
</style>
