<!-- 仓库一步入库（无价、免选仓位 · 适老化三步引导） -->
<script setup lang="ts">
import { computed, onMounted, reactive, ref, watch } from "vue";
import { ElMessage, FormInstance, FormRules } from "element-plus";
import NP from "number-precision";
import { InboundReceiptTypes } from "@/enums/inbound.ts";
import {
  reqAddInboundReceipt,
  reqInboundPartnerMaterials,
  reqInboundReceipts,
  reqUpdateInboundReceipt,
} from "@/api/inbound";
import type { InboundReceipt, InboundRecentSupplierItem } from "@/api/inbound/types.ts";
import type { Supplier } from "@/api/supplier/types.ts";
import type { Customer } from "@/api/customer/types.ts";
import type { OperatingEntityOption } from "@/api/operating_entity/types.ts";
import type { Material } from "@/api/material/types.ts";
import SupplierListItem from "@/components/Supplier/SupplierListItem.vue";
import RecentFrequentSuppliersCard from "@/components/Supplier/RecentFrequentSuppliersCard.vue";
import CustomerListItem from "@/components/Customer/CustomerListItem.vue";
import MaterialSelectStep, {
  type FrequentMaterialSourceItem,
} from "@/components/Material/MaterialSelectStep.vue";
import OrderQrCode from "@/views/outbound/receipt/components/OrderQrCode.vue";
import { beijingStartOfDayUnix, DateFormat } from "@/utils/time.ts";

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
const isEdit = computed(() => props.mode === "edit" && Boolean(props.receipt?.id));
const activeStep = ref(0); // 0: 选往来单位, 1: 选货物, 2: 填数量并传单
const showMoreSettings = ref<string[]>([]);
const formRef = ref<FormInstance>();
const submitting = ref(false);
const uploadingAnnex = ref(false);
const selectedPartnerName = ref("");
const entityOptions = ref<OperatingEntityOption[]>([]);

interface SimpleLine {
  material_id: string;
  name: string;
  model: string;
  specification: string;
  unit: string;
  quantity?: number;
}

const form = reactive({
  id: "",
  revision_no: 0,
  code: "",
  type: "采购入库",
  supplier_id: "",
  customer_id: "",
  operating_entity_id: "",
  receiving_date: DateFormat(beijingStartOfDayUnix()),
  annex: [] as string[],
  remark: "",
});

const lines = ref<SimpleLine[]>([]);
const historyReceipts = ref<InboundReceipt[]>([]);
const historyReceiptCode = ref("");
let historyRequestSeq = 0;

const isReturn = computed(() => form.type === "退货入库");
const partnerRoleLabel = computed(() => (isReturn.value ? "退货客户" : "供应商"));
const partnerId = computed(() => (isReturn.value ? form.customer_id : form.supplier_id));
const selectedIds = computed(() => new Set(lines.value.map((l) => l.material_id)));

const totalQuantityText = computed(() => {
  const units = new Set(lines.value.map((r) => r.unit || "").filter(Boolean));
  if (units.size === 1) {
    const unit = Array.from(units)[0];
    const sum = lines.value.reduce((acc, r) => NP.plus(acc, Number(r.quantity || 0)), 0);
    return `合计 ${Number(sum.toFixed(3))} ${unit}`;
  }
  return `共 ${lines.value.length} 种货物`;
});

const moreCollapseTitle = computed(() => {
  const extras: string[] = [];
  if (form.code.trim()) extras.push(`单号 ${form.code.trim()}`);
  if (form.remark.trim()) extras.push("已填备注");
  return extras.length > 0
    ? `更多设置（单号、备注 · ${extras.join(" / ")}）`
    : "更多设置（入库单号、备注，一般不用改）";
});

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
        const dateStr = String(value || "").trim();
        if (!dateStr) {
          callback(new Error("请选择入库日期"));
        } else if (dateStr > DateFormat(beijingStartOfDayUnix())) {
          callback(new Error("入库日期不能超过今天"));
        } else {
          callback();
        }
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

const handleSupplierSelect = (supplier: Supplier | undefined) => {
  selectedPartnerName.value = supplier?.name || "";
  if (supplier) {
    applyPartnerEntity(supplier.operating_entity_id);
  }
};

const handleRecentSupplierSelect = (item: InboundRecentSupplierItem) => {
  if (isReturn.value) return;
  form.supplier_id = item.supplier_id;
  selectedPartnerName.value = item.supplier_name || "";
  applyPartnerEntity(item.operating_entity_id);
  formRef.value?.clearValidate("supplier_id");
};

const handleCustomerSelect = (customer: Customer | undefined) => {
  selectedPartnerName.value = customer?.name || "";
  if (customer) {
    applyPartnerEntity(customer.operating_entity_id);
  }
};

const handleTypeChange = () => {
  if (isReturn.value) {
    if (form.supplier_id) {
      form.supplier_id = "";
      selectedPartnerName.value = "";
    }
  } else if (form.customer_id) {
    form.customer_id = "";
    selectedPartnerName.value = "";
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
        (r) => (!isEdit.value || r.id !== props.receipt?.id) && (r.materials?.length || 0) > 0,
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
    void loadHistoryReceipts();
    void loadPartnerMaterials();
  },
);

const toggleMaterial = (target: Material) => {
  if (selectedIds.value.has(target.id)) {
    lines.value = lines.value.filter((l) => l.material_id !== target.id);
    return;
  }
  lines.value.push({
    material_id: target.id,
    name: target.name,
    model: target.model,
    specification: target.specification || "",
    unit: target.unit,
    quantity: undefined,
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
    });
    added++;
  }
  if (added > 0) {
    ElMessage.success(`已复制 ${added} 种货物`);
  } else {
    ElMessage.info("上次单子里的货物都已经选过了");
  }
};

const annexFullUrl = (key: string) =>
  /^https?:\/\//i.test(key) ? key : `${ossDomain}${key.replace(/^\/+/, "")}`;

const annexThumbUrl = (key: string) => {
  const base = annexFullUrl(key);
  return base.toLowerCase().endsWith(".svg") ? base : `${base}_148x148`;
};

const handleAnnexSelect = (key: string) => {
  if (key && !form.annex.includes(key)) {
    form.annex.push(key);
  }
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
  return Boolean(valid);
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
  if (target === 2 && lines.value.length === 0) {
    ElMessage.warning("请至少选择一种实收货物");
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
    ElMessage.warning("请至少选择一种实收货物");
    return;
  }
  activeStep.value = 2;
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
    ElMessage.warning("请至少选择一种实收货物");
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
  }

  submitting.value = true;
  try {
    const materialsPayload = lines.value.map((l) => ({
      material_id: l.material_id,
      quantity: Number(l.quantity),
    }));
    if (isEdit.value) {
      const res = await reqUpdateInboundReceipt({
        id: form.id,
        revision_no: form.revision_no,
        type: form.type,
        supplier_id: isReturn.value ? undefined : form.supplier_id,
        customer_id: isReturn.value ? form.customer_id : undefined,
        operating_entity_id: form.operating_entity_id || undefined,
        receiving_date: (form.receiving_date || "").trim(),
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
        receiving_date: (form.receiving_date || "").trim(),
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
    selectedPartnerName.value =
      form.type === "退货入库"
        ? props.receipt.customer_name || ""
        : props.receipt.supplier_name || "";
    form.operating_entity_id = props.receipt.operating_entity_id || "";
    form.receiving_date = props.receipt.receiving_date
      ? DateFormat(props.receipt.receiving_date)
      : DateFormat(beijingStartOfDayUnix());
    form.annex = [...(props.receipt.annex || [])];
    form.remark = props.receipt.remark || "";
    lines.value = (props.receipt.materials || []).map((m) => {
      const qty = Number(m.quantity || m.actual_quantity || m.estimated_quantity || 0);
      return {
        material_id: m.id,
        name: m.name,
        model: m.model,
        specification: m.specification || "",
        unit: m.unit,
        quantity: qty > 0 ? qty : undefined,
      };
    });
    // 修改未核价入库单时直达第 3 步核对数量与附件，减少多余点击
    if (lines.value.length > 0) {
      activeStep.value = 2;
    }
  }
});
</script>

<template>
  <div class="elder-inbound">
    <el-alert
      v-if="isEdit && receipt?.reject_reason"
      type="error"
      :closable="false"
      show-icon
      class="top-alert"
      :title="`财务退回原因：${receipt.reject_reason}`"
      description="核对实收数量或送货单照片并保存后，单据将重新进入财务待核价队列。"
    />
    <el-alert
      v-else
      type="info"
      :closable="false"
      show-icon
      class="top-alert"
      title="仓库一步入库（无价、免选仓位）：填写实际到货数量并上传送货单照片，保存后自动进入财务待核价队列。"
    />

    <!-- 清晰的大号三步引导条 -->
    <div class="steps-shell">
      <el-steps :active="activeStep" finish-status="success" align-center class="elder-steps">
        <el-step title="第一步：选往来单位" description="选类型和来货方" @click="goStep(0)" />
        <el-step title="第二步：选实收货物" description="筛选并选货" @click="goStep(1)" />
        <el-step title="第三步：填数量传照片" description="核对并提交核价" @click="goStep(2)" />
      </el-steps>
    </div>

    <!-- ============ 第一步：选往来单位 ============ -->
    <div v-show="activeStep === 0" class="step-panel step-basic" :class="{ 'has-recent-aside': !isReturn }">
      <div class="step-basic-layout" :class="{ 'has-aside': !isReturn }">
        <div class="step-basic-main">
          <div class="step-heading">这批货是从哪儿来的？</div>
          <div class="step-subheading">选好入库类型、来货单位和日期即可，单号可留空自动生成</div>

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
        </div>

        <el-row :gutter="20">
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
          <el-col :span="12">
            <el-form-item label="我方交易主体（选往来单位后自动带出）" prop="operating_entity_id">
              <OperatingEntitySelect
                v-model="form.operating_entity_id"
                size="large"
                :auto-select-default="!isEdit"
                :fallback-name="receipt?.operating_entity_name || receipt?.operating_entity_short_name"
                placeholder="请选择我方交易主体"
                @loaded="handleEntityOptionsLoaded"
              />
            </el-form-item>
          </el-col>
        </el-row>

        <!-- 把低频的单号和备注折叠起来，减轻视觉负担 -->
        <el-collapse v-model="showMoreSettings" class="more-collapse">
          <el-collapse-item name="more" :title="moreCollapseTitle">
            <el-form-item label="入库单号（留空自动生成 I-YYMM-001）">
              <el-input
                v-model.trim="form.code"
                :disabled="isEdit"
                size="large"
                placeholder="留空自动生成"
                clearable
              />
            </el-form-item>
            <el-form-item label="备注（选填，如车牌号、送货单号、异常说明）">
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
          下一步：选实收货物 →
        </el-button>
      </div>
    </div>

    <!-- ============ 第二步：选实收货物 ============ -->
    <div v-show="activeStep === 1" class="step-panel">
      <div class="step-context-bar">
        <div class="context-left">
          <span class="context-partner">
            {{ partnerRoleLabel }}：<strong>{{ selectedPartnerName || `已选${partnerRoleLabel}` }}</strong>
          </span>
          <el-tag size="large" type="primary">{{ form.type }}</el-tag>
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
          <el-button size="large" @click="activeStep = 0">换{{ partnerRoleLabel }}</el-button>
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
        section-title="已选好的实收货物"
        empty-text="还没有选货物&#10;请在左边按型号、名称或规格查找，点击明细行即可选上"
        @toggle="toggleMaterial"
        @remove="removeById"
        @clear="clearLines"
      />

      <div class="elder-footer">
        <el-button size="large" class="elder-btn" @click="activeStep = 0">← 上一步：选往来单位</el-button>
        <el-button
          type="primary"
          size="large"
          class="elder-btn elder-btn-primary"
          :disabled="lines.length === 0"
          @click="nextFromStep2"
        >
          下一步：填数量传照片（已选 {{ lines.length }} 种）→
        </el-button>
      </div>
    </div>

    <!-- ============ 第三步：填实收数量并上传送货单照片 ============ -->
    <div v-show="activeStep === 2" class="step-panel">
      <div class="confirm-summary-card">
        <div class="summary-main">
          <div class="summary-line">
            <span class="summary-partner">{{ selectedPartnerName || `已选${partnerRoleLabel}` }}</span>
            <el-tag size="large" type="primary">{{ form.type }}</el-tag>
            <el-tag v-if="form.code.trim()" size="large" type="info">{{ form.code.trim() }}</el-tag>
            <el-tag size="large" type="info">{{ form.receiving_date || "-" }}</el-tag>
            <el-tag size="large" type="success">{{ totalQuantityText }}</el-tag>
            <el-tag size="large" :type="form.annex.length > 0 ? 'success' : 'warning'">
              {{ form.annex.length > 0 ? `已传 ${form.annex.length} 张单据照片` : "暂未传单据照片" }}
            </el-tag>
          </div>
          <div class="summary-sub">
            核对每种货物的实收数量（点“− / +”或直接输入数字），并在下方上传送货单照片供财务核价。
            <span v-if="form.remark" class="summary-remark">备注：{{ form.remark }}</span>
          </div>
          <div class="summary-quick-links">
            <el-button link type="primary" size="large" @click="activeStep = 0">修改往来单位/日期</el-button>
            <el-button link type="primary" size="large" @click="activeStep = 1">继续加货/减货</el-button>
          </div>
        </div>
        <div v-if="isEdit && form.code" class="summary-qr">
          <OrderQrCode
            :code="form.code"
            :size="76"
            :show-caption="false"
            alt-prefix="入库单二维码"
          />
          <span>单号二维码</span>
        </div>
      </div>

      <el-table :data="lines" border stripe max-height="360" class="elder-table">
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
        <el-table-column label="实收数量" width="300" align="center">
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
            <el-button type="danger" plain size="default" @click="removeLine($index)">删除</el-button>
          </template>
        </el-table-column>
      </el-table>

      <!-- 送货单照片上传区（财务核价核心凭证，固定展示在第 3 步显眼位置） -->
      <div class="annex-panel">
        <div class="annex-panel-head">
          <span class="annex-panel-title">供应商送货单 / 退货单照片</span>
          <span class="annex-panel-hint">供财务左图右表核价对照，支持多张上传（最多 10 张）</span>
        </div>
        <div class="annex-body">
          <ImageUpload
            scope="inbound_receipt"
            title="上传供应商送货单/退货单照片"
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
      </div>

      <div class="elder-footer">
        <el-button size="large" class="elder-btn" @click="activeStep = 1">← 上一步：改货物</el-button>
        <el-button size="large" class="elder-btn" @click="emit('cancel')">取消</el-button>
        <el-button
          type="primary"
          size="large"
          class="elder-btn elder-btn-primary"
          :loading="submitting"
          :disabled="uploadingAnnex"
          @click="submit"
        >
          {{ isEdit ? "保存修改" : "确认入库并提交核价" }}
        </el-button>
      </div>
    </div>
  </div>
</template>

<style scoped lang="scss">
.elder-inbound {
  font-size: 16px;
  color: var(--zs-ink);
}

.top-alert {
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
  min-height: 400px;
}

/* 第一步 */
/* 第一步：主表单 + 右侧高频供应商双栏（退货入库时自动收敛为单列居中） */
.step-basic {
  width: 100%;
  max-width: 760px;
  padding-top: 6px;
  margin: 0 auto;

  &.has-recent-aside {
    max-width: 1120px;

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
  margin-bottom: 20px;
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
    padding: 16px 12px 4px;
  }
}

/* 第二步 */
.step-context-bar {
  display: flex;
  flex-wrap: wrap;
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

.annex-panel {
  padding: 14px 16px;
  margin-top: 14px;
  background-color: var(--zs-surface-subtle);
  border: 1px solid var(--zs-border);
  border-radius: 10px;
}

.annex-panel-head {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
  align-items: baseline;
  margin-bottom: 10px;
}

.annex-panel-title {
  font-size: 16px;
  font-weight: 700;
  color: var(--zs-ink);
}

.annex-panel-hint {
  font-size: 14px;
  color: var(--zs-ink-muted);
}

.annex-body {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
  align-items: flex-start;
}

.thumb-grid {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
}

.thumb-card {
  position: relative;
  width: 96px;
  height: 96px;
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
