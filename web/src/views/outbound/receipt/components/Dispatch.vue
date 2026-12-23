<script setup lang="ts">
import { computed, onMounted, reactive, ref, watch } from "vue";
import { ElMessage, FormInstance, FormRules } from "element-plus";
import { CustomerOutbondReceiptTypes } from "@/enums/outbound.ts";
import {
  reqDispatchOutboundOrder,
  reqOutboundCustomerMaterials,
  reqOutboundOrderMaterials,
  reqOutboundOrders,
  reqUpdateDispatchOutboundOrder,
} from "@/api/outbound";
import type {
  OutboundCustomerMaterialItem,
  OutboundOrder,
} from "@/api/outbound/types.ts";
import { reqMaterials } from "@/api/material";
import type { Material } from "@/api/material/types.ts";
import CustomerListItem from "@/components/Customer/CustomerListItem.vue";
import OrderQrCode from "./OrderQrCode.vue";
import { beijingStartOfDayUnix, DateFormat } from "@/utils/time.ts";

defineOptions({ name: "OutboundDispatch" });

const props = defineProps<{
  order?: OutboundOrder | null;
}>();

const emit = defineEmits<{
  success: [payload: { code: string; print: boolean }];
  cancel: [];
}>();

const isEdit = computed(() => Boolean(props.order && props.order.code));
const formRef = ref<FormInstance>();
const submitting = ref(false);
const loadingInit = ref(false);

interface DispatchRow {
  material_id: string;
  name: string;
  model: string;
  specification: string;
  unit: string;
  quantity: number;
}

const form = reactive({
  code: "",
  type: "销售出库",
  customer_id: "",
  departure_time: beijingStartOfDayUnix(),
  remark: "",
});
const rows = ref<DispatchRow[]>([]);

// 客户常购物料（无单价）
const customerMaterials = ref<OutboundCustomerMaterialItem[]>([]);
const customerMaterialsLoading = ref(false);
const customerKeyword = ref("");
const filteredCustomerMaterials = computed(() => {
  const kw = customerKeyword.value.trim().toLowerCase();
  if (!kw) return customerMaterials.value;
  return customerMaterials.value.filter(
    (m) =>
      m.model.toLowerCase().includes(kw) ||
      m.name.toLowerCase().includes(kw) ||
      m.specification.toLowerCase().includes(kw),
  );
});

// 全库型号/名称远程搜索（键盘快录）
const searchLoading = ref(false);
const searchOptions = ref<Material[]>([]);
const selectedSearchId = ref("");

// 复制历史出库单
const historyOrders = ref<OutboundOrder[]>([]);
const historyOrderCode = ref("");

const rules = reactive<FormRules>({
  type: [{ required: true, message: "请选择出库类型", trigger: ["blur", "change"] }],
  customer_id: [{ required: true, message: "请选择客户", trigger: ["blur", "change"] }],
});

const selectedIds = computed(() => new Set(rows.value.map((r) => r.material_id)));

async function loadCustomerMaterials(customerId: string) {
  customerMaterials.value = [];
  historyOrders.value = [];
  historyOrderCode.value = "";
  if (!customerId) return;
  customerMaterialsLoading.value = true;
  try {
    const [matRes, ordRes] = await Promise.all([
      reqOutboundCustomerMaterials({ customer_id: customerId, limit: 120 }),
      reqOutboundOrders({
        page: 1,
        size: 10,
        status: "",
        type: "",
        code: "",
        model: "",
        customer_id: customerId,
      }),
    ]);
    if (matRes.code === 200) {
      customerMaterials.value = matRes.data || [];
    }
    if (ordRes.code === 200) {
      historyOrders.value = (ordRes.data.list || []).filter(
        (o) => !isEdit.value || o.code !== props.order?.code,
      );
    }
  } finally {
    customerMaterialsLoading.value = false;
  }
}

watch(
  () => form.customer_id,
  (val) => {
    void loadCustomerMaterials(val);
  },
);

function appendFromCustomerMaterial(item: OutboundCustomerMaterialItem) {
  if (selectedIds.value.has(item.material_id)) {
    rows.value = rows.value.filter((r) => r.material_id !== item.material_id);
    return;
  }
  rows.value.push({
    material_id: item.material_id,
    name: item.name,
    model: item.model,
    specification: item.specification,
    unit: item.unit,
    quantity: 1,
  });
}

async function searchAllMaterials(query: string) {
  const kw = query.trim();
  searchLoading.value = true;
  try {
    // 同时按型号或名称兜底搜索
    const [byModel, byName] = await Promise.all([
      reqMaterials({
        page: 1,
        size: 20,
        name: "",
        image: "",
        model: kw,
        material: "",
        specification: "",
        surface_treatment: "",
        strength_grade: "",
      }),
      kw
        ? reqMaterials({
            page: 1,
            size: 20,
            name: kw,
            image: "",
            model: "",
            material: "",
            specification: "",
            surface_treatment: "",
            strength_grade: "",
          })
        : Promise.resolve({ code: 200, msg: "", data: { total: 0, list: [] as Material[] } }),
    ]);
    const merged = new Map<string, Material>();
    for (const m of byModel.code === 200 ? byModel.data.list || [] : []) {
      merged.set(m.id, m);
    }
    for (const m of byName.code === 200 ? byName.data.list || [] : []) {
      merged.set(m.id, m);
    }
    searchOptions.value = Array.from(merged.values());
  } finally {
    searchLoading.value = false;
  }
}

function appendSearchedMaterial(materialId: string) {
  const m = searchOptions.value.find((item) => item.id === materialId);
  selectedSearchId.value = "";
  if (!m) return;
  if (selectedIds.value.has(m.id)) {
    ElMessage.info(`物料 [${m.model || m.name}] 已在明细中`);
    return;
  }
  rows.value.push({
    material_id: m.id,
    name: m.name,
    model: m.model,
    specification: m.specification,
    unit: m.unit,
    quantity: 1,
  });
}

async function copyHistoryOrder(orderCode: string) {
  if (!orderCode) return;
  const res = await reqOutboundOrderMaterials({ order_code: orderCode });
  historyOrderCode.value = "";
  if (res.code !== 200) {
    ElMessage.error(res.msg || "读取历史单据失败");
    return;
  }
  const items = res.data || [];
  let added = 0;
  for (const m of items) {
    if (selectedIds.value.has(m.material_id)) continue;
    rows.value.push({
      material_id: m.material_id,
      name: m.name,
      model: m.model,
      specification: m.specification,
      unit: m.unit,
      quantity: m.quantity > 0 ? m.quantity : 1,
    });
    added++;
  }
  if (added > 0) {
    ElMessage.success(`已从历史单 ${orderCode} 复制 ${added} 项物料`);
  } else {
    ElMessage.info("该历史单物料均已在当前明细中");
  }
}

function removeRow(index: number) {
  rows.value.splice(index, 1);
}

async function submit(andPrint: boolean) {
  if (submitting.value) return;
  const valid = await formRef.value?.validate().catch(() => false);
  if (!valid) return;
  if (rows.value.length === 0) {
    ElMessage.warning("请至少添加一项发货物料");
    return;
  }
  for (let i = 0; i < rows.value.length; i++) {
    if (!Number(rows.value[i].quantity) || Number(rows.value[i].quantity) <= 0) {
      ElMessage.warning(`第 ${i + 1} 行发货数量必须大于 0`);
      return;
    }
  }

  submitting.value = true;
  try {
    const materialsPayload = rows.value.map((r) => ({
      material_id: r.material_id,
      quantity: Number(r.quantity),
    }));
    if (isEdit.value && props.order) {
      const res = await reqUpdateDispatchOutboundOrder({
        code: props.order.code,
        revision_no: props.order.revision_no || 0,
        type: form.type,
        customer_id: form.customer_id,
        departure_time: Number(form.departure_time) || undefined,
        remark: form.remark.trim(),
        materials: materialsPayload,
      });
      if (res.code === 200) {
        ElMessage.success(res.msg || "修改成功");
        emit("success", { code: props.order.code, print: andPrint });
      } else {
        ElMessage.error(res.msg || "修改失败");
      }
    } else {
      const res = await reqDispatchOutboundOrder({
        code: form.code.trim() || undefined,
        type: form.type,
        customer_id: form.customer_id,
        departure_time: Number(form.departure_time) || undefined,
        remark: form.remark.trim(),
        materials: materialsPayload,
      });
      if (res.code === 200) {
        ElMessage.success(`开单成功：${res.data.code}`);
        emit("success", { code: res.data.code, print: andPrint });
      } else {
        ElMessage.error(res.msg || "极速开单失败");
      }
    }
  } finally {
    submitting.value = false;
  }
}

onMounted(async () => {
  void searchAllMaterials("");
  if (props.order && props.order.code) {
    loadingInit.value = true;
    try {
      form.code = props.order.code;
      form.type = props.order.type || "销售出库";
      form.customer_id = props.order.customer_id;
      form.departure_time = props.order.departure_time || beijingStartOfDayUnix();
      form.remark = props.order.remark || "";
      const res = await reqOutboundOrderMaterials({ order_code: props.order.code });
      if (res.code === 200) {
        rows.value = (res.data || []).map((m) => ({
          material_id: m.material_id,
          name: m.name,
          model: m.model,
          specification: m.specification,
          unit: m.unit,
          quantity: m.quantity,
        }));
      }
    } finally {
      loadingInit.value = false;
    }
  }
});
</script>

<template>
  <div v-loading="loadingInit" class="dispatch-wrap">
    <div class="dispatch-top-bar mb-3">
      <el-alert
        type="info"
        :closable="false"
        show-icon
        class="dispatch-top-alert"
        :title="
          isEdit
            ? '修改未签收送货单：在客户最终签收前可随时修正客户、类型、出库日期、备注与发货物料明细；保存后可重新打印 A5 激光二维码送货单。'
            : '极速开单：仅录客户、物料与发货数量（无单价、不记应收），保存后直达【待签收】并可立即打印 A5 激光二维码送货单；未签收前随时可修改。'
        "
      />
      <div v-if="isEdit && form.code" class="dispatch-edit-qr">
        <OrderQrCode :code="form.code" :size="72" :show-caption="false" />
        <span class="dispatch-edit-qr-label">App 扫码查单</span>
      </div>
    </div>

    <el-form ref="formRef" :model="form" :rules="rules" label-width="92px" size="default">
      <el-row :gutter="16">
        <el-col :span="8">
          <CustomerListItem :form="form" />
        </el-col>
        <el-col :span="8">
          <el-form-item label="出库类型" prop="type">
            <el-radio-group v-model="form.type">
              <el-radio-button
                v-for="item in CustomerOutbondReceiptTypes"
                :key="item"
                :label="item"
                :value="item"
              />
            </el-radio-group>
          </el-form-item>
        </el-col>
        <el-col :span="8">
          <el-form-item label="送货单号">
            <el-input
              v-model.trim="form.code"
              :disabled="isEdit"
              placeholder="留空自动生成 D-YYYYMMDD-001"
              clearable
            />
          </el-form-item>
        </el-col>
      </el-row>
      <el-row :gutter="16">
        <el-col :span="8">
          <el-form-item label="出库日期">
            <el-date-picker
              v-model.number="form.departure_time"
              type="date"
              value-format="X"
              placeholder="默认今天"
              style="width: 100%"
            />
          </el-form-item>
        </el-col>
        <el-col :span="16">
          <el-form-item label="备注">
            <el-input v-model.trim="form.remark" placeholder="选填，可印在送货单底部" maxlength="500" />
          </el-form-item>
        </el-col>
      </el-row>
    </el-form>

    <el-row :gutter="16" class="picker-row">
      <!-- 左侧：客户常购物料快选区 -->
      <el-col :span="9">
        <el-card shadow="never" class="panel-card">
          <template #header>
            <div class="panel-head">
              <span>客户常购物料（点击勾选）</span>
              <el-tag size="small" type="info">{{ customerMaterials.length }} 项</el-tag>
            </div>
          </template>
          <el-input
            v-model="customerKeyword"
            size="small"
            clearable
            placeholder="筛选该客户常购型号/名称/规格"
            class="mb-2"
          />
          <div v-loading="customerMaterialsLoading" class="frequent-list">
            <el-empty
              v-if="!form.customer_id"
              description="请先选择客户，自动加载常购物料"
              :image-size="60"
            />
            <el-empty
              v-else-if="filteredCustomerMaterials.length === 0"
              description="暂无历史发货记录，请在右侧全库搜索添加"
              :image-size="60"
            />
            <div
              v-for="item in filteredCustomerMaterials"
              :key="item.material_id"
              class="frequent-item"
              :class="{ 'is-selected': selectedIds.has(item.material_id) }"
              @click="appendFromCustomerMaterial(item)"
            >
              <div class="frequent-main">
                <span class="frequent-model">{{ item.model || item.name }}</span>
                <el-tag v-if="selectedIds.has(item.material_id)" size="small" type="success">已选</el-tag>
              </div>
              <div class="frequent-sub">
                {{ item.name }}
                <span v-if="item.specification"> · {{ item.specification }}</span>
                <span> · {{ item.unit }}</span>
                <span class="frequent-count">（发过 {{ item.delivery_count }} 次）</span>
              </div>
            </div>
          </div>
        </el-card>
      </el-col>

      <!-- 右侧：本次发货明细 -->
      <el-col :span="15">
        <el-card shadow="never" class="panel-card">
          <template #header>
            <div class="panel-head">
              <span>发货物料明细（共 {{ rows.length }} 行）</span>
              <div class="head-tools">
                <el-select
                  v-model="selectedSearchId"
                  filterable
                  remote
                  clearable
                  size="small"
                  style="width: 260px"
                  placeholder="全库搜型号/名称，回车添加"
                  :remote-method="searchAllMaterials"
                  :loading="searchLoading"
                  @change="appendSearchedMaterial"
                >
                  <el-option
                    v-for="m in searchOptions"
                    :key="m.id"
                    :value="m.id"
                    :label="`${m.model || m.name} / ${m.name} (${m.specification || '-'})`"
                  />
                </el-select>
                <el-select
                  v-if="historyOrders.length > 0"
                  v-model="historyOrderCode"
                  size="small"
                  clearable
                  style="width: 210px"
                  placeholder="一键复制该客户历史单"
                  @change="copyHistoryOrder"
                >
                  <el-option
                    v-for="ord in historyOrders"
                    :key="ord.code"
                    :value="ord.code"
                    :label="`${ord.code} (${DateFormat(ord.departure_time || ord.receipt_time)})`"
                  />
                </el-select>
              </div>
            </div>
          </template>

          <el-table :data="rows" border stripe max-height="400" size="default">
            <template #empty>
              <el-empty description="从左侧点击常购物料，或在上方搜索添加" :image-size="60" />
            </template>
            <el-table-column type="index" label="#" width="52" align="center" />
            <el-table-column label="型号" prop="model" min-width="140" />
            <el-table-column label="物料名称" prop="name" min-width="140" />
            <el-table-column label="规格" prop="specification" min-width="120" />
            <el-table-column label="发货数量" width="170" align="center">
              <template #default="{ row }">
                <el-input-number
                  v-model="row.quantity"
                  :controls="false"
                  :precision="3"
                  :min="0.001"
                  size="default"
                  style="width: 110px"
                />
                <span class="unit-text">{{ row.unit }}</span>
              </template>
            </el-table-column>
            <el-table-column label="操作" width="72" align="center">
              <template #default="{ $index }">
                <el-button type="danger" link size="small" @click="removeRow($index)">移除</el-button>
              </template>
            </el-table-column>
          </el-table>
        </el-card>
      </el-col>
    </el-row>

    <div class="footer-bar">
      <el-button @click="emit('cancel')">取消</el-button>
      <el-button :loading="submitting" @click="submit(false)">
        {{ isEdit ? "保存修改" : "仅保存" }}
      </el-button>
      <el-button type="primary" :loading="submitting" @click="submit(true)">
        {{ isEdit ? "保存并打印 A5 送货单" : "开单并打印 A5 送货单" }}
      </el-button>
    </div>
  </div>
</template>

<style scoped lang="scss">
.dispatch-wrap {
  .mb-2 {
    margin-bottom: 8px;
  }
  .mb-3 {
    margin-bottom: 12px;
  }
}

.dispatch-top-bar {
  display: flex;
  align-items: center;
  gap: 12px;
}

.dispatch-top-alert {
  flex: 1;
}

.dispatch-edit-qr {
  display: flex;
  flex-direction: column;
  align-items: center;
  flex-shrink: 0;
}

.dispatch-edit-qr-label {
  margin-top: 2px;
  font-size: 11px;
  color: #606266;
}

.panel-card {
  height: 100%;
}

.panel-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  flex-wrap: wrap;
}

.head-tools {
  display: flex;
  gap: 8px;
  flex-wrap: wrap;
}

.frequent-list {
  max-height: 360px;
  overflow-y: auto;
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.frequent-item {
  border: 1px solid #dcdfe6;
  border-radius: 6px;
  padding: 8px 10px;
  cursor: pointer;
  transition: border-color 0.15s, background-color 0.15s;

  &:hover {
    border-color: #409eff;
    background-color: #f5f9ff;
  }

  &.is-selected {
    border-color: #67c23a;
    background-color: #f0f9eb;
  }
}

.frequent-main {
  display: flex;
  justify-content: space-between;
  align-items: center;
  font-weight: 600;
  color: #303133;
}

.frequent-sub {
  margin-top: 3px;
  font-size: 12px;
  color: #606266;
}

.frequent-count {
  color: #909399;
}

.unit-text {
  margin-left: 6px;
  color: #606266;
}

.footer-bar {
  margin-top: 16px;
  display: flex;
  justify-content: flex-end;
  gap: 10px;
}
</style>
