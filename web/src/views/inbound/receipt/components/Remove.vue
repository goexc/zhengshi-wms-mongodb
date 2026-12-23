<script setup lang="ts">
import { computed, onMounted, ref, watch } from "vue";
import { ElMessage } from "element-plus";
import { reqInboundRemovePreview, reqRemoveInboundReceipt } from "@/api/inbound";
import type { InboundRemovePreview } from "@/api/inbound/types.ts";

defineOptions({ name: "InboundRemove" });

const props = defineProps<{
  id: string;
  code: string;
}>();

const emit = defineEmits<{
  cancel: [];
  success: [];
}>();

const loading = ref(false);
const submitting = ref(false);
const error = ref("");
const preview = ref<InboundRemovePreview | null>(null);

const money = (v: number) => (Number.isFinite(v) ? `￥${v.toFixed(4)}` : "—");
const isSupplier = computed(() => preview.value?.partner_type === "supplier");
const balanceLabel = computed(() => (isSupplier.value ? "供应商应付余额" : "客户应收余额"));
const creditLabel = computed(() => (isSupplier.value ? "供应商预付/抵扣" : "客户贷项余额"));

const loadPreview = async () => {
  if (!props.id) return;
  loading.value = true;
  error.value = "";
  try {
    const res = await reqInboundRemovePreview(props.id);
    if (res.code === 200) {
      preview.value = res.data;
    } else {
      preview.value = null;
      error.value = res.msg || "获取删除预览失败";
    }
  } finally {
    loading.value = false;
  }
};

const confirmDelete = async () => {
  if (!preview.value?.allowed || submitting.value) return;
  submitting.value = true;
  error.value = "";
  try {
    const res = await reqRemoveInboundReceipt(props.id, preview.value.preview_token);
    if (res.code === 200) {
      ElMessage.success(res.msg || "删除成功");
      emit("success");
    } else {
      error.value = res.msg || "删除失败";
      await loadPreview();
    }
  } finally {
    submitting.value = false;
  }
};

watch(() => props.id, () => {
  loadPreview();
});

onMounted(loadPreview);
</script>

<template>
  <div v-loading="loading" class="remove-box">
    <el-alert
      type="warning"
      :closable="false"
      show-icon
      class="mb-3"
      :title="`确认删除入库单 ${code}？`"
      description="删除将同步移除本入库单产生的应付/退货冲减及调差流水并重算余额；手工登记的付款结算与客户回款将完整保留。删除后不可恢复。"
    />
    <el-alert v-if="error" type="error" :closable="false" show-icon :title="error" class="mb-3" />

    <template v-if="preview">
      <el-descriptions :column="2" border size="small" class="mb-3">
        <el-descriptions-item label="入库单号">{{ preview.code }}</el-descriptions-item>
        <el-descriptions-item label="入库类型">{{ preview.type }}</el-descriptions-item>
        <el-descriptions-item label="当前状态">{{ preview.status }}</el-descriptions-item>
        <el-descriptions-item label="财务状态">
          {{ preview.finance_status === "pending_review" ? "待财务核价" : "已核验入账" }}
        </el-descriptions-item>
        <el-descriptions-item :label="isSupplier ? '供应商' : '客户'" :span="2">
          {{ preview.partner_name || "—" }}
        </el-descriptions-item>
        <el-descriptions-item label="将移除关联流水">{{ preview.transaction_count }} 条</el-descriptions-item>
        <el-descriptions-item label="影响金额">{{ money(preview.ledger_impact) }}</el-descriptions-item>
        <el-descriptions-item :label="`当前${balanceLabel}`">{{ money(preview.balance_before) }}</el-descriptions-item>
        <el-descriptions-item :label="`删除后${balanceLabel}`">{{ money(preview.balance_after) }}</el-descriptions-item>
        <el-descriptions-item :label="`当前${creditLabel}`">{{ money(preview.credit_before) }}</el-descriptions-item>
        <el-descriptions-item :label="`删除后${creditLabel}`">{{ money(preview.credit_after) }}</el-descriptions-item>
      </el-descriptions>

      <el-alert
        v-if="!preview.allowed"
        type="error"
        :closable="false"
        show-icon
        class="mb-3"
        :title="preview.block_reason || '当前入库单不可删除'"
      />
    </template>

    <div class="flex justify-end gap-2 mt-3">
      <el-button @click="emit('cancel')">取消</el-button>
      <el-button @click="loadPreview" :loading="loading">刷新预览</el-button>
      <el-button
        type="danger"
        :disabled="!preview?.allowed"
        :loading="submitting"
        @click="confirmDelete"
      >
        确认永久删除
      </el-button>
    </div>
  </div>
</template>
