<!-- 极速签收（过渡期手写纸单补录 · 适老化三步引导） -->
<script setup lang="ts">
import { computed, reactive, ref, watch } from "vue";
import NP from "number-precision";
import { ElMessage, ElMessageBox, FormInstance, FormRules } from "element-plus";
import { CustomerOutbondReceiptTypes, ReceivableOutboundTypes } from "@/enums/outbound.ts";
import { useAuthStore } from "@/store/modules/auth.ts";
import {
  type DocumentTaxMode,
  type PartnerDefaultTaxMode,
  isExplicitDocumentTaxMode,
  normalizePartnerTaxMode,
  partnerRequiresExplicitTaxConfirm,
  partnerTaxModeShortLabel,
  partnerTaxModeTagType,
} from "@/enums/tax.ts";
import TaxConfirmDialog from "@/components/Tax/TaxConfirmDialog.vue";
import { applyPartnerDefaultTaxMode, type TaxConfirmDialogExpose } from "@/components/Tax/taxConfirm.ts";
import { reqFastDepartureOutboundOrder, reqOutboundCustomerMaterials } from "@/api/outbound";
import { FastOutboundRequest, OutboundOrderMaterial, OutboundRecentCustomerItem } from "@/api/outbound/types.ts";
import { Material, MaterialPrice } from "@/api/material/types.ts";
import { reqMaterialLatestPrices, reqMaterialPrices, reqRemoveMaterialPrice } from "@/api/material";
import type { Customer } from "@/api/customer/types.ts";
import CustomerListItem from "@/components/Customer/CustomerListItem.vue";
import RecentFrequentCustomersCard from "@/components/Customer/RecentFrequentCustomersCard.vue";
import MaterialSelectStep, {
  type FrequentMaterialSourceItem,
} from "@/components/Material/MaterialSelectStep.vue";
import {
  DateFormat,
  beijingMonthCode,
  beijingStartOfDayUnix,
} from "@/utils/time.ts";
import { nameEncrypt } from "@/utils/name_encrypt.ts";

defineOptions({
  name: "FastOutbound"
});

const emit = defineEmits(["success"]);

const todayDateYmd = () => DateFormat(beijingStartOfDayUnix());

const initFastForm = (): FastOutboundRequest => {
  const today = todayDateYmd();
  return {
    code: `O-${beijingMonthCode()}-`,
    type: "销售出库",
    customer_id: "",
    operating_entity_id: "",
    departure_time: today,
    picking_time: today,
    packing_time: "",
    weighing_time: "",
    receipt_time: today,
    tax_mode: undefined,
    annex: [],
    remark: "",
    materials: []
  };
};

const authStore = useAuthStore();
const canEditCustomer = computed(() =>
  authStore.authButtonListGet.some((item) => item.perms === "business_partner:customer:edit"),
);
const taxConfirmRef = ref<TaxConfirmDialogExpose | null>(null);
const dialogVisible = ref(false);
const activeStep = ref(0); // 0: 选客户和单号, 1: 选货物, 2: 填数量和单价
const showMoreSettings = ref<string[]>([]);
const submitting = ref(false);
const formRef = ref<FormInstance>();
const fastForm = reactive<FastOutboundRequest>(initFastForm());
type FastOutboundRow = Omit<OutboundOrderMaterial, "quantity" | "tax_mode"> & {
  quantity?: number;
  tax_mode?: "" | DocumentTaxMode;
};

const selectedCustomerName = ref("");
const selectedCustomerTaxMode = ref<PartnerDefaultTaxMode>("tax_unset");
const headerTaxMode = ref<"" | DocumentTaxMode>("");
const isReceivableType = computed(() => ReceivableOutboundTypes.includes(fastForm.type));
const needsExplicitTaxConfirm = computed(
  () => isReceivableType.value && partnerRequiresExplicitTaxConfirm(selectedCustomerTaxMode.value),
);
const outboundMaterials = ref<FastOutboundRow[]>([]);
const frequentMaterials = ref<FrequentMaterialSourceItem[]>([]);
const frequentLoading = ref(false);
const frequentLoaded = ref(false);
let frequentRequestSeq = 0;
let priceRequestSeq = 0;
const prices = ref<MaterialPrice[]>([]);

const rules = reactive<FormRules>({
  code: [{ required: true, message: "出库单号不能为空", trigger: "blur" }],
  type: [{ required: true, message: "请选择出库类型", trigger: "change" }],
  customer_id: [{ required: true, message: "请选择客户", trigger: "change" }],
  picking_time: [{ required: true, message: "请选择拣货日期", trigger: "change" }],
  departure_time: [{ required: true, message: "请选择出库日期", trigger: "change" }]
});

const selectedIds = computed(() => new Set(outboundMaterials.value.map(item => item.material_id)));

const totalAmount = () => {
  return outboundMaterials.value.reduce((total, current) => NP.plus(total, NP.times(Number(current.price || 0), Number(current.quantity || 0))), 0);
};

const taxableAmount = computed(() => {
  return outboundMaterials.value.reduce((total, current) => {
    const mode = current.tax_mode || headerTaxMode.value;
    if (mode !== "tax_included") return total;
    return NP.plus(total, NP.times(Number(current.price || 0), Number(current.quantity || 0)));
  }, 0);
});

const unpricedCount = computed(() => outboundMaterials.value.filter(item => Number(item.price || 0) <= 0).length);

const openDialog = () => {
  resetFastForm();
  dialogVisible.value = true;
};

const loadFrequentMaterials = async (customerId: string) => {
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
};

watch(
  () => fastForm.customer_id,
  (val) => {
    void loadFrequentMaterials(val || "");
  },
);

const resetFastForm = () => {
  Object.assign(fastForm, initFastForm());
  selectedCustomerName.value = "";
  selectedCustomerTaxMode.value = "tax_unset";
  headerTaxMode.value = "";
  outboundMaterials.value = [];
  frequentMaterials.value = [];
  frequentLoaded.value = false;
  frequentLoading.value = false;
  ++frequentRequestSeq;
  prices.value = [];
  activeStep.value = 0;
  showMoreSettings.value = [];
};

const applyHeaderTaxMode = (mode: "" | DocumentTaxMode) => {
  headerTaxMode.value = mode;
  fastForm.tax_mode = mode || undefined;
  outboundMaterials.value.forEach(m => {
    m.tax_mode = mode;
  });
};

const applyPartnerDefaultTax = (rawMode?: string) => {
  const partnerMode = normalizePartnerTaxMode(rawMode);
  selectedCustomerTaxMode.value = partnerMode;
  if (partnerMode === "tax_included" || partnerMode === "tax_excluded") {
    applyHeaderTaxMode(partnerMode);
  } else {
    applyHeaderTaxMode("");
  }
};

const handleCustomerSelect = (c: Customer | undefined) => {
  selectedCustomerName.value = c?.name || "";
  if (c) {
    applyPartnerDefaultTax(c.default_tax_mode);
    if (c.operating_entity_id) {
      fastForm.operating_entity_id = c.operating_entity_id;
    }
  } else {
    selectedCustomerTaxMode.value = "tax_unset";
    applyHeaderTaxMode("");
  }
};

const handleRecentCustomerSelect = (item: OutboundRecentCustomerItem) => {
  fastForm.customer_id = item.customer_id;
  selectedCustomerName.value = item.customer_name || "";
  applyPartnerDefaultTax(item.default_tax_mode);
  if (item.operating_entity_id) {
    fastForm.operating_entity_id = item.operating_entity_id;
  }
  formRef.value?.clearValidate("customer_id");
};

// 默认用一个简洁的“出库/签收日期”联动拣货、出库、签收三个时间，减少老人重复选择
const handleSimpleDateChange = () => {
  const d = (fastForm.departure_time || "").trim();
  if (!d) return;
  fastForm.picking_time = d;
  fastForm.receipt_time = d;
};

const handlePickingTimeChange = () => {
  const pickingTime = (fastForm.picking_time || "").trim();
  if (!pickingTime) return;
  fastForm.departure_time = pickingTime;
  fastForm.receipt_time = pickingTime;
};

const resortMaterials = () => {
  outboundMaterials.value.forEach((item, idx) => {
    item.index = idx + 1;
  });
};

const toggleMaterial = (row: Material) => {
  if (selectedIds.value.has(row.id)) {
    popMaterial(row);
    return;
  }
  pushMaterial(row);
};

const pushMaterial = (row: Material) => {
  if (outboundMaterials.value.find(one => one.material_id === row.id)) return;

  outboundMaterials.value.push({
    index: outboundMaterials.value.length + 1,
    id: "",
    material_id: row.id,
    name: row.name,
    model: row.model,
    specification: row.specification,
    price: 0,
    tax_mode: headerTaxMode.value,
    quantity: undefined,
    unit: row.unit,
    weight: 0,
    returned_quantity: 0
  });
};

const popMaterial = (row: Material) => {
  outboundMaterials.value = outboundMaterials.value.filter(item => item.material_id !== row.id);
  resortMaterials();
};

const removeById = (materialId: string) => {
  outboundMaterials.value = outboundMaterials.value.filter(item => item.material_id !== materialId);
  resortMaterials();
};

const removeMaterial = (idx: number) => {
  outboundMaterials.value.splice(idx, 1);
  resortMaterials();
};

const clearMaterials = () => {
  outboundMaterials.value = [];
};

const getPrices = async (materialId: string) => {
  if (!fastForm.customer_id) {
    ElMessage.warning("请选择客户");
    return;
  }

  const seq = ++priceRequestSeq;
  prices.value = [];
  const res = await reqMaterialPrices(materialId, fastForm.customer_id);
  if (seq !== priceRequestSeq) return;
  if (res.code === 200) {
    prices.value = (res.data || []).sort((a: MaterialPrice, b: MaterialPrice) => a.since - b.since);
  } else if (res.code !== 401) {
    ElMessage.error(res.msg);
  }
};

const removeMaterialPrice = async (id: string, customerId: string, price: number) => {
  try {
    await ElMessageBox.confirm(`确认永久删除该物料历史单价 ${price}？`, "删除价格确认", {
      type: "warning",
      confirmButtonText: "确认删除",
      cancelButtonText: "取消",
    });
  } catch {
    return;
  }
  const res = await reqRemoveMaterialPrice(id, customerId, price);
  if (res.code === 200) {
    ElMessage.success(res.msg);
    await getPrices(id);
  } else {
    ElMessage.error(res.msg);
  }
};

const validateTimeChain = () => {
  const today = todayDateYmd();
  const departureTime = (fastForm.departure_time || "").trim();
  if (!departureTime) {
    ElMessage.warning("请选择出库日期");
    return false;
  }
  const pickingTime = (fastForm.picking_time || "").trim() || departureTime;
  const receiptTime = (fastForm.receipt_time || "").trim() || today;
  const packingTime = (fastForm.packing_time || "").trim();
  const weighingTime = (fastForm.weighing_time || "").trim();
  const chain = [
    { label: "拣货日期", value: pickingTime },
    ...(packingTime ? [{ label: "打包日期", value: packingTime }] : []),
    ...(weighingTime ? [{ label: "称重日期", value: weighingTime }] : []),
    { label: "出库日期", value: departureTime },
    { label: "签收日期", value: receiptTime }
  ];

  for (const one of chain) {
    if (one.value > today) {
      ElMessage.warning(`${one.label}不能超过今天`);
      return false;
    }
  }

  for (let i = 1; i < chain.length; i++) {
    if (chain[i].value < chain[i - 1].value) {
      ElMessage.warning(`${chain[i].label}不能早于${chain[i - 1].label}`);
      return false;
    }
  }
  return true;
};

const validateMaterials = () => {
  if (outboundMaterials.value.length === 0) {
    ElMessage.warning("请至少选择一种货物");
    return false;
  }

  for (let i = 0; i < outboundMaterials.value.length; i++) {
    const item = outboundMaterials.value[i];
    if (!item.material_id) {
      ElMessage.warning(`第 ${i + 1} 行货物为空`);
      return false;
    }
    const qty = Number(item.quantity);
    if (item.quantity == null || !Number.isFinite(qty) || qty <= 0) {
      ElMessage.warning(
        item.quantity == null
          ? `请填写第 ${i + 1} 行「${item.name}」的数量`
          : `第 ${i + 1} 行「${item.name}」数量必须大于 0`,
      );
      return false;
    }
    if (Number(item.price) < 0) {
      ElMessage.warning(`第 ${i + 1} 行单价不能小于0`);
      return false;
    }
  }
  return true;
};

const fillLatestPrices = async () => {
  if (!fastForm.customer_id) {
    ElMessage.warning("请先选择客户");
    return;
  }
  const ids = outboundMaterials.value.map(item => item.material_id).filter(Boolean);
  if (ids.length === 0) {
    ElMessage.warning("请先选择货物");
    return;
  }
  const res = await reqMaterialLatestPrices({ customer_id: fastForm.customer_id, material_ids: ids });
  if (res.code !== 200) {
    ElMessage.error(res.msg || "查询参考价失败");
    return;
  }
  const map = new Map((res.data || []).map(item => [item.material_id, item]));
  let filled = 0;
  outboundMaterials.value.forEach(row => {
    const info = map.get(row.material_id);
    if (info?.has_price && info.price > 0 && Number(row.price || 0) <= 0) {
      row.price = info.price;
      filled++;
    }
  });
  ElMessage.success(filled > 0 ? `已自动带入 ${filled} 种货物的参考单价` : "暂无可带入的参考单价");
};

const handleAnnexSelect = (url: string) => {
  if (!fastForm.annex) fastForm.annex = [];
  if (!fastForm.annex.includes(url)) fastForm.annex.push(url);
};

const handleAnnexRemove = (url: string) => {
  fastForm.annex = (fastForm.annex || []).filter(item => item !== url);
};

const goStep = (target: number) => {
  if (target === activeStep.value) return;
  if (target >= 1) {
    if (!fastForm.customer_id) {
      ElMessage.warning("请先选择客户");
      return;
    }
    if (!fastForm.code.trim()) {
      ElMessage.warning("请先填写纸单上的出库单号");
      return;
    }
    if (isReceivableType.value && !isExplicitDocumentTaxMode(headerTaxMode.value)) {
      ElMessage.warning("请先明确选择本单计税方式（含税或未税）");
      return;
    }
  }
  if (target === 2 && outboundMaterials.value.length === 0) {
    ElMessage.warning("请先选择至少一种货物");
    return;
  }
  activeStep.value = target;
};

const nextFromStep1 = async () => {
  const valid = await formRef.value?.validate().catch(() => false);
  if (!valid) return;
  if (isReceivableType.value && !isExplicitDocumentTaxMode(headerTaxMode.value)) {
    ElMessage.warning("请先明确选择本单计税方式（含税或未税）");
    return;
  }
  if (!validateTimeChain()) return;
  activeStep.value = 1;
};

const nextFromStep2 = () => {
  if (outboundMaterials.value.length === 0) {
    ElMessage.warning("请至少选择一种货物");
    return;
  }
  activeStep.value = 2;
};

const submit = async () => {
  if (submitting.value) return;
  if (!fastForm.customer_id || !fastForm.code.trim()) {
    activeStep.value = 0;
    ElMessage.warning("请先补全客户和出库单号");
    return;
  }
  if (!validateMaterials()) {
    activeStep.value = outboundMaterials.value.length === 0 ? 1 : 2;
    return;
  }
  if (!validateTimeChain()) {
    activeStep.value = 0;
    return;
  }
  if (!CustomerOutbondReceiptTypes.includes(fastForm.type)) {
    ElMessage.warning("极速签收只允许客户应收类出库");
    return;
  }

  const effectiveHeaderTax: DocumentTaxMode | "" = isExplicitDocumentTaxMode(headerTaxMode.value)
    ? headerTaxMode.value
    : !isReceivableType.value
      ? "tax_included"
      : "";
  if (!effectiveHeaderTax) {
    activeStep.value = 0;
    ElMessage.warning("请先明确选择本单计税方式（含税或未税）");
    return;
  }

  let savePartnerDefaultMode: PartnerDefaultTaxMode | undefined;
  if (needsExplicitTaxConfirm.value && taxConfirmRef.value) {
    let includedLineCount = 0;
    let excludedLineCount = 0;
    let includedAmount = 0;
    let excludedAmount = 0;
    for (const item of outboundMaterials.value) {
      const m = isExplicitDocumentTaxMode(item.tax_mode) ? item.tax_mode : effectiveHeaderTax;
      const amt = NP.times(Number(item.price || 0), Number(item.quantity || 0));
      if (m === "tax_excluded") {
        excludedLineCount += 1;
        excludedAmount = NP.plus(excludedAmount, amt);
      } else {
        includedLineCount += 1;
        includedAmount = NP.plus(includedAmount, amt);
      }
    }
    const confirmRes = await taxConfirmRef.value.open({
      partnerKind: "customer",
      partnerName: selectedCustomerName.value || "当前客户",
      partnerDefaultTaxMode: selectedCustomerTaxMode.value,
      headerTaxMode: effectiveHeaderTax,
      includedLineCount,
      excludedLineCount,
      includedAmount,
      excludedAmount,
      canSavePartnerDefault: canEditCustomer.value,
      confirmButtonText: "确认极速签收",
    });
    if (!confirmRes.confirmed) return;
    savePartnerDefaultMode = confirmRes.savePartnerDefaultMode;
  }

  const departureTime = (fastForm.departure_time || "").trim();
  const payload: FastOutboundRequest = {
    ...fastForm,
    code: fastForm.code.trim(),
    departure_time: departureTime,
    picking_time: (fastForm.picking_time || "").trim() || departureTime,
    packing_time: (fastForm.packing_time || "").trim() || undefined,
    weighing_time: (fastForm.weighing_time || "").trim() || undefined,
    receipt_time: (fastForm.receipt_time || "").trim() || undefined,
    tax_mode: effectiveHeaderTax,
    annex: fastForm.annex || [],
    remark: (fastForm.remark || "").trim(),
    materials: outboundMaterials.value.map(item => ({
      material_id: item.material_id,
      price: Number(item.price || 0),
      quantity: Number(item.quantity),
      tax_mode: isExplicitDocumentTaxMode(item.tax_mode) ? item.tax_mode : effectiveHeaderTax
    }))
  };

  try {
    submitting.value = true;
    const res = await reqFastDepartureOutboundOrder(payload);
    if (res.code === 200) {
      ElMessage.success(res.msg || "极速签收成功");
      if (savePartnerDefaultMode) {
        await applyPartnerDefaultTaxMode(
          "customer",
          fastForm.customer_id,
          selectedCustomerName.value || "当前客户",
          savePartnerDefaultMode,
        );
      }
      dialogVisible.value = false;
      emit("success");
    } else {
      ElMessage.error(res.msg || "极速签收失败");
    }
  } finally {
    submitting.value = false;
  }
};
</script>

<template>
  <el-button icon="Promotion" size="default" type="warning" plain @click="openDialog">极速签收</el-button>

  <el-dialog
      v-model="dialogVisible"
      title="极速签收（手写纸单补录）"
      fullscreen
      draggable
      destroy-on-close
      :close-on-click-modal="false"
  >
    <div class="elder-fast">
      <el-alert
          type="warning"
          :closable="false"
          show-icon
          class="top-warn"
          title="手写纸单补录专用（提交后直接已签收并记应收）。已通过【极速开单】打印的送货单，请去【待核价】审核，不要重复补录。"
      />

      <!-- 清晰的大号三步引导条 -->
      <div class="steps-shell">
        <el-steps :active="activeStep" finish-status="success" align-center class="elder-steps">
          <el-step title="第一步：客户和单号" description="填纸单抬头" @click="goStep(0)" />
          <el-step title="第二步：选货物" description="筛选并选货" @click="goStep(1)" />
          <el-step title="第三步：填数量和单价" description="核对并签收" @click="goStep(2)" />
        </el-steps>
      </div>

      <!-- ============ 第一步：客户和单号 ============ -->
      <div v-show="activeStep === 0" class="step-panel step-basic">
        <div class="step-basic-layout">
          <div class="step-basic-main">
            <div class="step-heading">请填写纸质送货单抬头</div>
            <div class="step-subheading">只需选客户、核对单号和日期，其他选项一般不用改</div>

            <el-form
            ref="formRef"
            :model="fastForm"
            :rules="rules"
            label-position="top"
            size="large"
            class="basic-form"
        >
          <CustomerListItem
              :form="fastForm"
              size="large"
              placeholder="点击这里选择客户，或直接打字搜索"
              @select="handleCustomerSelect"
          />

          <div v-if="fastForm.customer_id" class="selected-customer-card">
            <span class="selected-customer-badge">✓ 已选客户</span>
            <span class="selected-customer-name">{{ selectedCustomerName || "已选中客户" }}</span>
            <el-tag
              size="large"
              :type="partnerTaxModeTagType(selectedCustomerTaxMode)"
              :effect="selectedCustomerTaxMode === 'tax_unset' ? 'dark' : 'light'"
              class="tax-tag"
            >
              档案：{{ partnerTaxModeShortLabel(selectedCustomerTaxMode) }}
            </el-tag>
          </div>

          <el-form-item
            v-if="fastForm.customer_id && isReceivableType"
            label="本单计税方式（选客户后自动带出；未设置/混合客户需手动选择，单张可随时切换）"
          >
            <el-radio-group
              :model-value="headerTaxMode"
              size="large"
              class="elder-radio-group"
              @update:model-value="(val: any) => applyHeaderTaxMode(val)"
            >
              <el-radio-button value="tax_included">含税（需开票，入票池）</el-radio-button>
              <el-radio-button value="tax_excluded">未税（不开票，不入票池）</el-radio-button>
            </el-radio-group>
            <el-alert
              v-if="needsExplicitTaxConfirm && !headerTaxMode"
              type="warning"
              :closable="false"
              show-icon
              style="margin-top: 8px; width: 100%"
              :title="
                selectedCustomerTaxMode === 'tax_unset'
                  ? '该客户尚未设置默认计税方式，请明确选择本单「含税」或「未税」（提交时可一键补全客户档案）'
                  : '该客户为「混合（按单确认）」，请明确选择本单「含税」或「未税」'
              "
            />
          </el-form-item>

          <el-row :gutter="20">
            <el-col :span="12">
              <el-form-item label="出库单号（照纸单填写）" prop="code">
                <el-input v-model.trim="fastForm.code" size="large" placeholder="例如 O-202612-001" clearable />
              </el-form-item>
            </el-col>
            <el-col :span="12">
              <el-form-item label="出库 / 签收日期" prop="departure_time">
                <el-date-picker
                    v-model="fastForm.departure_time"
                    type="date"
                    value-format="YYYY-MM-DD"
                    placeholder="默认今天"
                    size="large"
                    style="width: 100%"
                    @change="handleSimpleDateChange"
                />
              </el-form-item>
            </el-col>
          </el-row>

          <el-form-item label="我方交易主体（选客户后自动带出，可按需改选）" prop="operating_entity_id">
            <OperatingEntitySelect
              v-model="fastForm.operating_entity_id"
              size="large"
              :auto-select-default="true"
              placeholder="请选择我方交易主体"
            />
          </el-form-item>

          <el-form-item label="出库类型（默认销售出库）" prop="type">
            <el-radio-group v-model.trim="fastForm.type" size="large" class="elder-radio-group">
              <el-radio-button
                  v-for="(item, idx) in CustomerOutbondReceiptTypes"
                  :key="idx"
                  :label="item"
                  :value="item"
              />
            </el-radio-group>
          </el-form-item>

          <!-- 低频项默认折叠，减轻视觉负担 -->
          <el-collapse v-model="showMoreSettings" class="more-collapse">
            <el-collapse-item name="more" title="更多设置（详细时间、备注、回单照片，一般不用改）">

              <el-row :gutter="16">
                <el-col :span="12">
                  <el-form-item label="拣货时间" prop="picking_time">
                    <el-date-picker
                        v-model="fastForm.picking_time"
                        type="date"
                        value-format="YYYY-MM-DD"
                        placeholder="请选择拣货日期"
                        size="large"
                        style="width: 100%"
                        @change="handlePickingTimeChange"
                    />
                  </el-form-item>
                </el-col>
                <el-col :span="12">
                  <el-form-item label="签收时间" prop="receipt_time">
                    <el-date-picker
                        v-model="fastForm.receipt_time"
                        type="date"
                        value-format="YYYY-MM-DD"
                        placeholder="默认与出库日期相同"
                        size="large"
                        style="width: 100%"
                    />
                  </el-form-item>
                </el-col>
                <el-col :span="12">
                  <el-form-item label="打包时间（可选）" prop="packing_time">
                    <el-date-picker
                        v-model="fastForm.packing_time"
                        type="date"
                        value-format="YYYY-MM-DD"
                        placeholder="可选"
                        size="large"
                        style="width: 100%"
                    />
                  </el-form-item>
                </el-col>
                <el-col :span="12">
                  <el-form-item label="称重时间（可选）" prop="weighing_time">
                    <el-date-picker
                        v-model="fastForm.weighing_time"
                        type="date"
                        value-format="YYYY-MM-DD"
                        placeholder="可选"
                        size="large"
                        style="width: 100%"
                    />
                  </el-form-item>
                </el-col>
              </el-row>

              <el-form-item label="备注（选填）">
                <el-input v-model.trim="fastForm.remark" size="large" placeholder="没有特殊说明可以不填" maxlength="500" />
              </el-form-item>

              <el-form-item label="纸质回单照片（选填，最多 10 张）">
                <ImageUpload
                    scope="outbound_receipt"
                    title="上传纸质回单"
                    :multiple="true"
                    :limit="10"
                    :urls="fastForm.annex || []"
                    @select="handleAnnexSelect"
                    @remove="handleAnnexRemove"
                />
              </el-form-item>
            </el-collapse-item>
          </el-collapse>
        </el-form>
          </div>

          <aside class="step-basic-aside">
            <RecentFrequentCustomersCard
                :selected-customer-id="fastForm.customer_id"
                :disabled="submitting"
                @select="handleRecentCustomerSelect"
            />
          </aside>
        </div>

        <div class="elder-footer">
          <el-button size="large" class="elder-btn" @click="dialogVisible = false">取消</el-button>
          <el-button
              type="primary"
              size="large"
              class="elder-btn elder-btn-primary"
              :disabled="!fastForm.customer_id"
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
            <el-tag size="large" type="info">单号：{{ fastForm.code }}</el-tag>
            <el-tag size="large" type="success" effect="dark" class="context-count">
              已选 {{ outboundMaterials.length }} 种货物
            </el-tag>
          </div>
          <el-button size="large" @click="activeStep = 0">改抬头</el-button>
        </div>

        <MaterialSelectStep
            :selected-items="outboundMaterials"
            :frequent-items="frequentMaterials"
            :frequent-loading="frequentLoading"
            :frequent-loaded="frequentLoaded"
            frequent-label="客户常拿"
            :active="activeStep === 1"
            :partner-key="fastForm.customer_id"
            section-title="已选好的签收货物"
            empty-text="还没有选货物&#10;请在左边按型号、名称或规格查找，点击明细行即可选上"
            @toggle="toggleMaterial"
            @remove="removeById"
            @clear="clearMaterials"
        />

        <div class="elder-footer">
          <el-button size="large" class="elder-btn" @click="activeStep = 0">← 上一步：改抬头</el-button>
          <el-button
              type="primary"
              size="large"
              class="elder-btn elder-btn-primary"
              :disabled="outboundMaterials.length === 0"
              @click="nextFromStep2"
          >
            下一步：填数量和单价（已选 {{ outboundMaterials.length }} 种）→
          </el-button>
        </div>
      </div>

      <!-- ============ 第三步：填数量和单价并签收 ============ -->
      <div v-show="activeStep === 2" class="step-panel">
        <div class="confirm-summary-card">
          <div class="summary-main">
            <div class="summary-line">
              <span class="summary-customer">{{ selectedCustomerName || "已选客户" }}</span>
              <el-tag size="large" type="info">{{ fastForm.code }}</el-tag>
              <el-tag size="large" type="primary">{{ fastForm.type }}</el-tag>
              <el-tag size="large" type="info">{{ fastForm.departure_time || "-" }}</el-tag>
              <el-tag v-if="unpricedCount > 0" size="large" type="warning">还有 {{ unpricedCount }} 种未填单价</el-tag>
            </div>
            <div class="summary-sub">
              点“− / +”或直接输入数字修改数量和单价，核对总金额无误后点击「确认极速签收」。
              <span v-if="fastForm.remark" class="summary-remark">备注：{{ fastForm.remark }}</span>
            </div>
            <div class="summary-quick-links">
              <el-button link type="primary" size="large" @click="activeStep = 0">修改抬头/日期/照片</el-button>
              <el-button link type="primary" size="large" @click="goStep(1)">继续加货/减货</el-button>
            </div>
          </div>
          <div class="summary-amount-box">
            <div class="amount-label">总金额</div>
            <div class="amount-value">¥ {{ totalAmount().toFixed(3) }}</div>
            <div class="amount-sub">入开票池：¥ {{ taxableAmount.toFixed(3) }}</div>
          </div>
        </div>

        <div class="step3-toolbar">
          <el-button
              icon="MagicStick"
              size="large"
              type="success"
              plain
              @click="fillLatestPrices"
          >
            一键带入客户参考价
          </el-button>
          <span class="toolbar-hint">提示：把鼠标放到单价输入框上，可查看该客户历史成交价</span>
        </div>

        <el-table border stripe :data="outboundMaterials" max-height="420" class="elder-table">
          <template #empty>
            <el-empty description="还没有选择货物，请点击“上一步”挑选" :image-size="72" />
          </template>
          <el-table-column label="序号" prop="index" width="72" align="center" />
          <el-table-column label="货物（型号 / 名称 / 规格）" min-width="230">
            <template #default="{ row }">
              <div class="table-model">{{ row.model || row.name }}</div>
              <div class="table-sub">
                {{ row.name }}
                <span v-if="row.specification"> · {{ row.specification }}</span>
              </div>
            </template>
          </el-table-column>
          <el-table-column label="数量" width="250" align="center">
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
          <el-table-column label="出库单价" width="230" align="center">
            <template #default="{ row }">
              <el-popover
                  placement="top"
                  :title="`[${row.name}] 历史价格：`"
                  :width="320"
                  trigger="hover"
                  @beforeEnter="getPrices(row.material_id)"
              >
                <template #reference>
                  <el-input-number
                      v-model.trim="row.price"
                      :controls="false"
                      :precision="3"
                      :step="10"
                      :min="0"
                      size="large"
                      class="price-input"
                  />
                </template>
                <template v-if="prices?.length > 0">
                  <el-tag
                      v-for="(one, idx) in prices"
                      :key="idx"
                      class="m-x-1 price-tag"
                      size="large"
                      closable
                      @click="row.price = one.price"
                      @close="removeMaterialPrice(row.material_id, fastForm.customer_id, one.price)"
                  >
                    {{ Number(one.price || 0).toFixed(3) }} ({{ nameEncrypt(one.customer_name) }}) [{{ DateFormat(one.since) }}]
                  </el-tag>
                </template>
                <el-text v-else size="small">暂无历史价格</el-text>
              </el-popover>
            </template>
          </el-table-column>
          <el-table-column label="含税开票" width="110" align="center">
            <template #default="{ row }">
              <el-checkbox
                  size="large"
                  :model-value="(row.tax_mode || headerTaxMode) === 'tax_included'"
                  @update:model-value="(val: any) => { row.tax_mode = val ? 'tax_included' : 'tax_excluded' }"
              >含税</el-checkbox>
            </template>
          </el-table-column>
          <el-table-column label="金额" width="140" align="right">
            <template #default="{ row }">
              <span class="row-amount">¥ {{ NP.times(Number(row.price || 0), Number(row.quantity || 0)).toFixed(3) }}</span>
            </template>
          </el-table-column>
          <el-table-column label="操作" width="96" align="center">
            <template #default="{ $index }">
              <el-button type="danger" plain size="default" @click="removeMaterial($index)">删除</el-button>
            </template>
          </el-table-column>
        </el-table>

        <div class="elder-footer">
          <el-button size="large" class="elder-btn" @click="goStep(1)">← 上一步：改货物</el-button>
          <el-button size="large" class="elder-btn" @click="dialogVisible = false">取消</el-button>
          <el-button
              icon="Select"
              type="primary"
              size="large"
              class="elder-btn elder-btn-primary"
              :loading="submitting"
              @click="submit"
          >
            确认极速签收
          </el-button>
        </div>
      </div>
    </div>
  </el-dialog>
  <TaxConfirmDialog ref="taxConfirmRef" />
</template>

<style scoped lang="scss">
.elder-fast {
  font-size: 16px;
  color: var(--zs-ink);
}

.top-warn {
  margin-bottom: 12px;

  :deep(.el-alert__title) {
    font-size: 15px;
    font-weight: 600;
  }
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
  min-height: 440px;
}

/* 第一步：主表单 + 右侧高频客户双栏 */
.step-basic {
  width: 100%;
  max-width: 1160px;
  padding-top: 6px;
  margin: 0 auto;
}

.step-basic-layout {
  display: grid;
  grid-template-columns: minmax(0, 1fr) 340px;
  gap: 24px;
  align-items: start;
}

.step-basic-main,
.step-basic-aside {
  min-width: 0;
}

@media (max-width: 960px) {
  .step-basic-layout {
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
  margin-bottom: 20px;
  font-size: 15px;
  color: var(--zs-ink-muted);
}

.basic-form {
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
  flex-wrap: wrap;
  gap: 12px;
  align-items: center;
  padding: 14px 18px;
  margin-bottom: 18px;
  background-color: var(--zs-success-soft);
  border: 2px solid var(--zs-success);
  border-radius: 10px;
}

.selected-customer-badge {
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

.tax-tag {
  margin-left: auto;
  font-size: 14px;
  font-weight: 600;
}

.elder-radio-group {
  :deep(.el-radio-button__inner) {
    padding: 12px 24px;
    font-size: 16px;
  }
}

.more-collapse {
  margin-top: 10px;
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
    padding: 16px 12px 6px;
  }
}

/* 第二步 */
.step-context-bar {
  display: flex;
  gap: 12px;
  align-items: center;
  justify-content: space-between;
  padding: 12px 16px;
  margin-bottom: 12px;
  background-color: var(--zs-brand-soft);
  border: 1px solid var(--zs-brand-border);
  border-radius: 10px;
}

.context-left {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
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

/* 第三步 */
.confirm-summary-card {
  display: flex;
  gap: 18px;
  align-items: center;
  justify-content: space-between;
  padding: 14px 18px;
  margin-bottom: 12px;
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

.summary-amount-box {
  flex-shrink: 0;
  padding: 8px 16px;
  text-align: right;
  background-color: var(--zs-surface);
  border: 1px solid var(--zs-brand-border);
  border-radius: 8px;
}

.amount-label {
  font-size: 13px;
  color: var(--zs-ink-muted);
}

.amount-value {
  font-family: var(--zs-font-num);
  font-size: 26px;
  font-weight: 800;
  font-variant-numeric: tabular-nums;
  line-height: 1.25;
  color: var(--zs-danger);
}

.amount-sub {
  font-family: var(--zs-font-num);
  font-size: 13px;
  font-variant-numeric: tabular-nums;
  color: var(--zs-brand);
}

.step3-toolbar {
  display: flex;
  flex-wrap: wrap;
  gap: 14px;
  align-items: center;
  margin-bottom: 12px;
}

.toolbar-hint {
  font-size: 14px;
  color: var(--zs-ink-muted);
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
  gap: 8px;
  align-items: center;
  justify-content: center;
}

.qty-input {
  width: 170px;

  :deep(.el-input__inner) {
    font-size: 18px;
    font-weight: 700;
  }
}

.price-input {
  width: 160px;

  :deep(.el-input__inner) {
    font-size: 18px;
    font-weight: 700;
  }
}

.unit-text {
  font-size: 16px;
  font-weight: 700;
  color: var(--zs-ink-secondary);
}

.row-amount {
  font-family: var(--zs-font-num);
  font-size: 17px;
  font-weight: 700;
  font-variant-numeric: tabular-nums;
  color: var(--zs-ink);
}

.price-tag {
  margin: 2px;
  cursor: pointer;
}

/* 底部大号按钮栏 */
.elder-footer {
  display: flex;
  flex-wrap: wrap;
  gap: 14px;
  justify-content: flex-end;
  padding-top: 20px;
  margin-top: auto;
}

.elder-btn {
  min-height: 46px;
  padding: 12px 24px;
  font-size: 16px;
  font-weight: 600;
}

.elder-btn-primary {
  min-width: 210px;
}
</style>
