<!-- 财务一步带价录单（直达已核验并入账 · 适老化三步引导） -->
<script setup lang="ts">
import { computed, reactive, ref, watch } from "vue";
import { ElMessage, FormInstance, FormRules } from "element-plus";
import NP from "number-precision";
import { useAuthStore } from "@/store/modules/auth.ts";
import { InboundReceiptTypes } from "@/enums/inbound.ts";
import {
  type PartnerDefaultTaxMode,
  isExplicitDocumentTaxMode,
  normalizePartnerTaxMode,
  partnerRequiresExplicitTaxConfirm,
  partnerTaxModeShortLabel,
  partnerTaxModeTagType,
} from "@/enums/tax.ts";
import TaxConfirmDialog from "@/components/Tax/TaxConfirmDialog.vue";
import { applyPartnerDefaultTaxMode, type TaxConfirmDialogExpose } from "@/components/Tax/taxConfirm.ts";
import {
  reqFastInboundReceipt,
  reqInboundLatestPrices,
  reqInboundPartnerMaterials,
  reqInboundReceipts,
} from "@/api/inbound";
import type { InboundReceipt, InboundRecentSupplierItem, TaxMode } from "@/api/inbound/types.ts";
import type { Supplier } from "@/api/supplier/types.ts";
import type { Customer } from "@/api/customer/types.ts";
import type { Carrier } from "@/api/carrier/types.ts";
import type { OperatingEntityOption } from "@/api/operating_entity/types.ts";
import type { Material } from "@/api/material/types.ts";
import SupplierListItem from "@/components/Supplier/SupplierListItem.vue";
import RecentFrequentSuppliersCard from "@/components/Supplier/RecentFrequentSuppliersCard.vue";
import CustomerListItem from "@/components/Customer/CustomerListItem.vue";
import CarrierPageItem from "@/components/Carrier/CarrierPageItem.vue";
import MaterialSelectStep, {
  type FrequentMaterialSourceItem,
} from "@/components/Material/MaterialSelectStep.vue";
import { beijingStartOfDayUnix, DateFormat } from "@/utils/time.ts";

defineOptions({ name: "FastInbound" });

const emit = defineEmits<{
  success: [];
  cancel: [];
}>();

const authStore = useAuthStore();
const taxConfirmRef = ref<TaxConfirmDialogExpose | null>(null);
const ossDomain = import.meta.env.VITE_OSS_DOMAIN as string;
const activeStep = ref(0); // 0: 往来单位和抬头, 1: 选货物, 2: 填数量和单价
const showMoreSettings = ref<string[]>([]);
const formRef = ref<FormInstance>();
const submitting = ref(false);
const loadingPrices = ref(false);
const uploadingAnnex = ref(false);
const selectedPartnerName = ref("");
const selectedPartnerTaxMode = ref<PartnerDefaultTaxMode>("tax_unset");
const selectedCarrierName = ref("");
const entityOptions = ref<OperatingEntityOption[]>([]);

interface FastLine {
  material_id: string;
  name: string;
  model: string;
  specification: string;
  unit: string;
  quantity?: number;
  price: number;
  tax_mode: "" | TaxMode;
  priceAutoFetched?: boolean;
}

const form = reactive({
  code: "",
  type: "采购入库",
  supplier_id: "",
  customer_id: "",
  operating_entity_id: "",
  receiving_date: DateFormat(beijingStartOfDayUnix()),
  tax_mode: "" as "" | TaxMode,
  carrier_id: "",
  carrier_cost: 0,
  other_cost: 0,
  annex: [] as string[],
  remark: "",
});

const lines = ref<FastLine[]>([]);
const historyReceipts = ref<InboundReceipt[]>([]);
const historyReceiptCode = ref("");
let historyRequestSeq = 0;
let priceRequestSeq = 0;

const isReturn = computed(() => form.type === "退货入库");
const partnerRoleLabel = computed(() => (isReturn.value ? "退货客户" : "供应商"));
const partnerId = computed(() => (isReturn.value ? form.customer_id : form.supplier_id));
const canEditCurrentPartner = computed(() =>
  authStore.authButtonListGet.some(
    (item) =>
      item.perms ===
      (isReturn.value ? "business_partner:customer:edit" : "business_partner:supplier:edit"),
  ),
);
const needsExplicitTaxConfirm = computed(() =>
  partnerRequiresExplicitTaxConfirm(selectedPartnerTaxMode.value),
);
const selectedIds = computed(() => new Set(lines.value.map((l) => l.material_id)));

const totalAmount = computed(() =>
  lines.value.reduce(
    (s, r) => NP.plus(s, NP.times(Number(r.quantity || 0), Number(r.price || 0))),
    0,
  ),
);
const taxableAmount = computed(() =>
  lines.value.reduce(
    (s, r) =>
      r.tax_mode === "tax_included"
        ? NP.plus(s, NP.times(Number(r.quantity || 0), Number(r.price || 0)))
        : s,
    0,
  ),
);
const unpricedCount = computed(
  () => lines.value.filter((l) => Number(l.price || 0) <= 0).length,
);

const moreCollapseTitle = computed(() => {
  const extras: string[] = [];
  if (selectedCarrierName.value) extras.push(`承运商：${selectedCarrierName.value}`);
  if (Number(form.carrier_cost || 0) > 0) extras.push(`运费 ¥${Number(form.carrier_cost).toFixed(3)}`);
  if (Number(form.other_cost || 0) > 0) extras.push(`杂费 ¥${Number(form.other_cost).toFixed(3)}`);
  if (form.annex.length > 0) extras.push(`${form.annex.length} 张单据照片`);
  if (form.remark.trim()) extras.push("已填备注");
  return extras.length > 0
    ? `更多设置（承运商、费用、备注、照片 · ${extras.join(" / ")}）`
    : "更多设置（承运商、运费/杂费、备注、送货单照片，一般不用改）";
});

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
        const dateStr = String(value || "").trim();
        if (!dateStr) callback(new Error("请选择入库日期"));
        else if (dateStr > DateFormat(beijingStartOfDayUnix())) callback(new Error("入库日期不能超过今天"));
        else callback();
      },
      trigger: ["blur", "change"],
    },
  ],
});

const applyPartnerEntity = (entityId?: string) => {
  if (entityId) {
    form.operating_entity_id = entityId;
    return;
  }
  if (!form.operating_entity_id && entityOptions.value.length > 0) {
    const def =
      entityOptions.value.find((item) => item.is_default && item.status === "active") ||
      entityOptions.value[0];
    if (def) {
      form.operating_entity_id = def.id;
    }
  }
};

const handleEntityOptionsLoaded = (opts: OperatingEntityOption[]) => {
  entityOptions.value = opts;
};

const applyHeaderTaxMode = (mode: "" | TaxMode) => {
  form.tax_mode = mode;
  lines.value.forEach((l) => {
    l.tax_mode = mode;
  });
};

const applyDefaultTax = (mode?: string) => {
  const partnerMode = normalizePartnerTaxMode(mode);
  selectedPartnerTaxMode.value = partnerMode;
  if (partnerMode === "tax_included" || partnerMode === "tax_excluded") {
    applyHeaderTaxMode(partnerMode);
  } else {
    applyHeaderTaxMode("");
  }
};

const handleSupplierSelect = (supplier: Supplier | undefined) => {
  selectedPartnerName.value = supplier?.name || "";
  if (supplier) {
    applyDefaultTax(supplier.default_tax_mode);
    applyPartnerEntity(supplier.operating_entity_id);
  } else {
    selectedPartnerTaxMode.value = "tax_unset";
    applyHeaderTaxMode("");
  }
};

const handleRecentSupplierSelect = (item: InboundRecentSupplierItem) => {
  if (isReturn.value) return;
  form.supplier_id = item.supplier_id;
  selectedPartnerName.value = item.supplier_name || "";
  applyDefaultTax(item.default_tax_mode);
  applyPartnerEntity(item.operating_entity_id);
  formRef.value?.clearValidate("supplier_id");
};

const handleCustomerSelect = (customer: Customer | undefined) => {
  selectedPartnerName.value = customer?.name || "";
  if (customer) {
    applyDefaultTax(customer.default_tax_mode);
    applyPartnerEntity(customer.operating_entity_id);
  } else {
    selectedPartnerTaxMode.value = "tax_unset";
    applyHeaderTaxMode("");
  }
};

const handleCarrierSelect = (carrier: Carrier | undefined) => {
  selectedCarrierName.value = carrier?.name || "";
};

const handleTypeChange = () => {
  if (isReturn.value) {
    if (form.supplier_id) {
      form.supplier_id = "";
      selectedPartnerName.value = "";
      selectedPartnerTaxMode.value = "tax_unset";
      applyHeaderTaxMode("");
    }
  } else if (form.customer_id) {
    form.customer_id = "";
    selectedPartnerName.value = "";
    selectedPartnerTaxMode.value = "tax_unset";
    applyHeaderTaxMode("");
  }
};

const frequentMaterials = ref<FrequentMaterialSourceItem[]>([]);
const frequentLoading = ref(false);
const frequentLoaded = ref(false);
let frequentRequestSeq = 0;

const loadPartnerMaterials = async () => {
  const seq = ++frequentRequestSeq;
  frequentMaterials.value = [];
  frequentLoaded.value = false;
  const currentPartnerId = partnerId.value;
  if (!currentPartnerId) {
    frequentLoading.value = false;
    return;
  }

  frequentLoading.value = true;
  try {
    const res = await reqInboundPartnerMaterials({
      type: form.type,
      supplier_id: isReturn.value ? undefined : currentPartnerId,
      customer_id: isReturn.value ? currentPartnerId : undefined,
      limit: 80,
    });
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
        history_count: item.inbound_count,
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

const loadHistoryReceipts = async () => {
  const seq = ++historyRequestSeq;
  historyReceipts.value = [];
  historyReceiptCode.value = "";
  const currentPartnerId = partnerId.value;
  if (!currentPartnerId) return;

  try {
    const res = await reqInboundReceipts({
      page: 1,
      size: 10,
      type: form.type,
      supplier_id: isReturn.value ? undefined : currentPartnerId,
      customer_id: isReturn.value ? currentPartnerId : undefined,
    });
    if (seq !== historyRequestSeq) return;
    if (res.code === 200) {
      historyReceipts.value = (res.data.list || []).filter(
        (r) => (r.materials?.length || 0) > 0,
      );
    }
  } catch {
    if (seq === historyRequestSeq) {
      historyReceipts.value = [];
    }
  }
};

watch(
  () => [form.type, form.supplier_id, form.customer_id] as const,
  () => {
    if (!partnerId.value) {
      selectedPartnerName.value = "";
    }
    // 切换类型或往来单位后，允许下次进第 3 步重新带入新往来单位的参考价
    lines.value.forEach((l) => {
      l.priceAutoFetched = false;
    });
    void loadHistoryReceipts();
    void loadPartnerMaterials();
  },
);

const toggleMaterial = (target: Material) => {
  const existingIndex = lines.value.findIndex((l) => l.material_id === target.id);
  if (existingIndex >= 0) {
    lines.value.splice(existingIndex, 1);
    return;
  }
  lines.value.push({
    material_id: target.id,
    name: target.name,
    model: target.model,
    specification: target.specification || "",
    unit: target.unit,
    quantity: undefined,
    price: 0,
    tax_mode: form.tax_mode,
    priceAutoFetched: false,
  });
};

const removeById = (materialId: string) => {
  lines.value = lines.value.filter((l) => l.material_id !== materialId);
};

const removeLine = (index: number) => {
  lines.value.splice(index, 1);
};

const clearLines = () => {
  lines.value = [];
};

const copyHistoryReceipt = (receiptCode: string) => {
  if (!receiptCode) return;
  const matched = historyReceipts.value.find((r) => r.code === receiptCode);
  historyReceiptCode.value = "";
  if (!matched) return;

  let added = 0;
  for (const m of matched.materials || []) {
    if (!m.id || selectedIds.value.has(m.id)) continue;
    const qty = Number(m.quantity || m.actual_quantity || m.estimated_quantity || 0);
    lines.value.push({
      material_id: m.id,
      name: m.name,
      model: m.model,
      specification: m.specification || "",
      unit: m.unit,
      quantity: qty > 0 ? qty : undefined,
      price: 0,
      tax_mode: form.tax_mode,
      priceAutoFetched: false,
    });
    added++;
  }
  if (added > 0) {
    ElMessage.success(`已复制 ${added} 种货物，进入下一步将自动尝试带入参考价`);
  } else {
    ElMessage.info("上次单子里的货物都已经选过了");
  }
};

const fetchReferencePrices = async (mode: "auto" | "manual") => {
  if (!partnerId.value) {
    if (mode === "manual") ElMessage.warning(`请先选择${partnerRoleLabel.value}`);
    return;
  }
  const targets =
    mode === "auto"
      ? lines.value.filter((l) => !l.priceAutoFetched && Number(l.price || 0) <= 0)
      : lines.value.filter((l) => Number(l.price || 0) <= 0);

  if (targets.length === 0) {
    if (mode === "manual") {
      ElMessage.info(lines.value.length === 0 ? "请先选择货物" : "所有货物均已填写单价");
    }
    return;
  }

  const seq = ++priceRequestSeq;
  loadingPrices.value = true;
  try {
    const res = await reqInboundLatestPrices({
      type: form.type,
      supplier_id: isReturn.value ? undefined : form.supplier_id,
      customer_id: isReturn.value ? form.customer_id : undefined,
      material_ids: targets.map((l) => l.material_id),
    });
    if (seq !== priceRequestSeq) return;
    if (res.code !== 200) {
      if (mode === "manual") ElMessage.error(res.msg || "查询参考价失败");
      return;
    }
    const map = new Map((res.data || []).map((item) => [item.material_id, item]));
    let filled = 0;
    targets.forEach((line) => {
      line.priceAutoFetched = true;
      const info = map.get(line.material_id);
      if (info && info.price > 0 && Number(line.price || 0) <= 0) {
        line.price = info.price;
        if (info.tax_mode && !needsExplicitTaxConfirm.value) {
          line.tax_mode = info.tax_mode;
        }
        filled++;
      }
    });
    if (mode === "manual") {
      ElMessage.success(
        filled > 0 ? `已自动带入 ${filled} 种货物的参考单价` : "暂无可带入的参考单价",
      );
    } else if (filled > 0) {
      ElMessage.success(`已自动带入 ${filled} 种货物的往来参考价`);
    }
  } finally {
    if (seq === priceRequestSeq) {
      loadingPrices.value = false;
    }
  }
};

const annexFullUrl = (key: string) =>
  /^https?:\/\//i.test(key) ? key : `${ossDomain}${key.replace(/^\/+/, "")}`;

const annexThumbUrl = (key: string) => {
  const base = annexFullUrl(key);
  return base.toLowerCase().endsWith(".svg") ? base : `${base}_148x148`;
};

const handleAnnexSelect = (key: string) => {
  if (key && !form.annex.includes(key)) form.annex.push(key);
};
const handleAnnexRemove = (key: string) => {
  form.annex = form.annex.filter((u) => u !== key);
};

const validateStep1 = async (): Promise<boolean> => {
  if (!partnerId.value) {
    ElMessage.warning(`请先选择${partnerRoleLabel.value}`);
    return false;
  }
  const valid = await formRef.value?.validate().catch(() => false);
  if (!valid) return false;
  if (!isExplicitDocumentTaxMode(form.tax_mode)) {
    ElMessage.warning("请先明确选择本单计税方式（含税或未税）");
    return false;
  }
  return true;
};

const enterStep3 = () => {
  activeStep.value = 2;
  void fetchReferencePrices("auto");
};

const goStep = async (target: number) => {
  if (target === activeStep.value) return;
  if (target === 0) {
    activeStep.value = 0;
    return;
  }
  if (!(await validateStep1())) {
    activeStep.value = 0;
    return;
  }
  if (target === 2) {
    if (lines.value.length === 0) {
      ElMessage.warning("请至少选择一种入库货物");
      return;
    }
    enterStep3();
    return;
  }
  activeStep.value = target;
};

const nextFromStep1 = async () => {
  if (!(await validateStep1())) return;
  activeStep.value = 1;
};

const nextFromStep2 = () => {
  if (lines.value.length === 0) {
    ElMessage.warning("请至少选择一种入库货物");
    return;
  }
  enterStep3();
};

const openMoreSettingsInStep1 = () => {
  if (!showMoreSettings.value.includes("more")) {
    showMoreSettings.value = ["more"];
  }
  activeStep.value = 0;
};

const submit = async () => {
  if (submitting.value) return;
  if (uploadingAnnex.value) {
    ElMessage.warning("送货单照片正在上传，请稍候再提交");
    return;
  }
  if (!(await validateStep1())) {
    activeStep.value = 0;
    return;
  }
  if (lines.value.length === 0) {
    activeStep.value = 1;
    ElMessage.warning("请至少选择一种入库货物");
    return;
  }
  for (let i = 0; i < lines.value.length; i++) {
    const line = lines.value[i];
    const qty = Number(line.quantity);
    if (line.quantity == null || !Number.isFinite(qty) || qty <= 0) {
      ElMessage.warning(
        line.quantity == null
          ? `请填写第 ${i + 1} 行「${line.name}」的实收数量`
          : `第 ${i + 1} 行「${line.name}」实收数量必须大于 0`,
      );
      return;
    }
    if (!Number.isFinite(Number(line.price)) || Number(line.price) < 0) {
      ElMessage.warning(`第 ${i + 1} 行「${line.name}」单价不能小于 0`);
      return;
    }
  }

  if (!isExplicitDocumentTaxMode(form.tax_mode)) {
    activeStep.value = 0;
    ElMessage.warning("请先明确选择本单计税方式（含税或未税）");
    return;
  }
  const effectiveHeaderTax: TaxMode = form.tax_mode;

  let savePartnerDefaultMode: PartnerDefaultTaxMode | undefined;
  if (needsExplicitTaxConfirm.value && taxConfirmRef.value) {
    let includedLineCount = 0;
    let excludedLineCount = 0;
    let includedAmount = 0;
    let excludedAmount = 0;
    for (const l of lines.value) {
      const m = isExplicitDocumentTaxMode(l.tax_mode) ? l.tax_mode : effectiveHeaderTax;
      const amt = NP.times(Number(l.quantity || 0), Number(l.price || 0));
      if (m === "tax_excluded") {
        excludedLineCount += 1;
        excludedAmount = NP.plus(excludedAmount, amt);
      } else {
        includedLineCount += 1;
        includedAmount = NP.plus(includedAmount, amt);
      }
    }
    const confirmRes = await taxConfirmRef.value.open({
      partnerKind: isReturn.value ? "customer" : "supplier",
      partnerName: selectedPartnerName.value || `当前${partnerRoleLabel.value}`,
      partnerDefaultTaxMode: selectedPartnerTaxMode.value,
      headerTaxMode: effectiveHeaderTax,
      includedLineCount,
      excludedLineCount,
      includedAmount,
      excludedAmount,
      canSavePartnerDefault: canEditCurrentPartner.value,
      confirmButtonText: "确认录单并入账",
    });
    if (!confirmRes.confirmed) return;
    savePartnerDefaultMode = confirmRes.savePartnerDefaultMode;
  }

  submitting.value = true;
  try {
    const res = await reqFastInboundReceipt({
      code: form.code.trim() || undefined,
      type: form.type,
      supplier_id: isReturn.value ? undefined : form.supplier_id,
      customer_id: isReturn.value ? form.customer_id : undefined,
      operating_entity_id: form.operating_entity_id || undefined,
      receiving_date: (form.receiving_date || "").trim(),
      tax_mode: effectiveHeaderTax,
      carrier_id: form.carrier_id || undefined,
      carrier_cost: Number(form.carrier_cost || 0),
      other_cost: Number(form.other_cost || 0),
      annex: form.annex,
      remark: form.remark.trim(),
      materials: lines.value.map((l) => ({
        material_id: l.material_id,
        quantity: Number(l.quantity),
        price: Number(l.price || 0),
        tax_mode: isExplicitDocumentTaxMode(l.tax_mode) ? l.tax_mode : effectiveHeaderTax,
      })),
    });
    if (res.code === 200) {
      ElMessage.success(res.msg || "一步入库并入账成功");
      if (savePartnerDefaultMode) {
        await applyPartnerDefaultTaxMode(
          isReturn.value ? "customer" : "supplier",
          partnerId.value,
          selectedPartnerName.value || `当前${partnerRoleLabel.value}`,
          savePartnerDefaultMode,
        );
      }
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
  <div class="elder-fast-inbound">
    <el-alert
      type="warning"
      :closable="false"
      show-icon
      class="top-warn"
      title="财务一步带价录单：保存后直接为「已核验入账」状态；采购/外协全定价自动增加供应商应付（仅计物料金额，不含第三方运费），退货全定价自动冲减客户应收。"
    />

    <!-- 清晰的大号三步引导条 -->
    <div class="steps-shell">
      <el-steps :active="activeStep" finish-status="success" align-center class="elder-steps">
        <el-step title="第一步：往来单位和抬头" description="填单据抬头" @click="goStep(0)" />
        <el-step title="第二步：选入库货物" description="筛选并选货" @click="goStep(1)" />
        <el-step title="第三步：填数量和单价" description="核对金额并入账" @click="goStep(2)" />
      </el-steps>
    </div>

    <!-- ============ 第一步：往来单位和抬头 ============ -->
    <div v-show="activeStep === 0" class="step-panel step-basic" :class="{ 'has-recent-aside': !isReturn }">
      <div class="step-basic-layout" :class="{ 'has-aside': !isReturn }">
        <div class="step-basic-main">
          <div class="step-heading">请填写本次入库抬头信息</div>
          <div class="step-subheading">只需选入库类型、来货单位和日期，运费与照片等可在下方展开补充</div>

          <el-form
        ref="formRef"
        :model="form"
        :rules="rules"
        label-position="top"
        size="large"
        class="basic-form"
      >
        <el-form-item label="入库类型（默认采购入库）" prop="type" class="type-item">
          <el-radio-group
            v-model="form.type"
            size="large"
            class="elder-radio-group"
            @change="handleTypeChange"
          >
            <el-radio-button
              v-for="t in InboundReceiptTypes"
              :key="t"
              :label="t"
              :value="t"
            />
          </el-radio-group>
        </el-form-item>

        <SupplierListItem
          v-if="!isReturn"
          :form="form"
          size="large"
          placeholder="点击这里选择供应商，或直接打字搜索"
          @select="handleSupplierSelect"
        />
        <CustomerListItem
          v-else
          :form="form"
          size="large"
          placeholder="点击这里选择退货客户，或直接打字搜索"
          @select="handleCustomerSelect"
        />

        <div v-if="partnerId" class="selected-partner-card">
          <span class="selected-partner-badge">✓ 已选{{ partnerRoleLabel }}</span>
          <span class="selected-partner-name">{{ selectedPartnerName || `已选中${partnerRoleLabel}` }}</span>
          <el-tag
            size="large"
            :type="partnerTaxModeTagType(selectedPartnerTaxMode)"
            :effect="selectedPartnerTaxMode === 'tax_unset' ? 'dark' : 'light'"
            class="tax-tag"
          >
            档案：{{ partnerTaxModeShortLabel(selectedPartnerTaxMode) }}
          </el-tag>
        </div>

        <el-form-item
          v-if="partnerId"
          label="本单计税方式（选往来单位后自动带出；未设置/混合需手动选择，单张可随时切换）"
        >
          <el-radio-group
            :model-value="form.tax_mode"
            size="large"
            class="elder-radio-group"
            @update:model-value="(v: any) => applyHeaderTaxMode(v)"
          >
            <el-radio-button value="tax_included">含税（入开票池）</el-radio-button>
            <el-radio-button value="tax_excluded">未税（不入票池）</el-radio-button>
          </el-radio-group>
          <el-alert
            v-if="needsExplicitTaxConfirm && !form.tax_mode"
            type="warning"
            :closable="false"
            show-icon
            style="margin-top: 8px; width: 100%"
            :title="
              selectedPartnerTaxMode === 'tax_unset'
                ? `该${partnerRoleLabel}尚未设置默认计税方式，请明确选择本单「含税」或「未税」（提交时可一键补全档案）`
                : `该${partnerRoleLabel}为「混合（按单确认）」，请明确选择本单「含税」或「未税」`
            "
          />
        </el-form-item>

        <el-row :gutter="20">
          <el-col :span="12">
            <el-form-item label="入库单号（留空自动生成）" prop="code">
              <el-input
                v-model.trim="form.code"
                size="large"
                placeholder="留空自动生成 I-YYMM-001"
                clearable
              />
            </el-form-item>
          </el-col>
          <el-col :span="12">
            <el-form-item label="入库日期（默认今天）" prop="receiving_date">
              <el-date-picker
                v-model="form.receiving_date"
                type="date"
                value-format="YYYY-MM-DD"
                placeholder="默认今天"
                size="large"
                style="width: 100%"
              />
            </el-form-item>
          </el-col>
        </el-row>

        <el-form-item label="我方交易主体（选往来单位后自动带出，可按需改选）" prop="operating_entity_id">
          <OperatingEntitySelect
            v-model="form.operating_entity_id"
            size="large"
            :auto-select-default="true"
            placeholder="请选择我方交易主体"
            @loaded="handleEntityOptionsLoaded"
          />
        </el-form-item>

        <!-- 低频项默认折叠，减轻视觉负担 -->
        <el-collapse v-model="showMoreSettings" class="more-collapse">
          <el-collapse-item name="more" :title="moreCollapseTitle">

            <el-row :gutter="16">
              <el-col :span="10">
                <CarrierPageItem
                  :form="form"
                  size="large"
                  placeholder="可选，搜索承运商"
                  @select="handleCarrierSelect"
                />
              </el-col>
              <el-col :span="7">
                <el-form-item label="运费（独立，不计应付）">
                  <el-input-number
                    v-model="form.carrier_cost"
                    :min="0"
                    :precision="3"
                    :controls="false"
                    size="large"
                    style="width: 100%"
                  />
                </el-form-item>
              </el-col>
              <el-col :span="7">
                <el-form-item label="其他费用">
                  <el-input-number
                    v-model="form.other_cost"
                    :min="0"
                    :precision="3"
                    :controls="false"
                    size="large"
                    style="width: 100%"
                  />
                </el-form-item>
              </el-col>
            </el-row>

            <el-form-item label="备注（选填）">
              <el-input
                v-model.trim="form.remark"
                size="large"
                placeholder="没有特殊说明可以不填"
                maxlength="500"
              />
            </el-form-item>

            <el-form-item label="送货单 / 退货单照片（选填，最多 10 张）">
              <div class="annex-body">
                <ImageUpload
                  scope="inbound_receipt"
                  title="上传送货单/退货单照片"
                  :multiple="true"
                  :limit="10"
                  :urls="form.annex"
                  @select="handleAnnexSelect"
                  @remove="handleAnnexRemove"
                  @uploading="(val: boolean) => (uploadingAnnex = val)"
                />
                <div v-if="form.annex.length > 0" class="thumb-grid">
                  <div v-for="(img, idx) in form.annex" :key="img" class="thumb-card">
                    <el-image
                      :src="annexThumbUrl(img)"
                      :preview-src-list="form.annex.map(annexFullUrl)"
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
          </el-collapse-item>
        </el-collapse>
      </el-form>
        </div>

        <aside v-if="!isReturn" class="step-basic-aside">
          <RecentFrequentSuppliersCard
            :selected-supplier-id="form.supplier_id"
            :disabled="submitting"
            @select="handleRecentSupplierSelect"
          />
        </aside>
      </div>

      <div class="elder-footer">
        <el-button size="large" class="elder-btn" @click="emit('cancel')">取消</el-button>
        <el-button
          type="primary"
          size="large"
          class="elder-btn elder-btn-primary"
          :disabled="!partnerId"
          @click="nextFromStep1"
        >
          下一步：选入库货物 →
        </el-button>
      </div>
    </div>

    <!-- ============ 第二步：选入库货物 ============ -->
    <div v-show="activeStep === 1" class="step-panel">
      <div class="step-context-bar">
        <div class="context-left">
          <span class="context-partner">
            {{ partnerRoleLabel }}：<strong>{{ selectedPartnerName || `已选${partnerRoleLabel}` }}</strong>
          </span>
          <el-tag size="large" type="primary">{{ form.type }}</el-tag>
          <el-tag v-if="form.code.trim()" size="large" type="info">单号：{{ form.code.trim() }}</el-tag>
          <el-tag size="large" type="success" effect="dark" class="context-count">
            已选 {{ lines.length }} 种货物
          </el-tag>
        </div>
        <div class="context-right">
          <el-select
            v-if="historyReceipts.length > 0"
            v-model="historyReceiptCode"
            size="large"
            clearable
            class="tool-history"
            placeholder="复制上次的货"
            @change="copyHistoryReceipt"
          >
            <el-option
              v-for="ord in historyReceipts"
              :key="ord.id || ord.code"
              :value="ord.code"
              :label="`${ord.code}（${DateFormat(ord.receiving_date || ord.created_at || 0)}）`"
            />
          </el-select>
          <el-button size="large" @click="activeStep = 0">改抬头</el-button>
        </div>
      </div>

      <MaterialSelectStep
        :selected-items="lines"
        :frequent-items="frequentMaterials"
        :frequent-loading="frequentLoading"
        :frequent-loaded="frequentLoaded"
        :frequent-label="isReturn ? '常退货物' : '常供货物'"
        :active="activeStep === 1"
        :partner-key="`${form.type}:${partnerId}`"
        section-title="已选好的入库货物"
        empty-text="还没有选货物&#10;请在左边按型号、名称或规格查找，点击明细行即可选上"
        @toggle="toggleMaterial"
        @remove="removeById"
        @clear="clearLines"
      />

      <div class="elder-footer">
        <el-button size="large" class="elder-btn" @click="activeStep = 0">← 上一步：改抬头</el-button>
        <el-button
          type="primary"
          size="large"
          class="elder-btn elder-btn-primary"
          :disabled="lines.length === 0"
          @click="nextFromStep2"
        >
          下一步：填数量和单价（已选 {{ lines.length }} 种）→
        </el-button>
      </div>
    </div>

    <!-- ============ 第三步：填数量、单价并核对入账 ============ -->
    <div v-show="activeStep === 2" class="step-panel">
      <div class="confirm-summary-card">
        <div class="summary-main">
          <div class="summary-line">
            <span class="summary-partner">{{ selectedPartnerName || `已选${partnerRoleLabel}` }}</span>
            <el-tag size="large" type="primary">{{ form.type }}</el-tag>
            <el-tag size="large" type="info">{{ form.code.trim() || "单号自动生成" }}</el-tag>
            <el-tag size="large" type="info">{{ form.receiving_date || "-" }}</el-tag>
            <el-tag v-if="unpricedCount > 0" size="large" type="warning">
              还有 {{ unpricedCount }} 种未填单价
            </el-tag>
            <el-tag v-if="form.annex.length > 0" size="large" type="success">
              已附 {{ form.annex.length }} 张照片
            </el-tag>
          </div>
          <div class="summary-sub">
            点“− / +”或直接输入数字修改数量和单价，核对总金额无误后点击「确认录单并入账」。
            <span v-if="form.remark" class="summary-remark">备注：{{ form.remark }}</span>
          </div>
          <div class="summary-quick-links">
            <el-button link type="primary" size="large" @click="activeStep = 0">修改抬头/日期</el-button>
            <el-button link type="primary" size="large" @click="openMoreSettingsInStep1">
              补充运费/承运商/照片
            </el-button>
            <el-button link type="primary" size="large" @click="activeStep = 1">继续加货/减货</el-button>
          </div>
        </div>
        <div class="summary-amount-box">
          <div class="amount-label">物料金额合计</div>
          <div class="amount-value">¥ {{ totalAmount.toFixed(3) }}</div>
          <div class="amount-sub">入发票池：¥ {{ taxableAmount.toFixed(3) }}</div>
          <div
            v-if="Number(form.carrier_cost || 0) > 0 || Number(form.other_cost || 0) > 0"
            class="amount-extra"
          >
            运费 ¥{{ Number(form.carrier_cost || 0).toFixed(3) }} · 杂费 ¥{{ Number(form.other_cost || 0).toFixed(3) }}
          </div>
        </div>
      </div>

      <div class="step3-toolbar">
        <el-button
          icon="MagicStick"
          size="large"
          type="success"
          plain
          :loading="loadingPrices"
          @click="fetchReferencePrices('manual')"
        >
          一键带入往来参考价
        </el-button>
        <span class="toolbar-hint">
          提示：进入此步已自动尝试带入最近一次参考单价，仍为空的行可手工录入或点击按钮重新带入
        </span>
      </div>

      <el-table
        v-loading="loadingPrices"
        border
        stripe
        :data="lines"
        max-height="420"
        class="elder-table"
      >
        <template #empty>
          <el-empty description="还没有选择货物，请点击“上一步”挑选" :image-size="72" />
        </template>
        <el-table-column type="index" label="序号" width="72" align="center" />
        <el-table-column label="货物（型号 / 名称 / 规格）" min-width="230">
          <template #default="{ row }">
            <div class="table-model">{{ row.model || row.name }}</div>
            <div class="table-sub">
              {{ row.name }}
              <span v-if="row.specification"> · {{ row.specification }}</span>
            </div>
          </template>
        </el-table-column>
        <el-table-column label="实收数量" width="250" align="center">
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
        <el-table-column label="入库单价" width="210" align="center">
          <template #default="{ row }">
            <el-input-number
              v-model="row.price"
              :controls="false"
              :precision="3"
              :step="10"
              :min="0"
              size="large"
              class="price-input"
            />
          </template>
        </el-table-column>
        <el-table-column label="含税入票" width="110" align="center">
          <template #default="{ row }">
            <el-checkbox
              size="large"
              :model-value="row.tax_mode === 'tax_included'"
              @update:model-value="(v: any) => (row.tax_mode = v ? 'tax_included' : 'tax_excluded')"
            >
              含税
            </el-checkbox>
          </template>
        </el-table-column>
        <el-table-column label="小计" width="145" align="right">
          <template #default="{ row }">
            <span class="row-amount">
              ¥ {{ NP.times(Number(row.quantity || 0), Number(row.price || 0)).toFixed(3) }}
            </span>
          </template>
        </el-table-column>
        <el-table-column label="操作" width="96" align="center">
          <template #default="{ $index }">
            <el-button type="danger" plain size="default" @click="removeLine($index)">删除</el-button>
          </template>
        </el-table-column>
      </el-table>

      <div class="elder-footer">
        <el-button size="large" class="elder-btn" @click="activeStep = 1">← 上一步：改货物</el-button>
        <el-button size="large" class="elder-btn" @click="emit('cancel')">取消</el-button>
        <el-button
          icon="Select"
          type="primary"
          size="large"
          class="elder-btn elder-btn-primary"
          :loading="submitting"
          :disabled="uploadingAnnex"
          @click="submit"
        >
          确认录单并入账
        </el-button>
      </div>
    </div>
    <TaxConfirmDialog ref="taxConfirmRef" />
  </div>
</template>

<style scoped lang="scss">
.elder-fast-inbound {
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

/* 第一步 */
/* 第一步：主表单 + 右侧高频供应商双栏（退货入库时自动收敛为单列居中） */
.step-basic {
  width: 100%;
  max-width: 780px;
  padding-top: 6px;
  margin: 0 auto;

  &.has-recent-aside {
    max-width: 1140px;

    .step-heading,
    .step-subheading {
      text-align: left;
    }
  }
}

.step-basic-layout {
  &.has-aside {
    display: grid;
    grid-template-columns: minmax(0, 1fr) 340px;
    gap: 24px;
    align-items: start;
  }
}

.step-basic-main,
.step-basic-aside {
  min-width: 0;
}

@media (max-width: 960px) {
  .step-basic-layout.has-aside {
    grid-template-columns: minmax(0, 1fr);
  }
}

.step-heading {
  margin-bottom: 6px;
  font-size: 24px;
  font-weight: 700;
  color: var(--zs-ink);
  text-align: center;
}

.step-subheading {
  margin-bottom: 20px;
  font-size: 15px;
  color: var(--zs-ink-muted);
  text-align: center;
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

.type-item {
  margin-bottom: 18px;
}

.elder-radio-group {
  :deep(.el-radio-button__inner) {
    padding: 12px 24px;
    font-size: 16px;
  }
}

.selected-partner-card {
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

.selected-partner-badge {
  flex-shrink: 0;
  padding: 4px 10px;
  font-size: 14px;
  font-weight: 700;
  color: #fff;
  background-color: var(--zs-success);
  border-radius: 6px;
}

.selected-partner-name {
  font-size: 20px;
  font-weight: 700;
  color: var(--zs-ink);
}

.tax-tag {
  margin-left: auto;
  font-size: 14px;
  font-weight: 600;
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

.annex-body {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
  align-items: flex-start;
  width: 100%;
}

.thumb-grid {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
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

/* 第二步 */
.step-context-bar {
  display: flex;
  flex-wrap: wrap;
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

.context-partner {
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

.summary-partner {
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
  flex-wrap: wrap;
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

.amount-extra {
  margin-top: 2px;
  font-family: var(--zs-font-num);
  font-size: 12px;
  font-variant-numeric: tabular-nums;
  color: var(--zs-ink-muted);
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
