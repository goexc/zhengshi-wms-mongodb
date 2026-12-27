<script setup lang="ts">
import { computed, onMounted, reactive, ref } from "vue";
import { ElMessage, ElMessageBox } from "element-plus";
import NP from "number-precision";
import { useAuthStore } from "@/store/modules/auth.ts";
import { CustomerOutbondReceiptTypes, ReceivableOutboundTypes } from "@/enums/outbound.ts";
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
import {
  reqFinanceApproveOutboundOrder,
  reqFinanceRejectOutboundOrder,
  reqOutboundOrderMaterials,
} from "@/api/outbound";
import type { OutboundDispatchSnapshot, OutboundOrder } from "@/api/outbound/types.ts";
import { reqMaterialLatestPrices, reqMaterials } from "@/api/material";
import type { Material, MaterialLatestPriceItem } from "@/api/material/types.ts";
import { DateFormat, parseBeijingDateStartUnix } from "@/utils/time.ts";

defineOptions({ name: "FinanceApprove" });

const props = defineProps<{
  order: OutboundOrder;
}>();

const emit = defineEmits<{
  success: [];
  cancel: [];
}>();

const authStore = useAuthStore();
const canEditCustomer = computed(() =>
  authStore.authButtonListGet.some((item) => item.perms === "business_partner:customer:edit"),
);
const taxConfirmRef = ref<TaxConfirmDialogExpose | null>(null);
const ossDomain = import.meta.env.VITE_OSS_DOMAIN as string;
const loading = ref(false);
const submitting = ref(false);
const rejecting = ref(false);

const partnerDefaultTaxMode = computed<PartnerDefaultTaxMode>(() =>
  normalizePartnerTaxMode(props.order.partner_default_tax_mode),
);

interface ReviewLine {
  material_id: string;
  name: string;
  model: string;
  specification: string;
  unit: string;
  planned_quantity: number | null; // null = 现场新增
  quantity?: number;
  price: number;
  tax_mode: "" | DocumentTaxMode;
  ref_price?: MaterialLatestPriceItem;
  auto_filled?: boolean;
}

const isPendingReview = computed(() => props.order.finance_status === "pending_review");

const initialHeaderTaxMode = (): "" | DocumentTaxMode => {
  const partnerMode = normalizePartnerTaxMode(props.order.partner_default_tax_mode);
  if (props.order.finance_status === "pending_review") {
    // 尚未财务核价的草稿实时跟随客户最新默认计税，不被旧草稿遗留值覆盖。
    if (partnerMode === "tax_included" || partnerMode === "tax_excluded") {
      return partnerMode;
    }
    return "";
  }
  if (props.order.tax_mode === "tax_excluded" || props.order.tax_mode === "tax_included") {
    return props.order.tax_mode;
  }
  if (partnerMode === "tax_included" || partnerMode === "tax_excluded") {
    return partnerMode;
  }
  return "";
};

const form = reactive({
  type: props.order.type || "销售出库",
  operating_entity_id: props.order.operating_entity_id || "",
  tax_mode: initialHeaderTaxMode() as "" | DocumentTaxMode,
  receipt_time: props.order.receipt_time || Math.floor(Date.now() / 1000),
  carrier_cost: Number(props.order.carrier_cost || 0),
  other_cost: Number(props.order.other_cost || 0),
  remark: props.order.remark || "",
  annex: [...(props.order.annex || [])],
});

const receiptDateYmd = computed<string>({
  get: () => (form.receipt_time > 0 ? DateFormat(form.receipt_time) : ""),
  set: (ymd: string) => {
    if (!ymd) {
      form.receipt_time = 0;
      return;
    }
    if (
      props.order.receipt_time > 0 &&
      DateFormat(props.order.receipt_time) === ymd
    ) {
      form.receipt_time = props.order.receipt_time;
      return;
    }
    form.receipt_time = parseBeijingDateStartUnix(ymd);
  },
});

const lines = ref<ReviewLine[]>([]);
const searchLoading = ref(false);
const searchOptions = ref<Material[]>([]);
const addMaterialId = ref("");

// 左侧回单图片查看器状态
const activeImgIndex = ref(0);
const imgScale = ref(1);
const imgRotate = ref(0);

const activeImgUrl = computed(() => {
  const key = form.annex[activeImgIndex.value];
  if (!key) return "";
  return /^https?:\/\//i.test(key) ? key : `${ossDomain}${key.replace(/^\/+/, "")}`;
});

// 现场被取消的原发物料（在 dispatch_materials 中存在，但在当前实交明细中不存在）
const removedSnapshots = computed<OutboundDispatchSnapshot[]>(() => {
  const currentIds = new Set(lines.value.map((l) => l.material_id));
  return (props.order.dispatch_materials || []).filter((s) => !currentIds.has(s.material_id));
});

const totalMaterialAmount = computed(() =>
  lines.value.reduce((acc, r) => NP.plus(acc, NP.times(Number(r.price || 0), Number(r.quantity || 0))), 0),
);
const totalOrderAmount = computed(() =>
  NP.plus(totalMaterialAmount.value, NP.plus(Number(form.carrier_cost || 0), Number(form.other_cost || 0))),
);
const taxableAmount = computed(() =>
  lines.value.reduce(
    (acc, r) =>
      r.tax_mode === "tax_included"
        ? NP.plus(acc, NP.times(Number(r.price || 0), Number(r.quantity || 0)))
        : acc,
    0,
  ),
);
const unpricedCount = computed(() => lines.value.filter((r) => Number(r.price || 0) <= 0).length);
const isReceivableType = computed(() => ReceivableOutboundTypes.includes(form.type));
const needsExplicitTaxConfirm = computed(
  () => isReceivableType.value && partnerRequiresExplicitTaxConfirm(partnerDefaultTaxMode.value),
);
const canReject = computed(
  () => props.order.finance_status === "pending_review" && props.order.ar_status !== "posted",
);

function priceDiffPercent(row: ReviewLine): number | null {
  const refPrice = row.ref_price?.has_price ? row.ref_price.price : 0;
  if (!refPrice || row.price <= 0) return null;
  return Math.round(((row.price - refPrice) / refPrice) * 100);
}

function isQtyAnomaly(row: ReviewLine): boolean {
  const avg = row.ref_price?.avg_quantity || 0;
  return avg > 0 && Number(row.quantity || 0) > avg * 5;
}

function sourceLabel(src?: string): string {
  if (src === "material_quote") return "报价单";
  if (src === "outbound") return "历史成交";
  if (src === "manual") return "手工维护";
  return "参考价";
}

function applyHeaderTaxMode(mode: "tax_included" | "tax_excluded") {
  form.tax_mode = mode;
  lines.value.forEach((l) => {
    l.tax_mode = mode;
  });
}

async function fetchLatestPrices(materialIds: string[], fillZeroLines: boolean) {
  if (!props.order.customer_id || materialIds.length === 0) return;
  const res = await reqMaterialLatestPrices({
    customer_id: props.order.customer_id,
    material_ids: materialIds,
  });
  if (res.code !== 200) return;
  const map = new Map((res.data || []).map((item) => [item.material_id, item]));
  lines.value.forEach((row) => {
    const info = map.get(row.material_id);
    if (!info) return;
    row.ref_price = info;
    if (fillZeroLines && Number(row.price || 0) <= 0 && info.has_price && info.price > 0) {
      row.price = info.price;
      row.auto_filled = true;
    }
  });
}

async function searchMaterials(query: string) {
  searchLoading.value = true;
  try {
    const res = await reqMaterials({
      page: 1,
      size: 20,
      name: "",
      image: "",
      model: query.trim(),
      material: "",
      specification: "",
      surface_treatment: "",
      strength_grade: "",
    });
    if (res.code === 200) searchOptions.value = res.data.list || [];
  } finally {
    searchLoading.value = false;
  }
}

async function appendMaterial(materialId: string) {
  const m = searchOptions.value.find((i) => i.id === materialId);
  addMaterialId.value = "";
  if (!m) return;
  if (lines.value.some((l) => l.material_id === m.id)) {
    ElMessage.warning("该物料已在明细中");
    return;
  }
  lines.value.push({
    material_id: m.id,
    name: m.name,
    model: m.model,
    specification: m.specification,
    unit: m.unit,
    planned_quantity: null,
    quantity: undefined,
    price: 0,
    tax_mode: form.tax_mode,
  });
  await fetchLatestPrices([m.id], true);
}

function removeLine(idx: number) {
  lines.value.splice(idx, 1);
}

function handleAnnexSelect(url: string) {
  if (!form.annex.includes(url)) {
    form.annex.push(url);
    activeImgIndex.value = form.annex.length - 1;
  }
}

function handleAnnexRemove(url: string) {
  form.annex = form.annex.filter((u) => u !== url);
  if (activeImgIndex.value >= form.annex.length) {
    activeImgIndex.value = Math.max(0, form.annex.length - 1);
  }
}

async function handleApprove() {
  if (submitting.value) return;
  if (lines.value.length === 0) {
    ElMessage.warning("物料明细不能为空");
    return;
  }
  for (let i = 0; i < lines.value.length; i++) {
    const l = lines.value[i];
    const qty = Number(l.quantity);
    if (l.quantity == null || !Number.isFinite(qty) || qty <= 0) {
      ElMessage.warning(
        l.quantity == null
          ? `请填写第 ${i + 1} 行「${l.name}」的实交数量`
          : `第 ${i + 1} 行「${l.name}」数量必须大于 0`,
      );
      return;
    }
    if (Number(l.price) < 0) {
      ElMessage.warning(`第 ${i + 1} 行单价不能小于 0`);
      return;
    }
  }

  const effectiveHeaderTax: DocumentTaxMode | "" = isExplicitDocumentTaxMode(form.tax_mode)
    ? form.tax_mode
    : !isReceivableType.value
      ? "tax_included"
      : "";
  if (!effectiveHeaderTax) {
    ElMessage.warning("该客户尚未明确默认计税方式（或为混合计税），请先在上方选择本单「含税」或「未税」");
    return;
  }

  const unpricedTip =
    isReceivableType.value && unpricedCount.value > 0
      ? `注意：当前含 ${unpricedCount.value} 项 0 元未定价物料，审核通过后应收将暂挂（pending），待走完报价流程后再补价记应收。`
      : "";

  let savePartnerDefaultMode: PartnerDefaultTaxMode | undefined;
  if (needsExplicitTaxConfirm.value && taxConfirmRef.value) {
    let includedLineCount = 0;
    let excludedLineCount = 0;
    let includedAmount = 0;
    let excludedAmount = 0;
    for (const l of lines.value) {
      const m = isExplicitDocumentTaxMode(l.tax_mode) ? l.tax_mode : effectiveHeaderTax;
      const amt = NP.times(Number(l.price || 0), Number(l.quantity || 0));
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
      partnerName: props.order.customer_name,
      partnerDefaultTaxMode: partnerDefaultTaxMode.value,
      headerTaxMode: effectiveHeaderTax,
      includedLineCount,
      excludedLineCount,
      includedAmount,
      excludedAmount,
      canSavePartnerDefault: canEditCustomer.value,
      extraWarning: unpricedTip || undefined,
      confirmButtonText: "确认入账",
    });
    if (!confirmRes.confirmed) return;
    savePartnerDefaultMode = confirmRes.savePartnerDefaultMode;
  } else {
    try {
      await ElMessageBox.confirm(
        `确认核价审核通过？\n单号：${props.order.code}\n客户：${props.order.customer_name}\n合计金额：¥${totalOrderAmount.value.toFixed(3)}（开票池：¥${taxableAmount.value.toFixed(3)}）${unpricedTip ? `\n${unpricedTip}` : ""}`,
        "财务核价入账确认",
        {
          type: unpricedCount.value > 0 && isReceivableType.value ? "warning" : "info",
          confirmButtonText: "确认入账",
          cancelButtonText: "取消",
        },
      );
    } catch {
      return;
    }
  }

  submitting.value = true;
  try {
    const res = await reqFinanceApproveOutboundOrder({
      code: props.order.code,
      revision_no: props.order.revision_no || 0,
      type: form.type,
      operating_entity_id: form.operating_entity_id || undefined,
      tax_mode: effectiveHeaderTax,
      receipt_time: Number(form.receipt_time) || undefined,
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
      ElMessage.success(res.msg || "核价审核通过");
      if (savePartnerDefaultMode) {
        await applyPartnerDefaultTaxMode(
          "customer",
          props.order.customer_id,
          props.order.customer_name,
          savePartnerDefaultMode,
        );
      }
      emit("success");
    } else {
      ElMessage.error(res.msg || "核价审核失败");
    }
  } finally {
    submitting.value = false;
  }
}

async function handleReject() {
  if (rejecting.value) return;
  let reason: string;
  try {
    const promptRes = await ElMessageBox.prompt("请输入退回重签原因（将展示给发货人员）：", "退回重签", {
      confirmButtonText: "确认退回",
      cancelButtonText: "取消",
      inputPlaceholder: "例如：签字回单照片模糊、漏拍涂改页",
      inputValidator: (v) => (v && v.trim().length > 0 ? true : "退回原因不能为空"),
    });
    reason = promptRes.value.trim();
  } catch {
    return;
  }

  rejecting.value = true;
  try {
    const res = await reqFinanceRejectOutboundOrder({
      code: props.order.code,
      revision_no: props.order.revision_no || 0,
      reason,
    });
    if (res.code === 200) {
      ElMessage.success(res.msg || "已退回待签收");
      emit("success");
    } else {
      ElMessage.error(res.msg || "退回失败");
    }
  } finally {
    rejecting.value = false;
  }
}

onMounted(async () => {
  loading.value = true;
  try {
    const plannedMap = new Map(
      (props.order.dispatch_materials || []).map((d) => [d.material_id, d.quantity]),
    );
    const hasSnapshot = (props.order.dispatch_materials || []).length > 0;
    const res = await reqOutboundOrderMaterials({ order_code: props.order.code });
    if (res.code === 200) {
      const isStaleDraftTax =
        isPendingReview.value &&
        (needsExplicitTaxConfirm.value || (props.order.tax_mode || "") !== form.tax_mode);
      lines.value = (res.data || []).map((m) => ({
        material_id: m.material_id,
        name: m.name,
        model: m.model,
        specification: m.specification,
        unit: m.unit,
        planned_quantity: hasSnapshot ? (plannedMap.has(m.material_id) ? plannedMap.get(m.material_id)! : null) : m.quantity,
        quantity: m.quantity,
        price: Number(m.price || 0),
        tax_mode: isStaleDraftTax
          ? form.tax_mode
          : m.tax_mode === "tax_excluded"
            ? "tax_excluded"
            : m.tax_mode === "tax_included"
              ? "tax_included"
              : form.tax_mode,
      }));
      await fetchLatestPrices(
        lines.value.map((l) => l.material_id),
        isReceivableType.value,
      );
    } else {
      ElMessage.error(res.msg || "加载出库明细失败");
    }
  } finally {
    loading.value = false;
  }
});
</script>

<template>
  <div v-loading="loading" class="approve-layout">
    <!-- 左栏：客户签字回单高清核对区 -->
    <div class="left-pane">
      <div class="pane-header">
        <span>签字回单原图（{{ form.annex.length }} 张）</span>
        <div class="viewer-tools">
          <el-button size="small" @click="imgScale = Math.max(0.5, Number((imgScale - 0.25).toFixed(2)))">缩小</el-button>
          <el-button size="small" @click="imgScale = Math.min(3, Number((imgScale + 0.25).toFixed(2)))">放大</el-button>
          <el-button size="small" @click="imgRotate = (imgRotate + 90) % 360">旋转</el-button>
          <el-button size="small" @click="imgScale = 1; imgRotate = 0">重置</el-button>
        </div>
      </div>

      <div class="image-stage">
        <template v-if="activeImgUrl">
          <img
            :src="activeImgUrl"
            alt="签字回单"
            class="stage-img"
            :style="{ transform: `scale(${imgScale}) rotate(${imgRotate}deg)` }"
          />
        </template>
        <el-empty v-else description="发货员未上传签字回单照片（财务可下方补传）" :image-size="72" />
      </div>

      <div v-if="form.annex.length > 1" class="thumb-strip">
        <div
          v-for="(u, i) in form.annex"
          :key="u"
          class="strip-item"
          :class="{ active: i === activeImgIndex }"
          @click="activeImgIndex = i; imgScale = 1; imgRotate = 0"
        >
          <img :src="`${ossDomain}${u}_148x148`" alt="缩略图" />
        </div>
      </div>

      <div class="annex-upload-row">
        <ImageUpload
          scope="outbound_receipt"
          title="财务补充回单照片"
          :multiple="true"
          :limit="10"
          :urls="form.annex"
          @select="handleAnnexSelect"
          @remove="handleAnnexRemove"
        />
      </div>
    </div>

    <!-- 右栏：差异比对 + 自动带价 + 核价入账 -->
    <div class="right-pane">
      <div class="status-banners">
        <el-alert
          v-if="order.delivery_has_mark"
          type="error"
          show-icon
          :closable="false"
          title="发货员标记：纸质送货单有现场涂改，请重点对照左侧照片核对数量和物料！"
        />
        <el-alert
          v-else-if="order.delivery_changed"
          type="warning"
          show-icon
          :closable="false"
          title="现场实交明细相对仓库原单有变更，差异行已在下表高亮标注。"
        />
        <el-alert
          v-else
          type="success"
          show-icon
          :closable="false"
          title="实交明细与仓库原发单一致，已自动匹配该客户最新参考单价。"
        />
        <div v-if="order.delivery_remark" class="delivery-remark-box">
          发货员签收备注：{{ order.delivery_remark }}
        </div>
      </div>

      <el-form size="small" label-width="76px" class="meta-form">
        <el-row :gutter="10">
          <el-col :span="8">
            <el-form-item label="送货单号">
              <el-text tag="b">{{ order.code }}</el-text>
            </el-form-item>
          </el-col>
          <el-col :span="10">
            <el-form-item label="客户">
              <el-text tag="b">{{ order.customer_name }}</el-text>
              <el-tag
                :type="partnerTaxModeTagType(partnerDefaultTaxMode)"
                :effect="partnerDefaultTaxMode === 'tax_unset' ? 'dark' : 'light'"
                size="small"
                class="ml-2"
              >
                {{ partnerTaxModeShortLabel(partnerDefaultTaxMode) }}
              </el-tag>
            </el-form-item>
          </el-col>
          <el-col :span="6">
            <el-form-item label="签收人">
              <span>{{ order.delivered_by || order.creator_name || "-" }}</span>
            </el-form-item>
          </el-col>
        </el-row>
        <el-row :gutter="10">
          <el-col :span="9">
            <el-form-item label="出库类型">
              <el-radio-group v-model="form.type" size="small">
                <el-radio-button v-for="t in CustomerOutbondReceiptTypes" :key="t" :value="t">
                  {{ t.replace("出库", "") }}
                </el-radio-button>
              </el-radio-group>
            </el-form-item>
          </el-col>
          <el-col :span="7">
            <el-form-item label="签收日期">
              <el-date-picker
                v-model="receiptDateYmd"
                type="date"
                value-format="YYYY-MM-DD"
                style="width: 100%"
              />
            </el-form-item>
          </el-col>
          <el-col :span="8">
            <el-form-item label="计税方式">
              <el-radio-group
                :model-value="form.tax_mode"
                size="small"
                @update:model-value="(val: any) => applyHeaderTaxMode(val)"
              >
                <el-radio-button value="tax_included">含税</el-radio-button>
                <el-radio-button value="tax_excluded">未税</el-radio-button>
              </el-radio-group>
            </el-form-item>
          </el-col>
        </el-row>
        <el-alert
          v-if="needsExplicitTaxConfirm && !form.tax_mode"
          type="warning"
          :closable="false"
          show-icon
          class="mb-2"
          :title="
            partnerDefaultTaxMode === 'tax_unset'
              ? '该客户尚未设置默认计税方式，请先选择本单「含税」或「未税」（入账确认时可一键补全档案）'
              : '该客户为「混合（按单确认）」，请先明确选择本单「含税」或「未税」'
          "
        />
        <el-row :gutter="10">
          <el-col :span="7">
            <el-form-item label="运费">
              <el-input-number v-model="form.carrier_cost" :controls="false" :precision="3" :min="0" style="width: 100%" />
            </el-form-item>
          </el-col>
          <el-col :span="7">
            <el-form-item label="其他费用">
              <el-input-number v-model="form.other_cost" :controls="false" :precision="3" :min="0" style="width: 100%" />
            </el-form-item>
          </el-col>
          <el-col :span="10">
            <el-form-item label="我方主体">
              <OperatingEntitySelect
                v-model="form.operating_entity_id"
                :fallback-name="order.operating_entity_name || order.operating_entity_short_name"
                size="small"
                placeholder="默认继承开单主体"
              />
            </el-form-item>
          </el-col>
        </el-row>
        <el-row :gutter="10">
          <el-col :span="24">
            <el-form-item label="财务备注">
              <el-input v-model.trim="form.remark" placeholder="选填" />
            </el-form-item>
          </el-col>
        </el-row>
      </el-form>

      <div class="line-tools">
        <span class="tools-label">核价明细（{{ lines.length }} 行）</span>
        <div class="tools-right">
          <el-select
            v-if="!order.inventory_deducted"
            v-model="addMaterialId"
            filterable
            remote
            clearable
            size="small"
            style="width: 230px"
            placeholder="对照回单补加物料（按型号搜）"
            :remote-method="searchMaterials"
            :loading="searchLoading"
            @change="appendMaterial"
          >
            <el-option
              v-for="m in searchOptions"
              :key="m.id"
              :value="m.id"
              :label="`${m.model || m.name} / ${m.name}`"
            />
          </el-select>
        </div>
      </div>

      <el-table :data="lines" border stripe size="small" max-height="360">
        <el-table-column type="index" label="#" width="42" align="center" />
        <el-table-column label="物料 / 型号 / 规格" min-width="180">
          <template #default="{ row }">
            <div class="mat-title">
              <b>{{ row.model || row.name }}</b>
              <el-tag v-if="row.planned_quantity === null" size="small" type="success" class="ml-1">现场新增</el-tag>
            </div>
            <div class="mat-sub">{{ row.name }} {{ row.specification ? `· ${row.specification}` : "" }}</div>
          </template>
        </el-table-column>
        <el-table-column label="实交数量" width="155" align="center">
          <template #default="{ row }">
            <QuantityInput
              v-model="row.quantity"
              :disabled="Boolean(order.inventory_deducted)"
              :controls="false"
              :min="0.001"
              size="small"
              style="width: 96px"
            />
            <span class="ml-1">{{ row.unit }}</span>
            <div
              v-if="row.planned_quantity !== null && (row.quantity == null || Math.abs(row.planned_quantity - row.quantity) > 1e-6)"
              class="diff-pill"
            >
              原发 {{ row.planned_quantity }}
            </div>
            <div v-if="isQtyAnomaly(row)" class="warn-pill">高于历史均量5倍</div>
          </template>
        </el-table-column>
        <el-table-column label="单价 (元)" width="175" align="center">
          <template #default="{ row }">
            <el-input-number
              v-model="row.price"
              :controls="false"
              :precision="3"
              :min="0"
              size="small"
              style="width: 112px"
              :class="{ 'unpriced-input': isReceivableType && Number(row.price || 0) <= 0 }"
              @change="row.auto_filled = false"
            />
            <div v-if="row.ref_price?.has_price" class="ref-hint">
              {{ sourceLabel(row.ref_price.source_type) }} ¥{{ Number(row.ref_price.price || 0).toFixed(3) }}
              ({{ DateFormat(row.ref_price.since) }})
              <span
                v-if="priceDiffPercent(row) !== null && Math.abs(priceDiffPercent(row)!) >= 20"
                class="warn-pill"
              >
                偏离 {{ priceDiffPercent(row)! > 0 ? "+" : "" }}{{ priceDiffPercent(row) }}%
              </span>
            </div>
            <div v-else-if="isReceivableType" class="new-mat-hint">
              暂无历史价（可暂填 0 待报价）
            </div>
          </template>
        </el-table-column>
        <el-table-column label="含税" width="62" align="center">
          <template #default="{ row }">
            <el-checkbox
              :model-value="row.tax_mode === 'tax_included'"
              :indeterminate="!row.tax_mode"
              @update:model-value="(val: any) => (row.tax_mode = val ? 'tax_included' : 'tax_excluded')"
            />
          </template>
        </el-table-column>
        <el-table-column label="小计" width="105" align="right">
          <template #default="{ row }">
            ¥{{ NP.times(Number(row.price || 0), Number(row.quantity || 0)).toFixed(3) }}
          </template>
        </el-table-column>
        <el-table-column v-if="!order.inventory_deducted" label="操作" width="56" align="center">
          <template #default="{ $index }">
            <el-button type="danger" link size="small" @click="removeLine($index)">删</el-button>
          </template>
        </el-table-column>
      </el-table>

      <div v-if="removedSnapshots.length > 0" class="removed-box">
        <div class="removed-title">现场取消的原发物料（已从实交中移除）：</div>
        <div v-for="s in removedSnapshots" :key="s.material_id" class="removed-item">
          <s>{{ s.model || s.name }} / {{ s.name }} — 原发 {{ s.quantity }} {{ s.unit }}</s>
        </div>
      </div>

      <div class="summary-bar">
        <div class="totals">
          <span>合计金额：<b>¥{{ totalOrderAmount.toFixed(3) }}</b></span>
          <span>开票池：<b>¥{{ taxableAmount.toFixed(3) }}</b></span>
          <el-tag v-if="isReceivableType && unpricedCount > 0" type="warning" size="small">
            含 {{ unpricedCount }} 项未定价（审核后应收暂挂 pending）
          </el-tag>
          <el-tag v-else-if="!isReceivableType" type="info" size="small">赠品不计应收</el-tag>
          <el-tag v-else type="success" size="small">全部定价，审核即记应收</el-tag>
        </div>
        <div class="actions">
          <el-button @click="emit('cancel')">取消</el-button>
          <el-button v-if="canReject" type="danger" plain :loading="rejecting" @click="handleReject">
            退回重签
          </el-button>
          <el-button type="primary" :loading="submitting" @click="handleApprove">
            审核通过并入账
          </el-button>
        </div>
      </div>
    </div>
    <TaxConfirmDialog ref="taxConfirmRef" />
  </div>
</template>

<style scoped lang="scss">
.approve-layout {
  display: flex;
  gap: 16px;
  min-height: 580px;
}

.left-pane {
  display: flex;
  flex-direction: column;
  width: 42%;
  padding: 12px;
  background-color: var(--zs-surface-subtle);
  border: 1px solid var(--zs-border);
  border-radius: var(--zs-radius-md);
}

.right-pane {
  display: flex;
  flex-direction: column;
  width: 58%;
}

.pane-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 8px;
  font-weight: 600;
  color: var(--zs-ink);
}

.viewer-tools {
  display: flex;
  gap: 4px;
}

.image-stage {
  display: flex;
  flex: 1;
  align-items: center;
  justify-content: center;
  min-height: 400px;
  max-height: 520px;
  overflow: auto;
  background-color: #161d1b;
  border-radius: 6px;
}

.stage-img {
  max-width: 100%;
  max-height: 100%;
  object-fit: contain;
  transition: transform 0.15s ease;
}

.thumb-strip {
  display: flex;
  gap: 8px;
  margin-top: 8px;
  overflow-x: auto;
}

.strip-item {
  flex-shrink: 0;
  width: 56px;
  height: 56px;
  overflow: hidden;
  cursor: pointer;
  border: 2px solid transparent;
  border-radius: 4px;

  &.active {
    border-color: var(--zs-brand);
  }

  img {
    width: 100%;
    height: 100%;
    object-fit: cover;
  }
}

.annex-upload-row {
  margin-top: 8px;
}

.status-banners {
  display: flex;
  flex-direction: column;
  gap: 6px;
  margin-bottom: 10px;
}

.delivery-remark-box {
  padding: 6px 10px;
  font-size: 12px;
  color: var(--zs-warning);
  background-color: var(--zs-warning-soft);
  border: 1px solid var(--zs-warning-border);
  border-radius: var(--zs-radius-sm);
}

.meta-form {
  :deep(.el-form-item) {
    margin-bottom: 8px;
  }
}

.line-tools {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin: 6px 0;
}

.tools-label {
  font-weight: 600;
  color: var(--zs-ink);
}

.mat-title {
  font-weight: 600;
  color: var(--zs-ink);
}

.mat-sub {
  font-size: 12px;
  color: var(--zs-ink-muted);
}

.diff-pill {
  margin-top: 2px;
  font-size: 11px;
  font-weight: 600;
  color: var(--zs-warning);
}

.warn-pill {
  display: inline-block;
  margin-left: 4px;
  font-size: 11px;
  font-weight: 600;
  color: var(--zs-danger);
}

.ref-hint {
  margin-top: 2px;
  font-size: 11px;
  color: var(--zs-success);
}

.new-mat-hint {
  margin-top: 2px;
  font-size: 11px;
  color: var(--zs-warning);
}

.unpriced-input :deep(.el-input__wrapper) {
  background-color: var(--zs-warning-soft);
  box-shadow: 0 0 0 1px var(--zs-warning) inset;
}

.removed-box {
  padding: 8px 10px;
  margin-top: 8px;
  font-size: 12px;
  color: var(--zs-danger);
  background-color: var(--zs-danger-soft);
  border: 1px solid var(--zs-danger-border);
  border-radius: var(--zs-radius-sm);
}

.removed-title {
  margin-bottom: 4px;
  font-weight: 600;
}

.summary-bar {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
  align-items: center;
  justify-content: space-between;
  padding-top: 12px;
  margin-top: auto;
  border-top: 1px solid var(--zs-border);
}

.totals {
  display: flex;
  flex-wrap: wrap;
  gap: 14px;
  align-items: center;
  font-family: var(--zs-font-num);
  font-size: 13px;
  font-variant-numeric: tabular-nums;
}

.actions {
  display: flex;
  gap: 8px;
}

.ml-1 {
  margin-left: 4px;
}
</style>
