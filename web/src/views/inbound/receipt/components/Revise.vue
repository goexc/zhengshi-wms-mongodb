<script setup lang="ts">
import { computed, ref } from 'vue';
import { ElMessage } from 'element-plus';
import NP from 'number-precision';
import { reqReviseInboundReceipt } from '@/api/inbound';
import type { InboundReceipt } from '@/api/inbound/types';

defineOptions({ name: 'InboundRevise' });

const props = defineProps<{ receipt: InboundReceipt }>();
const emit = defineEmits<{ success: []; cancel: [] }>();

const taxMode = ref<'tax_included' | 'tax_excluded'>(props.receipt.tax_mode === 'tax_excluded' ? 'tax_excluded' : 'tax_included');
const reason = ref('');
const saving = ref(false);
const rows = ref(
  (props.receipt.materials || []).map(m => ({
    index: m.index,
    id: m.id,
    name: m.name,
    model: m.model,
    unit: m.unit,
    actual_quantity: m.actual_quantity,
    estimated_quantity: m.estimated_quantity,
    price: m.price,
    tax_mode: (m.tax_mode === 'tax_excluded' ? 'tax_excluded' : 'tax_included') as 'tax_included' | 'tax_excluded',
  })),
);

const totalAmount = computed(() =>
  rows.value.reduce((s, r) => NP.plus(s, NP.times(Number(r.price || 0), Number(r.actual_quantity || r.estimated_quantity || 0))), 0),
);
const taxableAmount = computed(() =>
  rows.value.reduce(
    (s, r) =>
      s + (r.tax_mode === 'tax_excluded' ? 0 : NP.times(Number(r.price || 0), Number(r.actual_quantity || r.estimated_quantity || 0))),
    0,
  ),
);

async function submit() {
  saving.value = true;
  try {
    const res = await reqReviseInboundReceipt({
      id: props.receipt.id,
      revision_no: props.receipt.revision_no,
      tax_mode: taxMode.value,
      reason: reason.value.trim(),
      materials: rows.value.map(r => ({
        index: r.index,
        id: r.id,
        price: Number(r.price || 0),
        tax_mode: r.tax_mode,
      })),
    });
    if (res.code !== 200) {
      ElMessage.error(res.msg);
      return;
    }
    ElMessage.success(res.msg || '入库单核价成功');
    emit('success');
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <div>
    <el-alert
      title="核价会同步更新实收批次金额与开票池（保留原实收日期，不打乱历史月度账期）。"
      type="info"
      :closable="false"
      class="mb-3"
    />
    <div class="mb-3 flex items-center gap-4">
      <el-checkbox
        :model-value="taxMode === 'tax_included'"
        @update:model-value="(v: any) => { taxMode = v ? 'tax_included' : 'tax_excluded'; rows.forEach(r => { r.tax_mode = taxMode }) }"
      >表头默认含税（需收/开票）</el-checkbox>
      <span class="ml-auto text-sm">
        总金额：<b>¥ {{ totalAmount.toFixed(2) }}</b>
        <span class="ml-3">入开票池：<b class="text-blue-600">¥ {{ taxableAmount.toFixed(2) }}</b></span>
      </span>
    </div>
    <el-table :data="rows" border stripe class="mb-3">
      <el-table-column prop="index" label="序号" width="70" />
      <el-table-column prop="name" label="物料名称" min-width="150" />
      <el-table-column prop="model" label="型号" min-width="120" />
      <el-table-column label="实收/计划" width="120" align="center">
        <template #default="{ row }">{{ row.actual_quantity || row.estimated_quantity }} {{ row.unit }}</template>
      </el-table-column>
      <el-table-column label="单价" width="150">
        <template #default="{ row }">
          <el-input-number v-model="row.price" :min="0" :precision="3" :controls="false" style="width: 120px" />
        </template>
      </el-table-column>
      <el-table-column label="含税开票" width="100" align="center">
        <template #default="{ row }">
          <el-checkbox
            :model-value="row.tax_mode === 'tax_included'"
            @update:model-value="(v: any) => { row.tax_mode = v ? 'tax_included' : 'tax_excluded' }"
          >含税</el-checkbox>
        </template>
      </el-table-column>
    </el-table>
    <el-form label-width="90px">
      <el-form-item label="核价原因"><el-input v-model="reason" maxlength="200" placeholder="可选，如：供应商补报最终单价" /></el-form-item>
    </el-form>
    <div class="flex justify-end gap-2">
      <el-button @click="emit('cancel')">取消</el-button>
      <el-button type="primary" :loading="saving" @click="submit">保存核价</el-button>
    </div>
  </div>
</template>
