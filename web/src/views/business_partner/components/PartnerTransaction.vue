<script setup lang="ts">
import {computed, onBeforeUnmount, onMounted, reactive, ref, watch} from "vue";
import {ElMessage, FormRules} from "element-plus";
import dayjs from "dayjs";
import {PartnerTransaction} from "@/api/supplier/types.ts";
import {reqAddSupplierTransaction, reqSupplierTransactions} from "@/api/supplier";
import {reqAddCarrierTransaction, reqCarrierTransactions} from "@/api/carrier";
import {DateFormat, TimeFormat, parseBeijingDateStartUnix} from "@/utils/time.ts";

defineOptions({
  name: "PartnerTransaction",
});

type PartnerKind = "supplier" | "carrier";
type PartnerTxType = "opening_ap" | "purchase_ap" | "freight_ap" | "payment" | "return_debit" | "manual_adjustment";
type PartnerDirection = "payable_increase" | "payable_decrease";

interface TxOption {
  value: PartnerTxType;
  label: string;
  direction?: PartnerDirection;
}

interface RecordFormState {
  time: number;
  transaction_type: PartnerTxType;
  direction: PartnerDirection;
  idempotency_key: string;
  amount: number | undefined;
  source_code: string;
  remark: string;
  annex: string[];
}

const props = withDefaults(defineProps<{
  partnerKind: PartnerKind;
  partnerId: string;
  partnerName: string;
  initialPayable?: number;
  initialPrepaid?: number;
  initialPreset?: "increase" | "payment" | "";
}>(), {
  initialPayable: 0,
  initialPrepaid: 0,
  initialPreset: "",
});

const emit = defineEmits<{
  (e: "changed"): void;
}>();

const partnerLabel = computed(() => (props.partnerKind === "supplier" ? "供应商" : "承运商"));

const txOptions = computed<TxOption[]>(() => {
  if (props.partnerKind === "supplier") {
    return [
      {value: "purchase_ap", label: "采购应付", direction: "payable_increase"},
      {value: "payment", label: "付款结算", direction: "payable_decrease"},
      {value: "return_debit", label: "退货/扣款冲减", direction: "payable_decrease"},
      {value: "opening_ap", label: "期初应付", direction: "payable_increase"},
      {value: "manual_adjustment", label: "手工调账"},
    ];
  }
  return [
    {value: "freight_ap", label: "运费应付", direction: "payable_increase"},
    {value: "payment", label: "付款结算", direction: "payable_decrease"},
    {value: "return_debit", label: "扣款冲减", direction: "payable_decrease"},
    {value: "opening_ap", label: "期初应付", direction: "payable_increase"},
    {value: "manual_adjustment", label: "手工调账"},
  ];
});

const txTypeLabels: Record<string, string> = {
  opening_ap: "期初应付",
  purchase_ap: "采购应付",
  ap_adjustment: "应付调差",
  freight_ap: "运费应付",
  payment: "付款结算",
  return_debit: "退货/扣款冲减",
  manual_adjustment: "手工调账",
};

const statusLabels: Record<string, string> = {
  confirmed: "已生效",
  reversed: "已冲销",
  voided: "已作废",
};

const ossDomain = import.meta.env.VITE_OSS_DOMAIN || "";

const page = ref(1);
const size = ref(20);
const total = ref(0);
const list = ref<PartnerTransaction[]>([]);
const payableBalance = ref<number>(Number(props.initialPayable ?? 0));
const prepaidBalance = ref<number>(Number(props.initialPrepaid ?? 0));
const loading = ref(false);

const recordVisible = ref(false);
const submitting = ref(false);
const uploading = ref(false);
const recordError = ref("");
const recordFormRef = ref();
const pendingPayload = ref<RecordFormState | undefined>(undefined);
let recordWasUncertain = false;
let loadGeneration = 0;
let disposed = false;

const createIdempotencyKey = () => {
  const uuid = globalThis.crypto?.randomUUID?.() || `${Date.now()}-${Math.random().toString(16).slice(2)}`;
  return `partner:${props.partnerKind}:${props.partnerId}:${uuid}`;
};

const defaultTxType = (preset?: "increase" | "payment" | ""): PartnerTxType => {
  if (preset === "payment") return "payment";
  return props.partnerKind === "supplier" ? "purchase_ap" : "freight_ap";
};

const createEmptyRecordForm = (preset?: "increase" | "payment" | ""): RecordFormState => {
  const txType = defaultTxType(preset);
  const opt = txOptions.value.find(item => item.value === txType);
  return {
    time: dayjs().unix(),
    transaction_type: txType,
    direction: opt?.direction || "payable_increase",
    idempotency_key: createIdempotencyKey(),
    amount: undefined,
    source_code: "",
    remark: "",
    annex: [],
  };
};

const recordForm = ref<RecordFormState>(createEmptyRecordForm());

const recordTimeYmd = computed<string>({
  get: () => (recordForm.value.time > 0 ? DateFormat(recordForm.value.time) : ""),
  set: (ymd: string) => {
    recordForm.value.time = ymd ? parseBeijingDateStartUnix(ymd) : 0;
  },
});

const isManualAdjustment = computed(() => recordForm.value.transaction_type === "manual_adjustment");

watch(
  () => recordForm.value.transaction_type,
  nextType => {
    const opt = txOptions.value.find(item => item.value === nextType);
    if (opt?.direction) {
      recordForm.value.direction = opt.direction;
    }
  }
);

const rules = reactive<FormRules>({
  time: [
    {
      required: true,
      validator: (_rule, value, callback) => {
        const ts = Number(value);
        if (!Number.isFinite(ts) || ts <= 0) {
          callback(new Error("请选择交易日期"));
          return;
        }
        callback();
      },
      trigger: ["blur", "change"],
    },
  ],
  transaction_type: [
    {required: true, message: "请选择交易类型", trigger: ["blur", "change"]},
  ],
  direction: [
    {
      validator: (_rule, value, callback) => {
        if (recordForm.value.transaction_type === "manual_adjustment" && !value) {
          callback(new Error("手工调账必须明确余额方向"));
          return;
        }
        callback();
      },
      trigger: ["blur", "change"],
    },
  ],
  amount: [
    {
      required: true,
      validator: (_rule, value, callback) => {
        const num = Number(value);
        if (!Number.isFinite(num) || num <= 0) {
          callback(new Error("交易金额必须大于 0"));
          return;
        }
        callback();
      },
      trigger: ["blur", "change"],
    },
  ],
  remark: [
    {
      validator: (_rule, value, callback) => {
        if (recordForm.value.transaction_type === "manual_adjustment" && !String(value || "").trim()) {
          callback(new Error("手工调账请填写备注说明"));
          return;
        }
        callback();
      },
      trigger: ["blur", "change"],
    },
  ],
});

const getTransactions = async () => {
  if (!props.partnerId) return;
  const generation = ++loadGeneration;
  loading.value = true;
  try {
    const res = props.partnerKind === "supplier"
      ? await reqSupplierTransactions({page: page.value, size: size.value, supplier_id: props.partnerId})
      : await reqCarrierTransactions({page: page.value, size: size.value, carrier_id: props.partnerId});
    if (generation !== loadGeneration || disposed) return;
    if (res.code !== 200) throw new Error(res.msg || "查询财务流水失败");
    list.value = res.data.list || [];
    total.value = res.data.total || 0;
    payableBalance.value = Number(res.data.payable_balance ?? 0);
    prepaidBalance.value = Number(res.data.prepaid_balance ?? 0);
  } catch (error) {
    if (generation !== loadGeneration || disposed) return;
    list.value = [];
    total.value = 0;
    ElMessage.error(error instanceof Error ? error.message : "财务流水加载失败，请重试");
  } finally {
    if (generation === loadGeneration && !disposed) {
      loading.value = false;
    }
  }
};

const openRecordDialog = (preset?: "increase" | "payment" | "") => {
  if (submitting.value || uploading.value) return;
  if (!pendingPayload.value) {
    recordError.value = "";
    recordForm.value = createEmptyRecordForm(preset);
  }
  recordVisible.value = true;
};

const handleSelectAnnex = (image: string) => {
  if (submitting.value || pendingPayload.value) return;
  if (!recordForm.value.annex.includes(image)) {
    recordForm.value.annex.push(image);
  }
};

const handleRemoveAnnex = (image: string) => {
  if (submitting.value || pendingPayload.value) return;
  recordForm.value.annex = recordForm.value.annex.filter(item => item !== image);
};

const splitAnnex = (value: string): string[] =>
  (value || "").split(",").map(item => item.trim()).filter(Boolean);

const txTagType = (row: PartnerTransaction) => {
  if (row.direction === "payable_decrease") return "success";
  if (row.transaction_type === "manual_adjustment" || row.transaction_type === "ap_adjustment") return "warning";
  return "danger";
};

const txLabel = (row: PartnerTransaction) =>
  row.type || txTypeLabels[row.transaction_type] || row.transaction_type;

const handleSubmitRecord = async () => {
  if (disposed || submitting.value || uploading.value) return;
  submitting.value = true;
  recordError.value = "";
  try {
    if (!pendingPayload.value) {
      const valid = await recordFormRef.value?.validate().catch(() => false);
      if (!valid || disposed) return;
      if (!recordForm.value.idempotency_key) {
        recordForm.value.idempotency_key = createIdempotencyKey();
      }
      const opt = txOptions.value.find(item => item.value === recordForm.value.transaction_type);
      const direction: PartnerDirection = opt?.direction || recordForm.value.direction;
      pendingPayload.value = {
        ...recordForm.value,
        time: Math.floor(Number(recordForm.value.time)),
        amount: Number(recordForm.value.amount),
        direction,
        source_code: recordForm.value.source_code.trim(),
        remark: recordForm.value.remark.trim(),
        annex: [...recordForm.value.annex],
      };
    }

    const payload = pendingPayload.value;
    const res = props.partnerKind === "supplier"
      ? await reqAddSupplierTransaction({
          supplier_id: props.partnerId,
          time: payload.time,
          transaction_type: payload.transaction_type as Exclude<PartnerTxType, "freight_ap">,
          direction: payload.direction,
          idempotency_key: payload.idempotency_key,
          amount: Number(payload.amount),
          source_code: payload.source_code || undefined,
          remark: payload.remark || undefined,
          annex: payload.annex,
        })
      : await reqAddCarrierTransaction({
          carrier_id: props.partnerId,
          time: payload.time,
          transaction_type: payload.transaction_type as Exclude<PartnerTxType, "purchase_ap">,
          direction: payload.direction,
          idempotency_key: payload.idempotency_key,
          amount: Number(payload.amount),
          source_code: payload.source_code || undefined,
          remark: payload.remark || undefined,
          annex: payload.annex,
        });

    if (disposed) return;
    if (res.code !== 200) {
      throw Object.assign(new Error(res.msg || "记账失败"), {status: res.code});
    }

    pendingPayload.value = undefined;
    recordWasUncertain = false;
    ElMessage.success(res.msg || "记账成功");
    recordVisible.value = false;
    page.value = 1;
    await getTransactions();
    emit("changed");
  } catch (error) {
    if (disposed) return;
    const candidate = error as {status?: number; response?: {status?: number; data?: {msg?: string}}; message?: string};
    const status = candidate.response?.status ?? candidate.status;
    recordWasUncertain ||= !status || status >= 500;
    if (!recordWasUncertain) {
      pendingPayload.value = undefined;
    }
    recordError.value = `${candidate.response?.data?.msg || candidate.message || "请求失败"}。${
      pendingPayload.value ? "尚未确认结果，已保留本次提交，请点击“重试确认”。" : "请按提示修正后提交。"
    }`;
  } finally {
    if (!disposed) {
      submitting.value = false;
    }
  }
};

watch(
  () => [props.partnerKind, props.partnerId],
  () => {
    page.value = 1;
    payableBalance.value = Number(props.initialPayable ?? 0);
    prepaidBalance.value = Number(props.initialPrepaid ?? 0);
    pendingPayload.value = undefined;
    recordWasUncertain = false;
    void getTransactions();
  }
);

onMounted(() => {
  void getTransactions();
  if (props.initialPreset === "increase" || props.initialPreset === "payment") {
    openRecordDialog(props.initialPreset);
  }
});

onBeforeUnmount(() => {
  disposed = true;
  ++loadGeneration;
});
</script>

<template>
  <div class="partner-tx">
    <div class="summary-bar">
      <div class="summary-metrics">
        <div class="metric-item">
          <span class="metric-label">{{ partnerLabel }}</span>
          <el-text tag="b" size="large">{{ props.partnerName }}</el-text>
        </div>
        <div class="metric-item">
          <span class="metric-label">当前应付余额</span>
          <MoneyText :value="payableBalance" :precision="4" tone="danger" bold class="metric-num" />
        </div>
        <div class="metric-item">
          <span class="metric-label">预付 / 抵扣余额</span>
          <MoneyText
            :value="prepaidBalance"
            :precision="4"
            :tone="prepaidBalance > 0 ? 'success' : 'muted'"
            bold
            class="metric-num"
          />
        </div>
      </div>
      <div class="summary-actions">
        <el-button type="danger" plain icon="Plus" :disabled="loading" @click="openRecordDialog('increase')">
          +应付
        </el-button>
        <el-button type="success" plain icon="Minus" :disabled="loading" @click="openRecordDialog('payment')">
          -结款
        </el-button>
        <el-button type="primary" plain icon="Refresh" :loading="loading" @click="getTransactions">
          刷新
        </el-button>
      </div>
    </div>

    <el-alert
      v-if="props.partnerKind === 'supplier'"
      type="info"
      :closable="false"
      show-icon
      style="margin-bottom: 12px"
      title="采购/外协入库单经财务核价通过后会自动生成「采购应付」流水并增加应付余额；实际付款后请点击上方「-结款」手工登记「付款结算」。"
    />

    <el-table
      v-loading="loading"
      :data="list"
      border
      stripe
      size="default"
      class="tx-table"
    >
      <template #empty>
        <el-empty description="暂无财务流水"/>
      </template>
      <el-table-column label="流水编号" prop="code" width="210" show-overflow-tooltip/>
      <el-table-column label="交易类型" width="130" align="center">
        <template #default="{row}">
          <el-tag :type="txTagType(row)" size="small">{{ txLabel(row) }}</el-tag>
        </template>
      </el-table-column>
      <el-table-column label="余额方向" width="100" align="center">
        <template #default="{row}">
          <el-tag :type="row.direction === 'payable_decrease' ? 'success' : 'danger'" effect="plain" size="small">
            {{ row.direction === 'payable_decrease' ? '-应付' : '+应付' }}
          </el-tag>
        </template>
      </el-table-column>
      <el-table-column label="交易日期" width="120" align="center">
        <template #default="{row}">
          <span class="zs-num">{{ DateFormat(row.time) }}</span>
        </template>
      </el-table-column>
      <el-table-column label="交易金额" width="155" align="right">
        <template #default="{row}">
          <MoneyText
            :value="row.direction === 'payable_decrease' ? -Math.abs(Number(row.amount || 0)) : Math.abs(Number(row.amount || 0))"
            :precision="4"
            :tone="row.direction === 'payable_decrease' ? 'success' : 'danger'"
            bold
            signed
          />
        </template>
      </el-table-column>
      <el-table-column label="关联单号" width="180" show-overflow-tooltip>
        <template #default="{row}">
          <span>{{ row.source_code || '—' }}</span>
          <el-tag
            v-if="row.source_type === 'inbound_receipt'"
            size="small"
            type="primary"
            effect="plain"
            style="margin-left: 6px"
          >入库核价</el-tag>
        </template>
      </el-table-column>
      <el-table-column label="状态" width="90" align="center">
        <template #default="{row}">
          {{ statusLabels[row.status] || row.status || '—' }}
        </template>
      </el-table-column>
      <el-table-column label="备注" prop="remark" min-width="160" show-overflow-tooltip/>
      <el-table-column label="附件" width="140" align="center">
        <template #default="{row}">
          <div v-if="splitAnnex(row.annex).length > 0" class="annex-list">
            <el-image
              v-for="(img, idx) in splitAnnex(row.annex)"
              :key="idx"
              :src="`${ossDomain}${img}_148x148`"
              :preview-src-list="splitAnnex(row.annex).map(item => `${ossDomain}${item}`)"
              fit="cover"
              hide-on-click-modal
              preview-teleported
              class="annex-thumb"
            />
          </div>
          <span v-else>—</span>
        </template>
      </el-table-column>
      <el-table-column label="经办人" prop="creator_name" width="100"/>
      <el-table-column label="记账时间" width="170" align="center">
        <template #default="{row}">
          {{ TimeFormat(row.created_at) }}
        </template>
      </el-table-column>
    </el-table>

    <Pagination
      v-model:page="page"
      v-model:size="size"
      :total="total"
      :page-sizes="[20, 30, 50]"
      :disabled="loading"
      @change="getTransactions"
    />

    <el-dialog
      v-model="recordVisible"
      :title="`${partnerLabel}记账 - ${props.partnerName}`"
      width="680"
      draggable
      append-to-body
      :close-on-click-modal="false"
      :close-on-press-escape="!submitting && !uploading && !pendingPayload"
      :show-close="!submitting && !uploading && !pendingPayload"
    >
      <el-form
        ref="recordFormRef"
        :model="recordForm"
        :rules="rules"
        label-width="96px"
        :disabled="submitting || !!pendingPayload"
      >
        <el-form-item :label="partnerLabel">
          <el-text tag="b">{{ props.partnerName }}</el-text>
        </el-form-item>
        <el-form-item label="交易日期" prop="time">
          <el-date-picker
            v-model="recordTimeYmd"
            type="date"
            placeholder="请选择交易日期"
            value-format="YYYY-MM-DD"
            style="width: 100%;"
          />
        </el-form-item>
        <el-form-item label="交易类型" prop="transaction_type">
          <el-radio-group v-model="recordForm.transaction_type">
            <el-radio-button
              v-for="opt in txOptions"
              :key="opt.value"
              :label="opt.value"
            >
              {{ opt.label }}
            </el-radio-button>
          </el-radio-group>
        </el-form-item>
        <el-form-item v-if="isManualAdjustment" label="调账方向" prop="direction">
          <el-radio-group v-model="recordForm.direction">
            <el-radio label="payable_increase">调增应付（+应付）</el-radio>
            <el-radio label="payable_decrease">调减应付（-应付）</el-radio>
          </el-radio-group>
        </el-form-item>
        <el-form-item label="交易金额" prop="amount">
          <el-input-number
            v-model="recordForm.amount"
            :min="0.0001"
            :precision="4"
            :step="100"
            :controls="false"
            placeholder="请输入交易金额"
            style="width: 100%;"
          />
        </el-form-item>
        <el-form-item label="关联单号" prop="source_code">
          <el-input
            v-model.trim="recordForm.source_code"
            maxlength="64"
            placeholder="可选，如采购单号、入库单号或运单号"
            clearable
          />
        </el-form-item>
        <el-form-item label="备注" prop="remark">
          <el-input
            v-model.trim="recordForm.remark"
            type="textarea"
            :rows="2"
            maxlength="500"
            show-word-limit
            :placeholder="isManualAdjustment ? '手工调账必须填写原因说明' : '可选，填写付款方式、对账说明等'"
          />
        </el-form-item>
        <el-form-item label="附件凭证">
          <ImageUpload
            :multiple="true"
            :limit="10"
            :urls="recordForm.annex"
            :disabled="submitting || !!pendingPayload"
            @select="handleSelectAnnex"
            @remove="handleRemoveAnnex"
            @uploading="uploading = $event"
          />
        </el-form-item>
        <el-form-item v-if="recordForm.annex.length > 0">
          <div class="uploaded-preview">
            <div v-for="(img, idx) in recordForm.annex" :key="idx" class="preview-item">
              <el-image
                :src="`${ossDomain}${img}_148x148`"
                :preview-src-list="[`${ossDomain}${img}`]"
                fit="cover"
                preview-teleported
                class="preview-img"
              />
              <el-button
                class="preview-remove"
                type="danger"
                icon="Delete"
                circle
                size="small"
                :disabled="submitting || !!pendingPayload"
                @click="handleRemoveAnnex(img)"
              />
            </div>
          </div>
        </el-form-item>
      </el-form>
      <el-alert v-if="recordError" :title="recordError" type="error" :closable="false" show-icon/>
      <template #footer>
        <el-button plain :disabled="submitting || uploading || !!pendingPayload" @click="recordVisible = false">
          取消
        </el-button>
        <el-button plain type="primary" :loading="submitting" :disabled="uploading" @click="handleSubmitRecord">
          {{ pendingPayload ? '重试确认' : '确认记账' }}
        </el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.partner-tx {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.summary-bar {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
  align-items: center;
  justify-content: space-between;
  padding: 12px 16px;
  background-color: var(--zs-surface-subtle);
  border: 1px solid var(--zs-border);
  border-left: 3px solid var(--zs-brand);
  border-radius: var(--zs-radius-sm);
}

.summary-metrics {
  display: flex;
  flex-wrap: wrap;
  gap: 12px 28px;
  align-items: center;
}

.metric-item {
  display: flex;
  flex-direction: column;
  gap: 3px;
}

.metric-label {
  font-size: 12px;
  color: var(--zs-ink-muted);
}

.metric-num {
  font-size: 17px;
}

.summary-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
}

.tx-table {
  width: 100%;
}

.annex-list {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  justify-content: center;
}

.annex-thumb {
  width: 44px;
  height: 44px;
  border-radius: 4px;
}

.uploaded-preview {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
}

.preview-item {
  position: relative;
  width: 96px;
  height: 96px;
}

.preview-img {
  width: 96px;
  height: 96px;
  border-radius: 4px;
}

.preview-remove {
  position: absolute;
  top: 4px;
  right: 4px;
}
</style>
