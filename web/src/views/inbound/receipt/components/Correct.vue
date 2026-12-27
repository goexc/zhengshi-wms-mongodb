<script setup lang="ts">
import { computed, onMounted, reactive, ref } from "vue";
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
import { reqCorrectInboundReceipt } from "@/api/inbound";
import type { InboundReceipt, TaxMode } from "@/api/inbound/types.ts";
import { reqMaterials } from "@/api/material";
import type { Material } from "@/api/material/types.ts";
import SupplierListItem from "@/components/Supplier/SupplierListItem.vue";
import CustomerListItem from "@/components/Customer/CustomerListItem.vue";
import CarrierPageItem from "@/components/Carrier/CarrierPageItem.vue";
import { DateFormat, beijingStartOfDayUnix } from "@/utils/time.ts";

defineOptions({ name: "InboundCorrect" });

const props = defineProps<{ receipt: InboundReceipt }>();
const emit = defineEmits<{ success: []; cancel: [] }>();

const authStore = useAuthStore();
const taxConfirmRef = ref<TaxConfirmDialogExpose | null>(null);
const formRef = ref<FormInstance>();
const saving = ref(false);
const searchLoading = ref(false);
const searchOptions = ref<Material[]>([]);
const addMaterialId = ref("");

interface CorrectLine {
  material_id: string;
  name: string;
  model: string;
  unit: string;
  quantity?: number;
  price: number;
  tax_mode: "" | TaxMode;
}

const form = reactive({
  type: props.receipt.type || "采购入库",
  supplier_id: props.receipt.supplier_id || "",
  customer_id: props.receipt.customer_id || "",
  operating_entity_id: props.receipt.operating_entity_id || "",
  receiving_date: props.receipt.receiving_date
    ? DateFormat(props.receipt.receiving_date)
    : DateFormat(beijingStartOfDayUnix()),
  tax_mode: (props.receipt.tax_mode === "tax_excluded" ? "tax_excluded" : "tax_included") as "" | TaxMode,
  carrier_id: props.receipt.carrier_id || "",
  carrier_cost: Number(props.receipt.carrier_cost || 0),
  other_cost: Number(props.receipt.other_cost || 0),
  remark: props.receipt.remark || "",
  reason: "",
});

const lines = ref<CorrectLine[]>([]);
const isReturn = computed(() => form.type === "退货入库");
const selectedPartnerName = ref(
  props.receipt.type === "退货入库" ? props.receipt.customer_name : props.receipt.supplier_name,
);
const selectedPartnerTaxMode = ref<PartnerDefaultTaxMode>(
  normalizePartnerTaxMode(props.receipt.partner_default_tax_mode),
);
const partnerChanged = computed(() => {
  const wasReturn = props.receipt.type === "退货入库";
  if (wasReturn !== isReturn.value) return true;
  return isReturn.value
    ? form.customer_id !== props.receipt.customer_id
    : form.supplier_id !== props.receipt.supplier_id;
});
const canEditCurrentPartner = computed(() =>
  authStore.authButtonListGet.some(
    (item) =>
      item.perms ===
      (isReturn.value ? "business_partner:customer:edit" : "business_partner:supplier:edit"),
  ),
);
const needsExplicitTaxConfirm = computed(
  () => partnerChanged.value && partnerRequiresExplicitTaxConfirm(selectedPartnerTaxMode.value),
);

const applyHeaderTaxMode = (mode: TaxMode) => {
  form.tax_mode = mode;
  lines.value.forEach((l) => {
    l.tax_mode = mode;
  });
};

const handlePartnerPicked = (partner: { name?: string; operating_entity_id?: string; default_tax_mode?: string } | undefined) => {
  if (!partner) return;
  selectedPartnerName.value = partner.name || "";
  if (partner.operating_entity_id) {
    form.operating_entity_id = partner.operating_entity_id;
  }
  const mode = normalizePartnerTaxMode(partner.default_tax_mode);
  selectedPartnerTaxMode.value = mode;
  if (partnerChanged.value) {
    if (mode === "tax_included" || mode === "tax_excluded") {
      applyHeaderTaxMode(mode);
    } else {
      form.tax_mode = "";
      lines.value.forEach((l) => {
        l.tax_mode = "";
      });
    }
  }
};

const totalAmount = computed(() =>
  lines.value.reduce((s, r) => NP.plus(s, NP.times(Number(r.quantity || 0), Number(r.price || 0))), 0),
);
const taxableAmount = computed(() =>
  lines.value.reduce(
    (s, r) => (r.tax_mode === "tax_included" ? NP.plus(s, NP.times(Number(r.quantity || 0), Number(r.price || 0))) : s),
    0,
  ),
);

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
  reason: [{ required: true, message: "请填写修正原因", trigger: ["blur", "change"] }],
});

const handleTypeChange = () => {
  if (isReturn.value) form.supplier_id = "";
  else form.customer_id = "";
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

const appendMaterial = (materialId: string) => {
  if (!materialId) return;
  const target = searchOptions.value.find((m) => m.id === materialId);
  addMaterialId.value = "";
  if (!target) return;
  if (lines.value.some((l) => l.material_id === target.id)) {
    ElMessage.warning("该物料已在明细中");
    return;
  }
  lines.value.push({
    material_id: target.id,
    name: target.name,
    model: target.model,
    unit: target.unit,
    quantity: undefined,
    price: 0,
    tax_mode: form.tax_mode,
  });
};

const submit = async () => {
  if (saving.value) return;
  const valid = await formRef.value?.validate().catch(() => false);
  if (!valid) return;
  if (lines.value.length === 0) {
    ElMessage.error("物料明细不能为空");
    return;
  }
  for (let i = 0; i < lines.value.length; i++) {
    const line = lines.value[i];
    const qty = Number(line.quantity);
    if (line.quantity == null || !Number.isFinite(qty) || qty <= 0) {
      ElMessage.warning(
        line.quantity == null
          ? `请填写第 ${i + 1} 行「${line.name}」的数量`
          : `第 ${i + 1} 行「${line.name}」数量必须大于 0`,
      );
      return;
    }
  }
  if (!isExplicitDocumentTaxMode(form.tax_mode)) {
    ElMessage.warning("新选往来单位未设置明确默认计税方式（或为混合计税），请先选择本单「含税」或「未税」");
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
      partnerName: selectedPartnerName.value || (isReturn.value ? props.receipt.customer_name : props.receipt.supplier_name),
      partnerDefaultTaxMode: selectedPartnerTaxMode.value,
      headerTaxMode: effectiveHeaderTax,
      includedLineCount,
      excludedLineCount,
      includedAmount,
      excludedAmount,
      canSavePartnerDefault: canEditCurrentPartner.value,
      confirmButtonText: "确认修正",
    });
    if (!confirmRes.confirmed) return;
    savePartnerDefaultMode = confirmRes.savePartnerDefaultMode;
  }

  saving.value = true;
  try {
    const res = await reqCorrectInboundReceipt({
      id: props.receipt.id,
      revision_no: props.receipt.revision_no,
      type: form.type,
      supplier_id: isReturn.value ? undefined : form.supplier_id,
      customer_id: isReturn.value ? form.customer_id : undefined,
      operating_entity_id: form.operating_entity_id || undefined,
      receiving_date: (form.receiving_date || "").trim() || undefined,
      tax_mode: effectiveHeaderTax,
      carrier_id: form.carrier_id || undefined,
      carrier_cost: Number(form.carrier_cost || 0),
      other_cost: Number(form.other_cost || 0),
      remark: form.remark.trim(),
      reason: form.reason.trim(),
      materials: lines.value.map((l) => ({
        material_id: l.material_id,
        quantity: Number(l.quantity),
        price: Number(l.price || 0),
        tax_mode: isExplicitDocumentTaxMode(l.tax_mode) ? l.tax_mode : effectiveHeaderTax,
      })),
    });
    if (res.code === 200) {
      ElMessage.success(res.msg || "原单修正成功");
      if (savePartnerDefaultMode) {
        const pid = isReturn.value ? form.customer_id : form.supplier_id;
        await applyPartnerDefaultTaxMode(
          isReturn.value ? "customer" : "supplier",
          pid,
          selectedPartnerName.value,
          savePartnerDefaultMode,
        );
      }
      emit("success");
    } else {
      ElMessage.error(res.msg || "原单修正失败");
    }
  } finally {
    saving.value = false;
  }
};

onMounted(() => {
  lines.value = (props.receipt.materials || []).map((m) => {
    const qty = Number(m.quantity || m.actual_quantity || m.estimated_quantity || 0);
    return {
      material_id: m.id,
      name: m.name,
      model: m.model,
      unit: m.unit,
      quantity: qty > 0 ? qty : undefined,
      price: Number(m.price || 0),
      tax_mode: (m.tax_mode === "tax_excluded" ? "tax_excluded" : "tax_included") as TaxMode,
    };
  });
});
</script>

<template>
  <div>
    <el-alert
      type="warning"
      :closable="false"
      show-icon
      class="mb-3"
      :title="`原单修正：${receipt.code}（保留原单号，记录审计日志）`"
      description="支持修正往来单位、数量、物料、单价、计税和入库日期；如更换往来单位，将原子撤销旧伙伴下本单产生的流水并在新伙伴入账，手工付款/回款不受影响。"
    />
    <el-form ref="formRef" :model="form" :rules="rules" label-width="96px" size="small">
      <el-row :gutter="12">
        <el-col :span="12">
          <el-form-item label="入库类型" prop="type">
            <el-radio-group v-model="form.type" @change="handleTypeChange">
              <el-radio-button v-for="t in InboundReceiptTypes" :key="t" :value="t" :label="t" />
            </el-radio-group>
          </el-form-item>
        </el-col>
        <el-col :span="12">
          <el-form-item label="入库日期">
            <el-date-picker v-model="form.receiving_date" type="date" value-format="YYYY-MM-DD" style="width: 100%" />
          </el-form-item>
        </el-col>
      </el-row>

      <el-row :gutter="12">
        <el-col :span="12">
          <SupplierListItem
            v-if="!isReturn"
            :form="form"
            @select="handlePartnerPicked"
          />
          <CustomerListItem
            v-else
            :form="form"
            @select="handlePartnerPicked"
          />
        </el-col>
        <el-col :span="12">
          <el-form-item label="我方交易主体">
            <OperatingEntitySelect
              v-model="form.operating_entity_id"
              :fallback-name="receipt.operating_entity_name || receipt.operating_entity_short_name"
              size="small"
              placeholder="请选择我方交易主体"
            />
          </el-form-item>
        </el-col>
      </el-row>

      <el-row :gutter="12">
        <el-col :span="24">
          <el-form-item label="表头计税">
            <el-radio-group
              :model-value="form.tax_mode"
              size="small"
              @update:model-value="(v: any) => applyHeaderTaxMode(v)"
            >
              <el-radio-button value="tax_included">含税（入开票池）</el-radio-button>
              <el-radio-button value="tax_excluded">未税（不入票池）</el-radio-button>
            </el-radio-group>
            <el-tag
              :type="partnerTaxModeTagType(selectedPartnerTaxMode)"
              :effect="selectedPartnerTaxMode === 'tax_unset' ? 'dark' : 'light'"
              size="small"
              class="ml-2"
            >
              伙伴默认：{{ partnerTaxModeShortLabel(selectedPartnerTaxMode) }}
            </el-tag>
          </el-form-item>
        </el-col>
      </el-row>

      <el-alert
        v-if="needsExplicitTaxConfirm && !form.tax_mode"
        type="warning"
        :closable="false"
        show-icon
        class="mb-3"
        :title="
          selectedPartnerTaxMode === 'tax_unset'
            ? '新选往来单位尚未设置默认计税方式，请明确选择本单「含税」或「未税」（提交时可一键补全档案）。'
            : '新选往来单位为「混合（按单确认）」，请明确选择本单「含税」或「未税」。'
        "
      />

      <el-row :gutter="12">
        <el-col :span="10">
          <CarrierPageItem :form="form" />
        </el-col>
        <el-col :span="7">
          <el-form-item label="运费">
            <el-input-number v-model="form.carrier_cost" :min="0" :precision="3" :controls="false" style="width: 100%" />
          </el-form-item>
        </el-col>
        <el-col :span="7">
          <el-form-item label="其他费用">
            <el-input-number v-model="form.other_cost" :min="0" :precision="3" :controls="false" style="width: 100%" />
          </el-form-item>
        </el-col>
      </el-row>

      <div class="mb-2 flex items-center justify-between">
        <el-select
          v-model="addMaterialId"
          filterable
          remote
          clearable
          size="small"
          placeholder="补充添加物料（按型号或名称）"
          :remote-method="searchMaterials"
          :loading="searchLoading"
          style="width: 300px"
          @change="appendMaterial"
        >
          <el-option v-for="m in searchOptions" :key="m.id" :value="m.id" :label="`${m.model || '-'} / ${m.name}`" />
        </el-select>
        <span class="text-sm">
          修正后总金额：<b>￥{{ totalAmount.toFixed(3) }}</b>
          <span class="ml-3">入票池：<b class="text-blue-600">￥{{ taxableAmount.toFixed(3) }}</b></span>
        </span>
      </div>

      <el-table :data="lines" border stripe size="small" max-height="260" class="mb-3">
        <el-table-column type="index" label="#" width="44" align="center" />
        <el-table-column label="物料名称" prop="name" min-width="140" />
        <el-table-column label="型号" prop="model" min-width="110" />
        <el-table-column label="数量" width="140" align="center">
          <template #default="{ row }">
            <QuantityInput v-model="row.quantity" :controls="false" :min="0.001" size="small" style="width: 85px" />
            <span class="ml-1">{{ row.unit }}</span>
          </template>
        </el-table-column>
        <el-table-column label="单价" width="130" align="center">
          <template #default="{ row }">
            <el-input-number v-model="row.price" :controls="false" :precision="3" :min="0" size="small" style="width: 100px" />
          </template>
        </el-table-column>
        <el-table-column label="含税" width="66" align="center">
          <template #default="{ row }">
            <el-checkbox
              :model-value="row.tax_mode === 'tax_included'"
              :indeterminate="!row.tax_mode"
              @update:model-value="(v: any) => (row.tax_mode = v ? 'tax_included' : 'tax_excluded')"
            />
          </template>
        </el-table-column>
        <el-table-column label="小计" width="110" align="right">
          <template #default="{ row }">￥{{ NP.times(Number(row.quantity || 0), Number(row.price || 0)).toFixed(3) }}</template>
        </el-table-column>
        <el-table-column label="删" width="46" align="center">
          <template #default="{ $index }">
            <el-button type="danger" link size="small" @click="lines.splice($index, 1)">×</el-button>
          </template>
        </el-table-column>
      </el-table>

      <el-form-item label="修正原因" prop="reason">
        <el-input v-model.trim="form.reason" maxlength="200" placeholder="必填，如：核对送货单原件发现数量/供应商录错" />
      </el-form-item>
      <el-form-item label="单据备注">
        <el-input v-model.trim="form.remark" maxlength="500" placeholder="可选" />
      </el-form-item>
    </el-form>

    <div class="flex justify-end gap-2 mt-3">
      <el-button @click="emit('cancel')">取消</el-button>
      <el-button type="primary" :loading="saving" @click="submit">确认原单修正</el-button>
    </div>
    <TaxConfirmDialog ref="taxConfirmRef" />
  </div>
</template>
