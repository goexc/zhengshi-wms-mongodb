<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import { ElMessage } from 'element-plus';
import NP from 'number-precision';
import { reqCorrectOutboundOrder, reqOutboundOrderMaterials } from '@/api/outbound';
import { reqCustomerList } from '@/api/customer';
import { reqMaterials } from '@/api/material';
import type { OutboundOrder } from '@/api/outbound/types';
import type { Customer } from '@/api/customer/types';
import type { Material } from '@/api/material/types';

defineOptions({ name: 'OutboundCorrect' });

const props = defineProps<{ order: OutboundOrder }>();
const emit = defineEmits<{ success: []; cancel: [] }>();

const loading = ref(false);
const saving = ref(false);
const customers = ref<Customer[]>([]);
const materialOptions = ref<Material[]>([]);
const customerId = ref(props.order.customer_id);
const operatingEntityId = ref(props.order.operating_entity_id || '');
const orderType = ref(props.order.type);
const taxMode = ref<'tax_included' | 'tax_excluded'>(props.order.tax_mode === 'tax_excluded' ? 'tax_excluded' : 'tax_included');
const remark = ref(props.order.remark || '');
const reason = ref('');

interface LineRow {
  material_id: string;
  name: string;
  model: string;
  unit: string;
  quantity?: number;
  price: number;
  tax_mode: 'tax_included' | 'tax_excluded';
}
const lines = ref<LineRow[]>([]);
const addMaterialId = ref('');

const totalAmount = computed(() =>
  lines.value.reduce((s, r) => NP.plus(s, NP.times(Number(r.price || 0), Number(r.quantity || 0))), 0),
);
const taxableAmount = computed(() =>
  lines.value.reduce(
    (s, r) => s + (r.tax_mode === 'tax_excluded' ? 0 : NP.times(Number(r.price || 0), Number(r.quantity || 0))),
    0,
  ),
);

async function searchMaterials(name = '') {
  const res = await reqMaterials({
    page: 1,
    size: 30,
    name,
    image: '',
    model: '',
    material: '',
    specification: '',
    surface_treatment: '',
    strength_grade: '',
  });
  if (res.code === 200) materialOptions.value = res.data.list || [];
}

function appendMaterial() {
  const m = materialOptions.value.find(i => i.id === addMaterialId.value);
  if (!m) return;
  if (lines.value.some(l => l.material_id === m.id)) {
    ElMessage.warning('该物料已在明细中');
    return;
  }
  lines.value.push({
    material_id: m.id,
    name: m.name,
    model: m.model,
    unit: m.unit,
    quantity: undefined,
    price: 0,
    tax_mode: taxMode.value,
  });
  addMaterialId.value = '';
}

async function submit() {
  if (!reason.value.trim()) {
    ElMessage.warning('请填写修正原因');
    return;
  }
  if (lines.value.length === 0) {
    ElMessage.warning('物料明细不能为空');
    return;
  }
  for (const l of lines.value) {
    const qty = Number(l.quantity);
    if (l.quantity == null || !Number.isFinite(qty) || qty <= 0) {
      ElMessage.warning(
        l.quantity == null
          ? `请填写物料 [${l.name}] 的数量`
          : `物料 [${l.name}] 数量必须大于 0`,
      );
      return;
    }
  }
  saving.value = true;
  try {
    const res = await reqCorrectOutboundOrder({
      code: props.order.code,
      revision_no: props.order.revision_no,
      customer_id: customerId.value,
      operating_entity_id: operatingEntityId.value || undefined,
      type: orderType.value,
      tax_mode: taxMode.value,
      remark: remark.value.trim(),
      reason: reason.value.trim(),
      materials: lines.value.map(l => ({
        material_id: l.material_id,
        quantity: Number(l.quantity),
        price: Number(l.price || 0),
        tax_mode: l.tax_mode,
      })),
    });
    if (res.code !== 200) {
      ElMessage.error(res.msg);
      return;
    }
    ElMessage.success(res.msg || '修正成功');
    emit('success');
  } finally {
    saving.value = false;
  }
}

onMounted(async () => {
  loading.value = true;
  try {
    const [cusRes, matRes] = await Promise.all([
      reqCustomerList(),
      reqOutboundOrderMaterials({ order_code: props.order.code }),
    ]);
    if (cusRes.code === 200) customers.value = cusRes.data.list || [];
    if (matRes.code === 200) {
      lines.value = (matRes.data || []).map(m => ({
        material_id: m.material_id,
        name: m.name,
        model: m.model,
        unit: m.unit,
        quantity: m.quantity,
        price: m.price,
        tax_mode: m.tax_mode === 'tax_excluded' ? 'tax_excluded' : 'tax_included',
      }));
    }
    void searchMaterials();
  } finally {
    loading.value = false;
  }
});
</script>

<template>
  <div v-loading="loading">
    <el-alert
      :title="`原单号 ${order.code} 保持不变；不触碰库存，自动同步应收流水、开票池、首次交付并记录审计日志。`"
      type="info"
      :closable="false"
      class="mb-3"
    />
    <el-form label-width="100px" inline>
      <el-form-item label="客户">
        <el-select
          v-model="customerId"
          filterable
          style="width: 240px"
          @change="(cid: string) => { const c = customers.find(i => i.id === cid); if (c?.operating_entity_id) operatingEntityId = c.operating_entity_id; }"
        >
          <el-option v-for="c in customers" :key="c.id" :label="c.name" :value="c.id" />
        </el-select>
      </el-form-item>
      <el-form-item label="我方主体">
        <OperatingEntitySelect
          v-model="operatingEntityId"
          :fallback-name="order.operating_entity_name || order.operating_entity_short_name"
          width="210px"
          placeholder="请选择我方交易主体"
        />
      </el-form-item>
      <el-form-item label="出库类型">
        <el-select v-model="orderType" style="width: 140px">
          <el-option value="销售出库" label="销售出库" />
          <el-option value="样品出库" label="样品出库" />
          <el-option value="赠品出库" label="赠品出库" />
        </el-select>
      </el-form-item>
      <el-form-item label="表头计税">
        <el-checkbox
          :model-value="taxMode === 'tax_included'"
          @update:model-value="(v: any) => { taxMode = v ? 'tax_included' : 'tax_excluded'; lines.forEach(l => { l.tax_mode = taxMode }) }"
        >含税（需开票）</el-checkbox>
      </el-form-item>
    </el-form>

    <div class="mb-2 flex items-center gap-2">
      <el-select v-model="addMaterialId" filterable remote :remote-method="searchMaterials" placeholder="搜索并追加物料" style="width: 300px">
        <el-option v-for="m in materialOptions" :key="m.id" :label="`${m.name} (${m.model})`" :value="m.id" />
      </el-select>
      <el-button type="primary" plain @click="appendMaterial">追加物料</el-button>
      <span class="ml-auto text-sm">
        总金额：<b>¥ {{ totalAmount.toFixed(3) }}</b>
        <span class="ml-3">入开票池：<b class="text-blue-600">¥ {{ taxableAmount.toFixed(3) }}</b></span>
      </span>
    </div>

    <el-table :data="lines" border stripe class="mb-3">
      <el-table-column prop="name" label="物料名称" min-width="150" />
      <el-table-column prop="model" label="型号" min-width="120" />
      <el-table-column label="数量" width="160">
        <template #default="{ row }">
          <QuantityInput v-model="row.quantity" :min="0.001" :controls="false" style="width: 100px" />
          <span class="ml-1">{{ row.unit }}</span>
        </template>
      </el-table-column>
      <el-table-column label="单价" width="140">
        <template #default="{ row }">
          <el-input-number v-model="row.price" :min="0" :precision="3" :controls="false" style="width: 110px" />
        </template>
      </el-table-column>
      <el-table-column label="含税开票" width="95" align="center">
        <template #default="{ row }">
          <el-checkbox
            :model-value="row.tax_mode === 'tax_included'"
            @update:model-value="(v: any) => { row.tax_mode = v ? 'tax_included' : 'tax_excluded' }"
          >含税</el-checkbox>
        </template>
      </el-table-column>
      <el-table-column label="小计" width="120" align="right">
        <template #default="{ row }">¥ {{ NP.times(Number(row.price || 0), Number(row.quantity || 0)).toFixed(3) }}</template>
      </el-table-column>
      <el-table-column label="操作" width="75" align="center">
        <template #default="{ $index }">
          <el-button link type="danger" @click="lines.splice($index, 1)">删除</el-button>
        </template>
      </el-table-column>
    </el-table>

    <el-form label-width="100px">
      <el-form-item label="修正原因" required>
        <el-input v-model="reason" maxlength="200" placeholder="例如：纸质单据实收少 20 件 / 客户录错" />
      </el-form-item>
      <el-form-item label="备注">
        <el-input v-model="remark" maxlength="500" />
      </el-form-item>
    </el-form>
    <div class="flex justify-end gap-2">
      <el-button @click="emit('cancel')">取消</el-button>
      <el-button type="primary" :loading="saving" @click="submit">确认修正</el-button>
    </div>
  </div>
</template>
