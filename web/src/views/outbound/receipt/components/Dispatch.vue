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
  OutboundOrderMaterial,
} from "@/api/outbound/types.ts";
import type { Customer } from "@/api/customer/types.ts";
import { reqMaterials } from "@/api/material";
import type { Material } from "@/api/material/types.ts";
import CustomerListItem from "@/components/Customer/CustomerListItem.vue";
import OrderQrCode from "./OrderQrCode.vue";
import { beijingStartOfDayUnix, DateFormat } from "@/utils/time.ts";

defineOptions({ name: "OutboundDispatch" });

const props = defineProps<{
  order?: OutboundOrder | null;
}>();

interface DispatchOrderSnapshot {
  id: string;
  code: string;
  type: string;
  customer_id: string;
  customer_name: string;
  departure_time: number;
  remark: string;
  item_count: number;
  materials: OutboundOrderMaterial[];
}

const emit = defineEmits<{
  success: [
    payload: {
      code: string;
      print: boolean;
      order?: DispatchOrderSnapshot;
    },
  ];
  cancel: [];
}>();

const isEdit = computed(() => Boolean(props.order && props.order.code));
const activeStep = ref(0); // 0: 选客户, 1: 选货物, 2: 填数量并打印
const showMoreSettings = ref<string[]>([]); // 默认折叠“更多设置”
const formRef = ref<FormInstance>();
const submitting = ref(false);
const loadingInit = ref(false);
const selectedCustomerName = ref("");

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

// 全库型号/名称远程搜索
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
const totalQuantityText = computed(() => {
  const units = new Set(rows.value.map((r) => r.unit || "").filter(Boolean));
  if (units.size === 1) {
    const unit = Array.from(units)[0];
    const sum = rows.value.reduce((acc, r) => acc + Number(r.quantity || 0), 0);
    return `合计 ${Number(sum.toFixed(3))} ${unit}`;
  }
  return `共 ${rows.value.length} 种货物`;
});

function handleCustomerSelect(customer: Customer | undefined) {
  selectedCustomerName.value = customer?.name || "";
}

async function loadCustomerMaterials(customerId: string) {
  customerMaterials.value = [];
  historyOrders.value = [];
  historyOrderCode.value = "";
  customerKeyword.value = "";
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
    if (!val) selectedCustomerName.value = "";
    void loadCustomerMaterials(val);
  },
);

function toggleCustomerMaterial(item: OutboundCustomerMaterialItem) {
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
    ElMessage.info(`「${m.model || m.name}」已经选过了`);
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
  ElMessage.success(`已添加：${m.model || m.name}`);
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
    ElMessage.success(`已复制 ${added} 种货物`);
  } else {
    ElMessage.info("上次单子里的货物都已经选过了");
  }
}

function removeRow(index: number) {
  rows.value.splice(index, 1);
}

function removeById(materialId: string) {
  rows.value = rows.value.filter((r) => r.material_id !== materialId);
}

function canJumpToStep(target: number): boolean {
  if (target === 0) return true;
  if (!form.customer_id) {
    ElMessage.warning("请先选择客户");
    return false;
  }
  if (target === 2 && rows.value.length === 0) {
    ElMessage.warning("请至少选择一种货物");
    return false;
  }
  return true;
}

function goStep(target: number) {
  if (target === activeStep.value) return;
  if (!canJumpToStep(target)) return;
  activeStep.value = target;
}

async function nextFromStep1() {
  if (!form.customer_id) {
    ElMessage.warning("请先选择客户");
    return;
  }
  const valid = await formRef.value?.validate().catch(() => true);
  if (valid === false) return;
  activeStep.value = 1;
}

function nextFromStep2() {
  if (rows.value.length === 0) {
    ElMessage.warning("请至少选择一种货物");
    return;
  }
  activeStep.value = 2;
}

async function submit(andPrint: boolean) {
  if (submitting.value) return;
  if (!form.customer_id) {
    activeStep.value = 0;
    ElMessage.warning("请先选择客户");
    return;
  }
  if (rows.value.length === 0) {
    activeStep.value = 1;
    ElMessage.warning("请至少选择一种货物");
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
    const snapshotMaterials = (orderCode: string): OutboundOrderMaterial[] =>
      rows.value.map((r, idx) => ({
        id: "",
        order_code: orderCode,
        index: idx + 1,
        material_id: r.material_id,
        name: r.name,
        model: r.model,
        specification: r.specification,
        price: 0,
        quantity: Number(r.quantity),
        unit: r.unit,
        weight: 0,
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
        emit("success", {
          code: props.order.code,
          print: andPrint,
          order: {
            id: props.order.id,
            code: props.order.code,
            type: form.type,
            customer_id: form.customer_id,
            customer_name: selectedCustomerName.value || props.order.customer_name || "",
            departure_time: Number(form.departure_time) || props.order.departure_time || 0,
            remark: form.remark.trim(),
            item_count: rows.value.length,
            materials: snapshotMaterials(props.order.code),
          },
        });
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
        emit("success", {
          code: res.data.code,
          print: andPrint,
          order: {
            id: res.data.id || "",
            code: res.data.code,
            type: form.type,
            customer_id: form.customer_id,
            customer_name: selectedCustomerName.value || "",
            departure_time: Number(form.departure_time) || beijingStartOfDayUnix(),
            remark: form.remark.trim(),
            item_count: rows.value.length,
            materials: snapshotMaterials(res.data.code),
          },
        });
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
      selectedCustomerName.value = props.order.customer_name || "";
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
        // 修改未签收单据时直接进入第 3 步“核对数量”，改完就能保存，减少多余点击
        if (rows.value.length > 0) {
          activeStep.value = 2;
        }
      }
    } finally {
      loadingInit.value = false;
    }
  }
});
</script>

<template>
  <div v-loading="loadingInit" class="elder-dispatch">
    <!-- 清晰的大号三步引导条 -->
    <div class="steps-shell">
      <el-steps :active="activeStep" finish-status="success" align-center class="elder-steps">
        <el-step title="第一步：选客户" description="选发给谁" @click="goStep(0)" />
        <el-step title="第二步：选货物" description="点选要发的货" @click="goStep(1)" />
        <el-step title="第三步：填数量" description="核对并打印" @click="goStep(2)" />
      </el-steps>
    </div>

    <!-- ============ 第一步：选客户 ============ -->
    <div v-show="activeStep === 0" class="step-panel step-customer">
      <div class="step-heading">这单货发给哪个客户？</div>
      <div class="step-subheading">只需选择客户，其余选项一般保持默认即可</div>

      <el-form
        ref="formRef"
        :model="form"
        :rules="rules"
        label-position="top"
        size="large"
        class="customer-form"
      >
        <CustomerListItem
          :form="form"
          size="large"
          placeholder="点击这里选择客户，或直接打字搜索"
          @select="handleCustomerSelect"
        />

        <div v-if="form.customer_id" class="selected-customer-card">
          <span class="selected-customer-badge">✓ 已选客户</span>
          <span class="selected-customer-name">{{ selectedCustomerName || "已选中客户" }}</span>
        </div>

        <el-form-item label="出库类型（默认销售出库）" prop="type" class="type-item">
          <el-radio-group v-model="form.type" size="large" class="elder-radio-group">
            <el-radio-button
              v-for="item in CustomerOutbondReceiptTypes"
              :key="item"
              :label="item"
              :value="item"
            />
          </el-radio-group>
        </el-form-item>

        <!-- 把不常用的单号、日期、备注默认折叠起来，减轻视觉负担 -->
        <el-collapse v-model="showMoreSettings" class="more-collapse">
          <el-collapse-item name="more" title="更多设置（单号、日期、备注，一般不用改）">
            <el-row :gutter="20">
              <el-col :span="12">
                <el-form-item label="出库日期">
                  <el-date-picker
                    v-model.number="form.departure_time"
                    type="date"
                    value-format="X"
                    placeholder="默认今天"
                    size="large"
                    style="width: 100%"
                  />
                </el-form-item>
              </el-col>
              <el-col :span="12">
                <el-form-item label="送货单号（留空自动生成）">
                  <el-input
                    v-model.trim="form.code"
                    :disabled="isEdit"
                    size="large"
                    placeholder="留空自动生成"
                    clearable
                  />
                </el-form-item>
              </el-col>
            </el-row>
            <el-form-item label="备注（选填，印在送货单底部）">
              <el-input
                v-model.trim="form.remark"
                size="large"
                placeholder="没有特殊说明可以不填"
                maxlength="500"
              />
            </el-form-item>
          </el-collapse-item>
        </el-collapse>
      </el-form>

      <div class="elder-footer">
        <el-button size="large" class="elder-btn" @click="emit('cancel')">取消</el-button>
        <el-button
          type="primary"
          size="large"
          class="elder-btn elder-btn-primary"
          :disabled="!form.customer_id"
          @click="nextFromStep1"
        >
          下一步：选货物 →
        </el-button>
      </div>
    </div>

    <!-- ============ 第二步：选货物 ============ -->
    <div v-show="activeStep === 1" class="step-panel">
      <div class="step-context-bar">
        <div class="context-left">
          <span class="context-customer">客户：<strong>{{ selectedCustomerName || "已选客户" }}</strong></span>
          <el-tag size="large" type="success" effect="dark" class="context-count">
            已选 {{ rows.length }} 种货物
          </el-tag>
        </div>
        <div class="context-right">
          <el-button size="large" @click="activeStep = 0">换客户</el-button>
        </div>
      </div>

      <!-- 简洁搜索与复制历史单 -->
      <div class="picker-toolbar">
        <el-input
          v-model="customerKeyword"
          size="large"
          clearable
          placeholder="筛选常购货物（输入型号或名称）"
          class="tool-input"
        />
        <el-select
          v-model="selectedSearchId"
          filterable
          remote
          clearable
          size="large"
          class="tool-select"
          placeholder="常购里没有？搜全部货物"
          :remote-method="searchAllMaterials"
          :loading="searchLoading"
          @change="appendSearchedMaterial"
        >
          <el-option
            v-for="m in searchOptions"
            :key="m.id"
            :value="m.id"
            :label="`${m.model || m.name} / ${m.name}${m.specification ? ` (${m.specification})` : ''}`"
          />
        </el-select>
        <el-select
          v-if="historyOrders.length > 0"
          v-model="historyOrderCode"
          size="large"
          clearable
          class="tool-history"
          placeholder="复制上次的货"
          @change="copyHistoryOrder"
        >
          <el-option
            v-for="ord in historyOrders"
            :key="ord.code"
            :value="ord.code"
            :label="`${ord.code}（${DateFormat(ord.departure_time || ord.receipt_time)}）`"
          />
        </el-select>
      </div>

      <!-- 已选货物快捷标签条 -->
      <div v-if="rows.length > 0" class="selected-chips-bar">
        <span class="chips-label">已选：</span>
        <el-tag
          v-for="r in rows"
          :key="r.material_id"
          closable
          size="large"
          type="success"
          class="selected-chip"
          @close="removeById(r.material_id)"
        >
          {{ r.model || r.name }}
        </el-tag>
      </div>

      <!-- 大卡片点选区 -->
      <div v-loading="customerMaterialsLoading" class="card-grid-wrap">
        <el-empty
          v-if="filteredCustomerMaterials.length === 0"
          description="这里暂时没有常用货物，请在上方「搜全部货物」里搜索添加"
          :image-size="72"
        />
        <div v-else class="material-card-grid">
          <button
            v-for="item in filteredCustomerMaterials"
            :key="item.material_id"
            type="button"
            class="material-card"
            :class="{ 'is-selected': selectedIds.has(item.material_id) }"
            @click="toggleCustomerMaterial(item)"
          >
            <div class="material-card-top">
              <span class="material-model">{{ item.model || item.name }}</span>
              <span v-if="selectedIds.has(item.material_id)" class="material-badge">✓ 已选</span>
              <span v-else class="material-badge-idle">点我选择</span>
            </div>
            <div class="material-name">
              {{ item.name }}
              <span v-if="item.specification"> · {{ item.specification }}</span>
            </div>
            <div class="material-meta">
              单位：{{ item.unit }} ｜ 发过 {{ item.delivery_count }} 次
            </div>
          </button>
        </div>
      </div>

      <div class="elder-footer">
        <el-button size="large" class="elder-btn" @click="activeStep = 0">← 上一步：选客户</el-button>
        <el-button
          type="primary"
          size="large"
          class="elder-btn elder-btn-primary"
          :disabled="rows.length === 0"
          @click="nextFromStep2"
        >
          下一步：填数量（已选 {{ rows.length }} 种）→
        </el-button>
      </div>
    </div>

    <!-- ============ 第三步：填数量并打印 ============ -->
    <div v-show="activeStep === 2" class="step-panel">
      <div class="confirm-summary-card">
        <div class="summary-main">
          <div class="summary-line">
            <span class="summary-customer">{{ selectedCustomerName || "已选客户" }}</span>
            <el-tag size="large" type="primary">{{ form.type }}</el-tag>
            <el-tag size="large" type="info">{{ DateFormat(form.departure_time) }}</el-tag>
            <el-tag size="large" type="success">{{ totalQuantityText }}</el-tag>
          </div>
          <div class="summary-sub">
            请核对每一种货物的发货数量（点“− / +”或直接输入数字），核对无误后点击下方蓝色按钮。
            <span v-if="form.remark" class="summary-remark">备注：{{ form.remark }}</span>
          </div>
          <div class="summary-quick-links">
            <el-button link type="primary" size="large" @click="activeStep = 0">修改客户/日期</el-button>
            <el-button link type="primary" size="large" @click="activeStep = 1">继续加货/减货</el-button>
          </div>
        </div>
        <div v-if="isEdit && form.code" class="summary-qr">
          <OrderQrCode :code="form.code" :size="76" :show-caption="false" />
          <span>App 扫码查单</span>
        </div>
      </div>

      <el-table :data="rows" border stripe max-height="420" class="elder-table">
        <template #empty>
          <el-empty description="还没有选择货物，请点击“上一步”挑选" :image-size="72" />
        </template>
        <el-table-column type="index" label="序号" width="76" align="center" />
        <el-table-column label="货物（型号 / 名称 / 规格）" min-width="260">
          <template #default="{ row }">
            <div class="table-model">{{ row.model || row.name }}</div>
            <div class="table-sub">
              {{ row.name }}
              <span v-if="row.specification"> · {{ row.specification }}</span>
            </div>
          </template>
        </el-table-column>
        <el-table-column label="发货数量" width="300" align="center">
          <template #default="{ row }">
            <div class="qty-cell">
              <el-input-number
                v-model="row.quantity"
                :precision="3"
                :min="0.001"
                :step="1"
                size="large"
                class="qty-input"
              />
              <span class="unit-text">{{ row.unit }}</span>
            </div>
          </template>
        </el-table-column>
        <el-table-column label="操作" width="110" align="center">
          <template #default="{ $index }">
            <el-button type="danger" plain size="default" @click="removeRow($index)">删除</el-button>
          </template>
        </el-table-column>
      </el-table>

      <div class="elder-footer">
        <el-button size="large" class="elder-btn" @click="activeStep = 1">← 上一步：改货物</el-button>
        <el-button size="large" class="elder-btn" :loading="submitting" @click="submit(false)">
          {{ isEdit ? "仅保存修改" : "仅保存（不打印）" }}
        </el-button>
        <el-button
          type="primary"
          size="large"
          class="elder-btn elder-btn-primary"
          :loading="submitting"
          @click="submit(true)"
        >
          {{ isEdit ? "保存并打印送货单" : "开单并打印送货单" }}
        </el-button>
      </div>
    </div>
  </div>
</template>

<style scoped lang="scss">
.elder-dispatch {
  font-size: 16px;
  color: #1f2937;
}

.steps-shell {
  padding: 12px 16px 8px;
  margin-bottom: 18px;
  background: #f5f7fa;
  border-radius: 10px;
}

.elder-steps {
  :deep(.el-step) {
    cursor: pointer;
  }
  :deep(.el-step__title) {
    font-size: 17px;
    font-weight: 700;
  }
  :deep(.el-step__description) {
    font-size: 14px;
  }
}

.step-panel {
  min-height: 400px;
  display: flex;
  flex-direction: column;
}

/* 第一步：大居中卡片 */
.step-customer {
  max-width: 720px;
  margin: 0 auto;
  width: 100%;
  padding-top: 8px;
}

.step-heading {
  font-size: 24px;
  font-weight: 700;
  color: #111827;
  text-align: center;
  margin-bottom: 6px;
}

.step-subheading {
  font-size: 15px;
  color: #6b7280;
  text-align: center;
  margin-bottom: 22px;
}

.customer-form {
  :deep(.el-form-item__label) {
    font-size: 16px;
    font-weight: 600;
    color: #374151;
  }
  :deep(.el-input__inner) {
    font-size: 17px;
  }
}

.selected-customer-card {
  display: flex;
  align-items: center;
  gap: 12px;
  padding: 14px 18px;
  margin-bottom: 20px;
  border-radius: 10px;
  background: #f0f9eb;
  border: 2px solid #67c23a;
}

.selected-customer-badge {
  font-size: 14px;
  font-weight: 700;
  color: #fff;
  background: #67c23a;
  padding: 4px 10px;
  border-radius: 6px;
  flex-shrink: 0;
}

.selected-customer-name {
  font-size: 20px;
  font-weight: 700;
  color: #1f2937;
}

.type-item {
  margin-top: 6px;
}

.elder-radio-group {
  :deep(.el-radio-button__inner) {
    font-size: 16px;
    padding: 12px 24px;
  }
}

.more-collapse {
  margin-top: 12px;
  border-radius: 8px;
  overflow: hidden;

  :deep(.el-collapse-item__header) {
    font-size: 15px;
    font-weight: 600;
    color: #4b5563;
    padding-left: 12px;
    background: #f9fafb;
  }
  :deep(.el-collapse-item__content) {
    padding: 16px 12px 4px;
  }
}

/* 第二步：大卡片点选 */
.step-context-bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 12px 16px;
  margin-bottom: 14px;
  background: #ecf5ff;
  border: 1px solid #b3d8ff;
  border-radius: 10px;
}

.context-left {
  display: flex;
  align-items: center;
  gap: 14px;
  flex-wrap: wrap;
}

.context-customer {
  font-size: 18px;
  color: #1f2937;
}

.context-count {
  font-size: 15px;
  font-weight: 700;
}

.picker-toolbar {
  display: flex;
  gap: 12px;
  flex-wrap: wrap;
  margin-bottom: 12px;
}

.tool-input {
  flex: 1;
  min-width: 240px;
}

.tool-select {
  flex: 1.2;
  min-width: 280px;
}

.tool-history {
  width: 240px;
}

.selected-chips-bar {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px;
  padding: 10px 12px;
  margin-bottom: 12px;
  background: #f0f9eb;
  border-radius: 8px;
  border: 1px solid #c2e7b0;
}

.chips-label {
  font-size: 15px;
  font-weight: 700;
  color: #3f6212;
}

.selected-chip {
  font-size: 15px;
}

.card-grid-wrap {
  max-height: 360px;
  overflow-y: auto;
  padding: 4px 2px;
}

.material-card-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(260px, 1fr));
  gap: 12px;
}

.material-card {
  text-align: left;
  background: #fff;
  border: 2px solid #dcdfe6;
  border-radius: 10px;
  padding: 14px 16px;
  cursor: pointer;
  transition: border-color 0.15s, background-color 0.15s, box-shadow 0.15s;

  &:hover {
    border-color: #409eff;
    background: #f5f9ff;
  }

  &.is-selected {
    border-color: #67c23a;
    background: #f0f9eb;
    box-shadow: 0 0 0 1px rgba(103, 194, 58, 0.25);
  }
}

.material-card-top {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  margin-bottom: 6px;
}

.material-model {
  font-size: 17px;
  font-weight: 700;
  color: #111827;
  word-break: break-all;
}

.material-badge {
  font-size: 13px;
  font-weight: 700;
  color: #fff;
  background: #67c23a;
  padding: 2px 8px;
  border-radius: 999px;
  flex-shrink: 0;
}

.material-badge-idle {
  font-size: 13px;
  color: #6b7280;
  background: #f3f4f6;
  padding: 2px 8px;
  border-radius: 999px;
  flex-shrink: 0;
}

.material-name {
  font-size: 15px;
  color: #374151;
  margin-bottom: 6px;
}

.material-meta {
  font-size: 13px;
  color: #6b7280;
}

/* 第三步：汇总与大号数量表格 */
.confirm-summary-card {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 16px;
  padding: 14px 18px;
  margin-bottom: 14px;
  background: #f5f9ff;
  border: 1px solid #b3d8ff;
  border-radius: 10px;
}

.summary-main {
  flex: 1;
}

.summary-line {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 10px;
  margin-bottom: 6px;
}

.summary-customer {
  font-size: 20px;
  font-weight: 700;
  color: #111827;
}

.summary-sub {
  font-size: 14px;
  color: #4b5563;
}

.summary-remark {
  margin-left: 10px;
  color: #b45309;
  font-weight: 600;
}

.summary-quick-links {
  margin-top: 4px;
  display: flex;
  gap: 12px;
}

.summary-qr {
  display: flex;
  flex-direction: column;
  align-items: center;
  font-size: 12px;
  color: #4b5563;
  flex-shrink: 0;
}

.elder-table {
  font-size: 16px;

  :deep(.el-table__cell) {
    padding: 12px 8px;
  }
}

.table-model {
  font-size: 17px;
  font-weight: 700;
  color: #111827;
}

.table-sub {
  font-size: 14px;
  color: #4b5563;
  margin-top: 2px;
}

.qty-cell {
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 10px;
}

.qty-input {
  width: 200px;

  :deep(.el-input__inner) {
    font-size: 18px;
    font-weight: 700;
  }
}

.unit-text {
  font-size: 17px;
  font-weight: 700;
  color: #374151;
  min-width: 28px;
  text-align: left;
}

/* 底部大号按钮栏 */
.elder-footer {
  margin-top: auto;
  padding-top: 22px;
  display: flex;
  justify-content: flex-end;
  gap: 14px;
  flex-wrap: wrap;
}

.elder-btn {
  font-size: 16px;
  font-weight: 600;
  min-height: 46px;
  padding: 12px 24px;
}

.elder-btn-primary {
  min-width: 200px;
}
</style>
