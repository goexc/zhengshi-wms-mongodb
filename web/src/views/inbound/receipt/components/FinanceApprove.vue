<script setup lang="ts">
import { computed, onMounted, reactive, ref } from "vue";
import { ElMessage, ElMessageBox } from "element-plus";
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
  reqFinanceApproveInboundReceipt,
  reqFinanceRejectInboundReceipt,
  reqInboundLatestPrices,
} from "@/api/inbound";
import type {
  InboundLatestPriceItem,
  InboundReceipt,
  TaxMode,
} from "@/api/inbound/types.ts";
import { reqMaterials } from "@/api/material";
import type { Material } from "@/api/material/types.ts";
import CarrierPageItem from "@/components/Carrier/CarrierPageItem.vue";
import { DateFormat, beijingStartOfDayUnix } from "@/utils/time.ts";

defineOptions({ name: "InboundFinanceApprove" });

const props = defineProps<{
  receipt: InboundReceipt;
}>();

const emit = defineEmits<{
  success: [];
  cancel: [];
}>();

const authStore = useAuthStore();
const taxConfirmRef = ref<TaxConfirmDialogExpose | null>(null);
const ossDomain = import.meta.env.VITE_OSS_DOMAIN as string;
const submitting = ref(false);
const rejecting = ref(false);
const loadingRefPrices = ref(false);

const partnerDefaultTaxMode = computed<PartnerDefaultTaxMode>(() =>
  normalizePartnerTaxMode(props.receipt.partner_default_tax_mode),
);

interface ReviewLine {
  material_id: string;
  name: string;
  model: string;
  specification: string;
  unit: string;
  quantity?: number;
  price: number;
  tax_mode: "" | TaxMode;
  ref_price?: InboundLatestPriceItem;
  auto_filled?: boolean;
}

const isPendingReview = computed(() => props.receipt.finance_status === "pending_review");

const initialHeaderTaxMode = (): "" | TaxMode => {
  const partnerMode = normalizePartnerTaxMode(props.receipt.partner_default_tax_mode);
  if (props.receipt.finance_status === "pending_review") {
    // 尚未财务核价的草稿实时跟随往来单位最新默认计税，不被旧草稿遗留值覆盖。
    if (partnerMode === "tax_included" || partnerMode === "tax_excluded") {
      return partnerMode;
    }
    return "";
  }
  if (props.receipt.tax_mode === "tax_excluded" || props.receipt.tax_mode === "tax_included") {
    return props.receipt.tax_mode;
  }
  if (partnerMode === "tax_included" || partnerMode === "tax_excluded") {
    return partnerMode;
  }
  return "";
};

const form = reactive({
  type: props.receipt.type || "采购入库",
  operating_entity_id: props.receipt.operating_entity_id || "",
  tax_mode: initialHeaderTaxMode() as "" | TaxMode,
  receiving_date: props.receipt.receiving_date
    ? DateFormat(props.receipt.receiving_date)
    : DateFormat(beijingStartOfDayUnix()),
  carrier_id: props.receipt.carrier_id || "",
  carrier_cost: Number(props.receipt.carrier_cost || 0),
  other_cost: Number(props.receipt.other_cost || 0),
  remark: props.receipt.remark || "",
  annex: [...(props.receipt.annex || [])],
});

const lines = ref<ReviewLine[]>([]);
const searchLoading = ref(false);
const searchOptions = ref<Material[]>([]);
const addMaterialId = ref("");

// 左侧图片查看器
const activeImgIndex = ref(0);
const imgScale = ref(1);
const imgRotate = ref(0);

const activeImgUrl = computed(() => {
  const key = form.annex[activeImgIndex.value];
  if (!key) return "";
  return /^https?:\/\//i.test(key) ? key : `${ossDomain}${key.replace(/^\/+/, "")}`;
});

const isReturn = computed(() => form.type === "退货入库");
const partnerRoleLabel = computed(() => (isReturn.value ? "退货客户" : "供应商"));
const canEditCurrentPartner = computed(() =>
  authStore.authButtonListGet.some(
    (item) =>
      item.perms ===
      (isReturn.value ? "business_partner:customer:edit" : "business_partner:supplier:edit"),
  ),
);
const needsExplicitTaxConfirm = computed(() =>
  partnerRequiresExplicitTaxConfirm(partnerDefaultTaxMode.value),
);

const totalMaterialAmount = computed(() =>
  lines.value.reduce((s, l) => NP.plus(s, NP.times(Number(l.quantity || 0), Number(l.price || 0))), 0),
);
const totalTaxableAmount = computed(() =>
  lines.value.reduce(
    (s, l) =>
      l.tax_mode === "tax_included"
        ? NP.plus(s, NP.times(Number(l.quantity || 0), Number(l.price || 0)))
        : s,
    0,
  ),
);
const unpricedCount = computed(() => lines.value.filter((l) => Number(l.price || 0) <= 0).length);

const applyHeaderTaxMode = (mode: TaxMode) => {
  form.tax_mode = mode;
  lines.value.forEach((l) => {
    l.tax_mode = mode;
  });
};

const fetchReferencePrices = async (materialIds: string[]) => {
  if (materialIds.length === 0) return;
  const hasPartner = isReturn.value ? !!props.receipt.customer_id : !!props.receipt.supplier_id;
  if (!hasPartner) return;
  loadingRefPrices.value = true;
  try {
    const res = await reqInboundLatestPrices({
      type: form.type,
      supplier_id: isReturn.value ? undefined : props.receipt.supplier_id,
      customer_id: isReturn.value ? props.receipt.customer_id : undefined,
      material_ids: materialIds,
    });
    if (res.code !== 200 || !Array.isArray(res.data)) return;
    const map = new Map(res.data.map((item) => [item.material_id, item]));
    for (const line of lines.value) {
      const refItem = map.get(line.material_id);
      if (refItem) {
        line.ref_price = refItem;
        if (Number(line.price || 0) <= 0 && refItem.price > 0) {
          line.price = refItem.price;
          line.auto_filled = true;
          if (refItem.tax_mode && !needsExplicitTaxConfirm.value) {
            line.tax_mode = refItem.tax_mode;
          }
        }
      }
    }
  } finally {
    loadingRefPrices.value = false;
  }
};

const searchMaterials = async (keyword: string) => {
  const kw = keyword.trim();
  if (!kw) {
    searchOptions.value = [];
    return;
  }
  searchLoading.value = true;
  try {
    const [byModel, byName] = await Promise.all([
      reqMaterials({ page: 1, size: 20, model: kw } as any),
      reqMaterials({ page: 1, size: 20, name: kw } as any),
    ]);
    const map = new Map<string, Material>();
    for (const m of [...(byModel.data?.list || []), ...(byName.data?.list || [])]) {
      map.set(m.id, m);
    }
    searchOptions.value = Array.from(map.values());
  } finally {
    searchLoading.value = false;
  }
};

const appendMaterial = async (materialId: string) => {
  if (!materialId) return;
  const target = searchOptions.value.find((m) => m.id === materialId);
  addMaterialId.value = "";
  if (!target) return;
  if (lines.value.some((l) => l.material_id === target.id)) {
    ElMessage.warning("该物料已在核价明细中");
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
  });
  await fetchReferencePrices([target.id]);
};

const handleAnnexSelect = (key: string) => {
  if (key && !form.annex.includes(key)) {
    form.annex.push(key);
    activeImgIndex.value = form.annex.length - 1;
  }
};

const handleApprove = async () => {
  if (submitting.value) return;
  if (lines.value.length === 0) {
    ElMessage.error("物料明细不能为空");
    return;
  }
  const invalidQty = lines.value.find(
    (l) => l.quantity == null || !Number.isFinite(Number(l.quantity)) || Number(l.quantity) <= 0,
  );
  if (invalidQty) {
    ElMessage.error(
      invalidQty.quantity == null
        ? `请填写物料「${invalidQty.name}」的实收数量`
        : `物料「${invalidQty.name}」数量必须大于 0`,
    );
    return;
  }
  if (!isExplicitDocumentTaxMode(form.tax_mode)) {
    ElMessage.warning(
      `该${partnerRoleLabel.value}尚未明确默认计税方式（或为混合计税），请先在上方选择本单「含税」或「未税」`,
    );
    return;
  }
  const effectiveHeaderTax: TaxMode = form.tax_mode;

  const unpricedWarn =
    unpricedCount.value > 0
      ? `当前仍有 ${unpricedCount.value} 项物料单价为 0，审核通过后账务状态将暂挂「待入账」，待后续「调价」补齐全部单价后自动记入往来流水。`
      : "";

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
      partnerName: isReturn.value ? props.receipt.customer_name : props.receipt.supplier_name,
      partnerDefaultTaxMode: partnerDefaultTaxMode.value,
      headerTaxMode: effectiveHeaderTax,
      includedLineCount,
      excludedLineCount,
      includedAmount,
      excludedAmount,
      canSavePartnerDefault: canEditCurrentPartner.value,
      extraWarning: unpricedWarn || undefined,
      confirmButtonText: isReturn.value ? "确认通过并冲减应收" : "确认通过并记入应付",
    });
    if (!confirmRes.confirmed) return;
    savePartnerDefaultMode = confirmRes.savePartnerDefaultMode;
  } else if (unpricedCount.value > 0) {
    try {
      await ElMessageBox.confirm(
        `${unpricedWarn}确认继续？`,
        "存在未定价物料",
        { type: "warning", confirmButtonText: "仍要通过", cancelButtonText: "返回填价" },
      );
    } catch {
      return;
    }
  }

  submitting.value = true;
  try {
    const res = await reqFinanceApproveInboundReceipt({
      id: props.receipt.id,
      revision_no: props.receipt.revision_no || 0,
      type: form.type,
      supplier_id: isReturn.value ? undefined : props.receipt.supplier_id,
      customer_id: isReturn.value ? props.receipt.customer_id : undefined,
      operating_entity_id: form.operating_entity_id || undefined,
      tax_mode: effectiveHeaderTax,
      receiving_date: (form.receiving_date || "").trim() || undefined,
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
      ElMessage.success(res.msg || "核价入账成功");
      if (savePartnerDefaultMode) {
        await applyPartnerDefaultTaxMode(
          isReturn.value ? "customer" : "supplier",
          isReturn.value ? props.receipt.customer_id : props.receipt.supplier_id,
          isReturn.value ? props.receipt.customer_name : props.receipt.supplier_name,
          savePartnerDefaultMode,
        );
      }
      emit("success");
    } else {
      ElMessage.error(res.msg || "核价失败");
    }
  } finally {
    submitting.value = false;
  }
};

const handleReject = async () => {
  if (rejecting.value) return;
  try {
    const { value } = await ElMessageBox.prompt("请输入退回修改原因（将展示给仓管人员核改）", "退回待修改", {
      confirmButtonText: "确认退回",
      cancelButtonText: "取消",
      inputPlaceholder: "例如：送货单照片不清晰 / 型号数量与纸单不符",
      inputValidator: (v) => (v && v.trim().length > 0 ? true : "退回原因不能为空"),
    });
    rejecting.value = true;
    const res = await reqFinanceRejectInboundReceipt({
      id: props.receipt.id,
      revision_no: props.receipt.revision_no || 0,
      reason: value.trim(),
    });
    if (res.code === 200) {
      ElMessage.success(res.msg || "已退回待修改");
      emit("success");
    } else {
      ElMessage.error(res.msg || "退回失败");
    }
  } catch {
    // cancelled
  } finally {
    rejecting.value = false;
  }
};

onMounted(async () => {
  const isStaleDraftTax =
    isPendingReview.value &&
    (needsExplicitTaxConfirm.value || (props.receipt.tax_mode || "") !== form.tax_mode);
  lines.value = (props.receipt.materials || []).map((m) => {
    const qty = Number(m.quantity || m.actual_quantity || m.estimated_quantity || 0);
    return {
      material_id: m.id,
      name: m.name,
      model: m.model,
      specification: m.specification || "",
      unit: m.unit,
      quantity: qty > 0 ? qty : undefined,
      price: Number(m.price || 0),
      tax_mode: (isStaleDraftTax
        ? form.tax_mode
        : m.tax_mode === "tax_excluded"
          ? "tax_excluded"
          : m.tax_mode === "tax_included"
            ? "tax_included"
            : form.tax_mode) as "" | TaxMode,
    };
  });
  await fetchReferencePrices(lines.value.map((l) => l.material_id));
});
</script>

<template>
  <div class="approve-workbench">
    <!-- 左侧：供应商送货单/退货单照片查看器 -->
    <div class="left-pane">
      <div class="pane-head">
        <span class="pane-title">送货单/回单附件（{{ form.annex.length }} 张）</span>
        <div class="img-tools" v-if="form.annex.length > 0">
          <el-button size="small" @click="imgScale = Math.max(0.5, +(imgScale - 0.25).toFixed(2))">缩小</el-button>
          <el-button size="small" @click="imgScale = Math.min(3, +(imgScale + 0.25).toFixed(2))">放大</el-button>
          <el-button size="small" @click="imgRotate = (imgRotate + 90) % 360">旋转</el-button>
          <el-button size="small" @click="imgScale = 1; imgRotate = 0">还原</el-button>
        </div>
      </div>

      <div class="img-stage">
        <template v-if="activeImgUrl">
          <img
            :src="activeImgUrl"
            class="stage-img"
            :style="{ transform: `scale(${imgScale}) rotate(${imgRotate}deg)` }"
            alt="送货单原件"
          />
        </template>
        <el-empty v-else description="仓管未上传送货单照片，可右侧直接补传或按纸单核价" :image-size="72" />
      </div>

      <div class="thumb-bar" v-if="form.annex.length > 1">
        <div
          v-for="(u, i) in form.annex"
          :key="u"
          class="thumb-item"
          :class="{ active: i === activeImgIndex }"
          @click="activeImgIndex = i; imgScale = 1; imgRotate = 0"
        >
          <img :src="`${ossDomain}${u}_148x148`" alt="缩略图" />
        </div>
      </div>

      <div class="mt-2">
        <ImageUpload
          scope="inbound_receipt"
          title="财务补充上传附件"
          :multiple="true"
          :limit="10"
          :urls="form.annex"
          @select="handleAnnexSelect"
        />
      </div>
    </div>

    <!-- 右侧：核价明细与入账确认 -->
    <div class="right-pane" v-loading="loadingRefPrices">
      <el-descriptions :column="3" border size="small" class="mb-3">
        <el-descriptions-item label="入库单号"><b>{{ receipt.code }}</b></el-descriptions-item>
        <el-descriptions-item :label="isReturn ? '退货客户' : '供应商'">
          <b>{{ isReturn ? receipt.customer_name : receipt.supplier_name }}</b>
          <el-tag
            :type="partnerTaxModeTagType(partnerDefaultTaxMode)"
            :effect="partnerDefaultTaxMode === 'tax_unset' ? 'dark' : 'light'"
            size="small"
            class="ml-2"
          >
            {{ partnerTaxModeShortLabel(partnerDefaultTaxMode) }}
          </el-tag>
        </el-descriptions-item>
        <el-descriptions-item label="录单人">{{ receipt.creator_name || "—" }}</el-descriptions-item>
      </el-descriptions>

      <el-alert
        type="info"
        :closable="false"
        class="mb-3"
        :title="isReturn
          ? '核价通过且全部定价后，将自动生成客户「退货冲减」流水冲减客户应收余额。'
          : '核价通过且全部定价后，将按物料总金额自动生成供应商「采购应付」流水（不含运费/杂费）；实际付款请在供应商往来流水中手工登记。'"
      />

      <el-form label-width="84px" size="small">
        <el-row :gutter="12">
          <el-col :span="8">
            <el-form-item label="入库类型">
              <el-select v-model="form.type" style="width: 100%" :disabled="true">
                <el-option v-for="t in InboundReceiptTypes" :key="t" :label="t" :value="t" />
              </el-select>
            </el-form-item>
          </el-col>
          <el-col :span="8">
            <el-form-item label="入库日期">
              <el-date-picker
                v-model="form.receiving_date"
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
                @update:model-value="(v: any) => applyHeaderTaxMode(v)"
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
              ? `该${partnerRoleLabel}尚未设置默认计税方式，请先选择本单「含税」或「未税」（确认入账时可一键补全档案）`
              : `该${partnerRoleLabel}为「混合（按单确认）」，请先明确选择本单「含税」或「未税」`
          "
        />

        <el-row :gutter="12">
          <el-col :span="12">
            <el-form-item label="我方主体">
              <OperatingEntitySelect
                v-model="form.operating_entity_id"
                :fallback-name="receipt.operating_entity_name || receipt.operating_entity_short_name"
                size="small"
                placeholder="默认继承入库主体"
              />
            </el-form-item>
          </el-col>
          <el-col :span="12">
            <CarrierPageItem :form="form" />
          </el-col>
        </el-row>

        <el-row :gutter="12">
          <el-col :span="12">
            <el-form-item label="运费(独立)">
              <el-input-number v-model="form.carrier_cost" :min="0" :precision="3" :controls="false" style="width: 100%" />
            </el-form-item>
          </el-col>
          <el-col :span="12">
            <el-form-item label="其他费用">
              <el-input-number v-model="form.other_cost" :min="0" :precision="3" :controls="false" style="width: 100%" />
            </el-form-item>
          </el-col>
        </el-row>
      </el-form>

      <div class="table-bar">
        <el-select
          v-model="addMaterialId"
          filterable
          remote
          clearable
          size="small"
          placeholder="核对发现漏录？按型号/名称补加物料"
          :remote-method="searchMaterials"
          :loading="searchLoading"
          style="width: 280px"
          @change="appendMaterial"
        >
          <el-option v-for="m in searchOptions" :key="m.id" :value="m.id" :label="`${m.model || '-'} / ${m.name}`" />
        </el-select>
        <div class="totals">
          <span>{{ isReturn ? "退货冲减总额" : "采购应付总额" }}：<b class="money-main">￥{{ totalMaterialAmount.toFixed(3) }}</b></span>
          <span class="ml-3">入开票池：<b class="money-tax">￥{{ totalTaxableAmount.toFixed(3) }}</b></span>
          <el-tag v-if="unpricedCount > 0" type="warning" size="small" class="ml-2">{{ unpricedCount }} 项未定价</el-tag>
        </div>
      </div>

      <el-table :data="lines" border stripe size="small" max-height="360">
        <el-table-column type="index" label="#" width="44" align="center" />
        <el-table-column label="物料 / 型号" min-width="155">
          <template #default="{ row }">
            <div class="font-medium">{{ row.name }}</div>
            <el-text type="info" size="small">{{ row.model }} {{ row.specification }}</el-text>
          </template>
        </el-table-column>
        <el-table-column label="实收数量" width="135" align="center">
          <template #default="{ row }">
            <QuantityInput v-model="row.quantity" :controls="false" :min="0.001" size="small" style="width: 82px" />
            <span class="ml-1">{{ row.unit }}</span>
            <div v-if="row.ref_price?.avg_quantity" class="ref-hint">
              均量 {{ row.ref_price.avg_quantity }}
            </div>
          </template>
        </el-table-column>
        <el-table-column label="核定单价" width="150" align="center">
          <template #default="{ row }">
            <el-input-number
              v-model="row.price"
              :controls="false"
              :precision="3"
              :min="0"
              size="small"
              style="width: 112px"
              @change="row.auto_filled = false"
            />
            <div v-if="row.ref_price?.price" class="ref-hint">
              历史参考 ￥{{ Number(row.ref_price.price || 0).toFixed(3) }} ({{ DateFormat(row.ref_price.last_date) }})
            </div>
          </template>
        </el-table-column>
        <el-table-column label="含税" width="60" align="center">
          <template #default="{ row }">
            <el-checkbox
              :model-value="row.tax_mode === 'tax_included'"
              :indeterminate="!row.tax_mode"
              @update:model-value="(v: any) => (row.tax_mode = v ? 'tax_included' : 'tax_excluded')"
            />
          </template>
        </el-table-column>
        <el-table-column label="小计" width="110" align="right">
          <template #default="{ row }">
            <b>￥{{ NP.times(Number(row.quantity || 0), Number(row.price || 0)).toFixed(3) }}</b>
          </template>
        </el-table-column>
        <el-table-column label="删" width="46" align="center">
          <template #default="{ $index }">
            <el-button type="danger" link size="small" @click="lines.splice($index, 1)">×</el-button>
          </template>
        </el-table-column>
      </el-table>

      <el-input
        v-model.trim="form.remark"
        class="mt-3"
        size="small"
        maxlength="500"
        placeholder="核价备注（可选）"
      />

      <div class="right-footer">
        <el-button type="danger" plain :loading="rejecting" @click="handleReject">退回仓管修改</el-button>
        <div class="right-footer-main">
          <el-button @click="emit('cancel')">取消</el-button>
          <el-button type="primary" :loading="submitting" @click="handleApprove">
            {{ isReturn ? "核价通过并冲减应收" : "核价通过并记入应付" }}
          </el-button>
        </div>
      </div>
    </div>
    <TaxConfirmDialog ref="taxConfirmRef" />
  </div>
</template>

<style scoped lang="scss">
.approve-workbench {
  display: grid;
  grid-template-columns: 42% 58%;
  gap: 16px;
  min-height: 540px;

  .left-pane {
    display: flex;
    flex-direction: column;
    padding: 12px;
    background-color: var(--zs-surface-subtle);
    border: 1px solid var(--zs-border);
    border-radius: var(--zs-radius-md);
  }

  .pane-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    margin-bottom: 10px;
  }

  .pane-title {
    font-weight: 600;
    color: var(--zs-ink);
  }

  .img-stage {
    display: flex;
    flex: 1;
    align-items: center;
    justify-content: center;
    min-height: 360px;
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

  .thumb-bar {
    display: flex;
    gap: 8px;
    margin-top: 8px;
    overflow-x: auto;
  }

  .thumb-item {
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

  .right-pane {
    display: flex;
    flex-direction: column;
  }

  .table-bar {
    display: flex;
    flex-wrap: wrap;
    gap: 8px;
    align-items: center;
    justify-content: space-between;
    margin-bottom: 8px;
  }

  .totals {
    font-family: var(--zs-font-num);
    font-size: 13px;
    font-variant-numeric: tabular-nums;
  }

  .money-main {
    font-size: 15px;
    color: var(--zs-danger);
  }

  .money-tax {
    color: var(--zs-brand);
  }

  .ref-hint {
    margin-top: 2px;
    font-size: 11px;
    line-height: 1.3;
    color: var(--zs-ink-muted);
  }

  .right-footer {
    display: flex;
    align-items: center;
    justify-content: space-between;
    padding-top: 14px;
    margin-top: auto;
    border-top: 1px solid var(--zs-border);
  }

  .right-footer-main {
    display: flex;
    gap: 10px;
  }
}
</style>
