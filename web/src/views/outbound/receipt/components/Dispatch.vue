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
  OutboundOrder,
  OutboundOrderMaterial,
  OutboundRecentCustomerItem,
} from "@/api/outbound/types.ts";
import type { Customer } from "@/api/customer/types.ts";
import type { OperatingEntityOption } from "@/api/operating_entity/types.ts";
import type { Material } from "@/api/material/types.ts";
import CustomerListItem from "@/components/Customer/CustomerListItem.vue";
import RecentFrequentCustomersCard from "@/components/Customer/RecentFrequentCustomersCard.vue";
import MaterialSelectStep, {
  type FrequentMaterialSourceItem,
} from "@/components/Material/MaterialSelectStep.vue";
import OrderQrCode from "./OrderQrCode.vue";
import {
  beijingStartOfDayUnix,
  DateFormat,
  parseBeijingDateStartUnix,
} from "@/utils/time.ts";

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
  operating_entity_id?: string;
  operating_entity_name?: string;
  operating_entity_short_name?: string;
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
const entityOptions = ref<OperatingEntityOption[]>([]);
const selectedEntityName = ref("");
const selectedEntityShortName = ref("");

interface DispatchRow {
  material_id: string;
  name: string;
  model: string;
  specification: string;
  unit: string;
  quantity?: number;
}

const form = reactive({
  code: "",
  type: "销售出库",
  customer_id: "",
  operating_entity_id: "",
  departure_time: DateFormat(beijingStartOfDayUnix()),
  remark: "",
});
const rows = ref<DispatchRow[]>([]);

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

function syncEntityMeta(entityId: string, fallbackName = "", fallbackShortName = "") {
  const matched = entityOptions.value.find((item) => item.id === entityId);
  if (matched) {
    selectedEntityName.value = matched.name || "";
    selectedEntityShortName.value = matched.short_name || matched.name || "";
    return;
  }
  selectedEntityName.value = fallbackName;
  selectedEntityShortName.value = fallbackShortName || fallbackName;
}

function handleEntityOptionsLoaded(opts: OperatingEntityOption[]) {
  entityOptions.value = opts;
  if (form.operating_entity_id) {
    syncEntityMeta(form.operating_entity_id, selectedEntityName.value, selectedEntityShortName.value);
  }
}

function handleEntityChange(opt: OperatingEntityOption | undefined) {
  selectedEntityName.value = opt?.name || "";
  selectedEntityShortName.value = opt?.short_name || opt?.name || "";
}

function applyCustomerEntitySelection(
  operatingEntityId?: string,
  operatingEntityName?: string,
  operatingEntityShortName?: string,
) {
  if (operatingEntityId) {
    form.operating_entity_id = operatingEntityId;
    syncEntityMeta(
      operatingEntityId,
      operatingEntityName || "",
      operatingEntityShortName || "",
    );
  } else if (!form.operating_entity_id && entityOptions.value.length > 0) {
    const def =
      entityOptions.value.find((item) => item.is_default && item.status === "active") ||
      entityOptions.value[0];
    if (def) {
      form.operating_entity_id = def.id;
      syncEntityMeta(def.id, def.name, def.short_name);
    }
  }
}

function handleCustomerSelect(customer: Customer | undefined) {
  selectedCustomerName.value = customer?.name || "";
  if (customer) {
    applyCustomerEntitySelection(
      customer.operating_entity_id,
      customer.operating_entity_name,
      customer.operating_entity_short_name,
    );
  }
}

function handleRecentCustomerSelect(item: OutboundRecentCustomerItem) {
  form.customer_id = item.customer_id;
  selectedCustomerName.value = item.customer_name || "";
  applyCustomerEntitySelection(
    item.operating_entity_id,
    item.operating_entity_name,
    item.operating_entity_short_name,
  );
  formRef.value?.clearValidate("customer_id");
}

const frequentMaterials = ref<FrequentMaterialSourceItem[]>([]);
const frequentLoading = ref(false);
const frequentLoaded = ref(false);
let frequentRequestSeq = 0;

async function loadFrequentMaterials(customerId: string) {
  const seq = ++frequentRequestSeq;
  frequentMaterials.value = [];
  frequentLoaded.value = false;
  if (!customerId) {
    frequentLoading.value = false;
    return;
  }
  frequentLoading.value = true;
  try {
    const res = await reqOutboundCustomerMaterials({ customer_id: customerId, limit: 80 });
    if (seq !== frequentRequestSeq) return;
    if (res.code === 200) {
      frequentMaterials.value = (res.data || []).map((item) => ({
        material_id: item.material_id,
        name: item.name,
        model: item.model,
        specification: item.specification,
        unit: item.unit,
        material: item.material,
        surface_treatment: item.surface_treatment,
        strength_grade: item.strength_grade,
        history_count: item.delivery_count,
      }));
      frequentLoaded.value = true;
    }
  } catch {
    if (seq === frequentRequestSeq) {
      frequentMaterials.value = [];
      frequentLoaded.value = false;
    }
  } finally {
    if (seq === frequentRequestSeq) {
      frequentLoading.value = false;
    }
  }
}

async function loadHistoryOrders(customerId: string) {
  historyOrders.value = [];
  historyOrderCode.value = "";
  if (!customerId) return;
  const ordRes = await reqOutboundOrders({
    page: 1,
    size: 10,
    status: "",
    type: "",
    code: "",
    model: "",
    customer_id: customerId,
  });
  if (ordRes.code === 200) {
    historyOrders.value = (ordRes.data.list || []).filter(
      (o) => !isEdit.value || o.code !== props.order?.code,
    );
  }
}

watch(
  () => form.customer_id,
  (val) => {
    if (!val) selectedCustomerName.value = "";
    void loadHistoryOrders(val);
    void loadFrequentMaterials(val);
  },
);

function toggleMaterial(m: Material) {
  if (selectedIds.value.has(m.id)) {
    rows.value = rows.value.filter((r) => r.material_id !== m.id);
    return;
  }
  rows.value.push({
    material_id: m.id,
    name: m.name,
    model: m.model,
    specification: m.specification,
    unit: m.unit,
    quantity: undefined,
  });
}

function clearRows() {
  rows.value = [];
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
      quantity: m.quantity > 0 ? m.quantity : undefined,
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
    const row = rows.value[i];
    const qty = Number(row.quantity);
    if (row.quantity == null || !Number.isFinite(qty) || qty <= 0) {
      ElMessage.warning(
        row.quantity == null
          ? `请填写第 ${i + 1} 行「${row.name}」的发货数量`
          : `第 ${i + 1} 行「${row.name}」发货数量必须大于 0`,
      );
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
    const departureDateStr = (form.departure_time || "").trim();
    const departureDateUnix =
      parseBeijingDateStartUnix(departureDateStr) || beijingStartOfDayUnix();
    if (isEdit.value && props.order) {
      const res = await reqUpdateDispatchOutboundOrder({
        code: props.order.code,
        revision_no: props.order.revision_no || 0,
        type: form.type,
        customer_id: form.customer_id,
        operating_entity_id: form.operating_entity_id || undefined,
        departure_time: departureDateStr || undefined,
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
            operating_entity_id: form.operating_entity_id || props.order.operating_entity_id || "",
            operating_entity_name: selectedEntityName.value || props.order.operating_entity_name || "",
            operating_entity_short_name: selectedEntityShortName.value || props.order.operating_entity_short_name || "",
            departure_time: departureDateStr ? departureDateUnix : (props.order.departure_time || 0),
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
        operating_entity_id: form.operating_entity_id || undefined,
        departure_time: departureDateStr || undefined,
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
            operating_entity_id: form.operating_entity_id || "",
            operating_entity_name: selectedEntityName.value || "",
            operating_entity_short_name: selectedEntityShortName.value || "",
            departure_time: departureDateUnix,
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
  if (props.order && props.order.code) {
    loadingInit.value = true;
    try {
      form.code = props.order.code;
      form.type = props.order.type || "销售出库";
      form.customer_id = props.order.customer_id;
      selectedCustomerName.value = props.order.customer_name || "";
      form.operating_entity_id = props.order.operating_entity_id || "";
      selectedEntityName.value = props.order.operating_entity_name || "";
      selectedEntityShortName.value = props.order.operating_entity_short_name || props.order.operating_entity_name || "";
      form.departure_time = props.order.departure_time
        ? DateFormat(props.order.departure_time)
        : DateFormat(beijingStartOfDayUnix());
      form.remark = props.order.remark || "";
      const res = await reqOutboundOrderMaterials({ order_code: props.order.code });
      if (res.code === 200) {
        rows.value = (res.data || []).map((m) => ({
          material_id: m.material_id,
          name: m.name,
          model: m.model,
          specification: m.specification,
          unit: m.unit,
          quantity: m.quantity > 0 ? m.quantity : undefined,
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
        <el-step title="第二步：选货物" description="筛选并选货" @click="goStep(1)" />
        <el-step title="第三步：填数量" description="核对并打印" @click="goStep(2)" />
      </el-steps>
    </div>

    <!-- ============ 第一步：选客户 ============ -->
    <div v-show="activeStep === 0" class="step-panel step-customer">
      <div class="step-customer-layout">
        <div class="step-customer-main">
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

        <el-form-item label="我方交易主体（送货单抬头，选客户后自动带出，可按需改选）" prop="operating_entity_id">
          <OperatingEntitySelect
            v-model="form.operating_entity_id"
            size="large"
            :auto-select-default="!isEdit"
            :fallback-name="selectedEntityName || selectedEntityShortName"
            placeholder="请选择我方交易主体"
            @loaded="handleEntityOptionsLoaded"
            @change="handleEntityChange"
          />
        </el-form-item>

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
                    v-model="form.departure_time"
                    type="date"
                    value-format="YYYY-MM-DD"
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
        </div>

        <aside class="step-customer-aside">
          <RecentFrequentCustomersCard
            :selected-customer-id="form.customer_id"
            :disabled="submitting"
            @select="handleRecentCustomerSelect"
          />
        </aside>
      </div>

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
          <el-button size="large" @click="activeStep = 0">换客户</el-button>
        </div>
      </div>

      <MaterialSelectStep
        :selected-items="rows"
        :frequent-items="frequentMaterials"
        :frequent-loading="frequentLoading"
        :frequent-loaded="frequentLoaded"
        frequent-label="客户常拿"
        :active="activeStep === 1"
        :partner-key="form.customer_id"
        section-title="已选好的发货货物"
        empty-text="还没有选货物&#10;请在左边按型号、名称或规格查找，点击明细行即可选上"
        @toggle="toggleMaterial"
        @remove="removeById"
        @clear="clearRows"
      />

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
            <el-tag size="large" type="info">{{ form.departure_time || "-" }}</el-tag>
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
              <QuantityInput
                v-model="row.quantity"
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
  color: var(--zs-ink);
}

.steps-shell {
  padding: 12px 16px 8px;
  margin-bottom: 18px;
  background-color: var(--zs-surface-subtle);
  border: 1px solid var(--zs-border);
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
  display: flex;
  flex-direction: column;
  min-height: 400px;
}

/* 第一步：主表单 + 右侧高频客户双栏 */
.step-customer {
  width: 100%;
  max-width: 1120px;
  padding-top: 8px;
  margin: 0 auto;
}

.step-customer-layout {
  display: grid;
  grid-template-columns: minmax(0, 1fr) 340px;
  gap: 24px;
  align-items: start;
}

.step-customer-main,
.step-customer-aside {
  min-width: 0;
}

@media (max-width: 960px) {
  .step-customer-layout {
    grid-template-columns: minmax(0, 1fr);
  }
}

.step-heading {
  margin-bottom: 6px;
  font-size: 24px;
  font-weight: 700;
  color: var(--zs-ink);
}

.step-subheading {
  margin-bottom: 22px;
  font-size: 15px;
  color: var(--zs-ink-muted);
}

.customer-form {
  :deep(.el-form-item__label) {
    font-size: 16px;
    font-weight: 600;
    color: var(--zs-ink);
  }

  :deep(.el-input__inner) {
    font-size: 17px;
  }
}

.selected-customer-card {
  display: flex;
  gap: 12px;
  align-items: center;
  padding: 14px 18px;
  margin-bottom: 20px;
  background-color: var(--zs-success-soft);
  border: 2px solid var(--zs-success);
  border-radius: 10px;
}

.selected-customer-badge {
  flex-shrink: 0;
  padding: 4px 10px;
  font-size: 14px;
  font-weight: 700;
  color: #fff;
  background-color: var(--zs-success);
  border-radius: 6px;
}

.selected-customer-name {
  font-size: 20px;
  font-weight: 700;
  color: var(--zs-ink);
}

.type-item {
  margin-top: 6px;
}

.elder-radio-group {
  :deep(.el-radio-button__inner) {
    padding: 12px 24px;
    font-size: 16px;
  }
}

.more-collapse {
  margin-top: 12px;
  overflow: hidden;
  border-radius: 8px;

  :deep(.el-collapse-item__header) {
    padding-left: 12px;
    font-size: 15px;
    font-weight: 600;
    color: var(--zs-ink-secondary);
    background-color: var(--zs-surface-subtle);
  }

  :deep(.el-collapse-item__content) {
    padding: 16px 12px 4px;
  }
}

/* 第二步：大卡片点选 */
.step-context-bar {
  display: flex;
  gap: 12px;
  align-items: center;
  justify-content: space-between;
  padding: 12px 16px;
  margin-bottom: 14px;
  background-color: var(--zs-brand-soft);
  border: 1px solid var(--zs-brand-border);
  border-radius: 10px;
}

.context-left {
  display: flex;
  flex-wrap: wrap;
  gap: 14px;
  align-items: center;
}

.context-customer {
  font-size: 18px;
  color: var(--zs-ink);
}

.context-count {
  font-size: 15px;
  font-weight: 700;
}

.context-right {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
  align-items: center;
}

.tool-history {
  width: 240px;
}

/* 第三步：汇总与大号数量表格 */
.confirm-summary-card {
  display: flex;
  gap: 16px;
  align-items: center;
  justify-content: space-between;
  padding: 14px 18px;
  margin-bottom: 14px;
  background-color: var(--zs-brand-soft);
  border: 1px solid var(--zs-brand-border);
  border-radius: 10px;
}

.summary-main {
  flex: 1;
}

.summary-line {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
  align-items: center;
  margin-bottom: 6px;
}

.summary-customer {
  font-size: 20px;
  font-weight: 700;
  color: var(--zs-ink);
}

.summary-sub {
  font-size: 14px;
  color: var(--zs-ink-secondary);
}

.summary-remark {
  margin-left: 10px;
  font-weight: 600;
  color: var(--zs-warning);
}

.summary-quick-links {
  display: flex;
  gap: 12px;
  margin-top: 4px;
}

.summary-qr {
  display: flex;
  flex-shrink: 0;
  flex-direction: column;
  align-items: center;
  font-size: 12px;
  color: var(--zs-ink-secondary);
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
  color: var(--zs-ink);
}

.table-sub {
  margin-top: 2px;
  font-size: 14px;
  color: var(--zs-ink-secondary);
}

.qty-cell {
  display: flex;
  gap: 10px;
  align-items: center;
  justify-content: center;
}

.qty-input {
  width: 200px;

  :deep(.el-input__inner) {
    font-size: 18px;
    font-weight: 700;
  }
}

.unit-text {
  min-width: 28px;
  font-size: 17px;
  font-weight: 700;
  color: var(--zs-ink-secondary);
  text-align: left;
}

/* 底部大号按钮栏 */
.elder-footer {
  display: flex;
  flex-wrap: wrap;
  gap: 14px;
  justify-content: flex-end;
  padding-top: 22px;
  margin-top: auto;
}

.elder-btn {
  min-height: 46px;
  padding: 12px 24px;
  font-size: 16px;
  font-weight: 600;
}

.elder-btn-primary {
  min-width: 200px;
}
</style>
