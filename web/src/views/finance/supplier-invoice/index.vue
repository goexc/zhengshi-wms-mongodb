<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue';
import { ElMessage } from 'element-plus';
import type { FormInstance, FormRules } from 'element-plus';
import { useAuthStore } from '@/store/modules/auth';
import { reqSuppliers } from '@/api/supplier';
import {
  getSupplierInvoices,
  getSupplierInvoice,
  saveSupplierInvoice,
  voidSupplierInvoice,
} from '@/api/finance_invoice';
import type {
  SupplierInvoice,
  SupplierInvoiceQuery,
  SupplierInvoiceSaveRequest,
} from '@/api/finance_invoice/types';
import type { DocumentSummary } from '@/api/customer_documents/types';
import DocumentAttachments from '../components/DocumentAttachments.vue';
import { dayStart, dayEnd, dateInput, invoiceTotals, operationKey } from '../components/document-utils';

defineOptions({ name: 'SupplierInvoice' });

const auth = useAuthStore();
const can = (action: string) => {
  const btns = auth.authButtonListGet;
  if (!btns || btns.length === 0) return false;
  return btns.some(item => item.perms === `finance:supplier_invoice:${action}`);
};

const query = ref<SupplierInvoiceQuery>({ page: 1, size: 20, supplier_id: '', operating_entity_id: '', keyword: '', status: '' });
const dates = ref<string[]>([]);
const rows = ref<SupplierInvoice[]>([]);
const total = ref(0);
const summary = ref<DocumentSummary>({ count: 0 });
const loading = ref(false);
const pageError = ref('');

const supplierOptions = ref<{ id: string; name: string; operating_entity_id?: string }[]>([]);
const suppliersLoading = ref(false);

const money = (v?: number) => (v ?? 0).toLocaleString('zh-CN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const dateText = (v?: number, withTime = false) =>
  v
    ? new Date(v * 1000).toLocaleString(
        'zh-CN',
        withTime ? { hour12: false, timeZone: 'Asia/Shanghai' } : { year: 'numeric', month: '2-digit', day: '2-digit', timeZone: 'Asia/Shanghai' },
      )
    : '—';
const historyLabel = (v: string) => ({ create: '登记', update: '修改', void: '作废' }[v] || v);

async function loadSuppliers(name = '') {
  suppliersLoading.value = true;
  try {
    const res = await reqSuppliers({ page: 1, size: 50, name, code: '', manager: '', contact: '', email: '', level: 0 });
    if (res.code === 200) {
      const pinned = supplierOptions.value.filter(i => i.id === query.value.supplier_id || i.id === form.value.supplier_id);
      supplierOptions.value = [...new Map([...pinned, ...res.data.list].map(i => [i.id, { id: i.id, name: i.name, operating_entity_id: (i as { operating_entity_id?: string }).operating_entity_id }])).values()];
    }
  } finally {
    suppliersLoading.value = false;
  }
}

async function load() {
  if (!can('list')) return;
  loading.value = true;
  pageError.value = '';
  try {
    const res = await getSupplierInvoices({
      ...query.value,
      date_start: dates.value?.length === 2 ? dayStart(dates.value[0]) : undefined,
      date_end: dates.value?.length === 2 ? dayEnd(dates.value[1]) : undefined,
    });
    if (res.code !== 200) throw new Error(res.msg);
    rows.value = res.data.list || [];
    total.value = res.data.total;
    summary.value = res.data.summary;
  } catch (e: unknown) {
    rows.value = [];
    total.value = 0;
    summary.value = { count: 0 };
    pageError.value = (e as Error)?.message || '加载失败';
  } finally {
    loading.value = false;
  }
}

function search() {
  query.value.page = 1;
  void load();
}
function reset() {
  query.value = { page: 1, size: 20, supplier_id: '', operating_entity_id: '', keyword: '', status: '' };
  dates.value = [];
  void load();
}

const today = () => dateInput(Math.floor(Date.now() / 1000));
const emptyForm = () => ({
  id: '',
  version: 0,
  supplier_id: query.value.supplier_id || '',
  operating_entity_id: '',
  operating_entity_name: '',
  invoice_number: '',
  invoice_date: today(),
  tax_rate: 13,
  amount_excluding_tax: 0,
  tax_amount: 0,
  annex: [] as string[],
  related_codes: [] as string[],
  remark: '',
});
const form = ref(emptyForm());
const handleFormSupplierChange = (supplierId: string) => {
  const matched = supplierOptions.value.find(i => i.id === supplierId);
  if (matched?.operating_entity_id) {
    form.value.operating_entity_id = matched.operating_entity_id;
  }
};
const formRef = ref<FormInstance>();
const editVisible = ref(false);
const saving = ref(false);
const uploading = ref(false);
const formError = ref('');
let saveKey = '';

const totalAmount = computed(() => (Math.round((form.value.amount_excluding_tax || 0) * 100) + Math.round((form.value.tax_amount || 0) * 100)) / 100);
function calculateTax() {
  form.value.tax_amount = invoiceTotals(form.value.amount_excluding_tax, form.value.tax_rate).tax_amount;
}
watch(() => [form.value.amount_excluding_tax, form.value.tax_rate], () => {
  if (editVisible.value) calculateTax();
});

const rules: FormRules = {
  supplier_id: [{ required: true, message: '请选择供应商', trigger: 'change' }],
  invoice_number: [{ required: true, whitespace: true, message: '请填写发票号码', trigger: 'blur' }],
  invoice_date: [{ required: true, message: '请选择开票日期', trigger: 'change' }],
  amount_excluding_tax: [
    {
      required: true,
      validator: (_r, v, cb) => cb(Number.isFinite(v) && v > 0 ? undefined : new Error('请输入大于 0 的金额')),
      trigger: ['blur', 'change'],
    },
  ],
};

async function openEdit(row?: SupplierInvoice) {
  formError.value = '';
  if (row) {
    const res = await getSupplierInvoice(row.id);
    if (res.code !== 200) {
      ElMessage.error(res.msg);
      return;
    }
    const cur = res.data;
    supplierOptions.value = [...new Map([...supplierOptions.value, { id: cur.supplier_id, name: cur.supplier_name }].map(i => [i.id, i])).values()];
    form.value = {
      id: cur.id,
      version: cur.version,
      supplier_id: cur.supplier_id,
      operating_entity_id: cur.operating_entity_id || '',
      operating_entity_name: cur.operating_entity_name || cur.operating_entity_short_name || '',
      invoice_number: cur.invoice_number,
      invoice_date: dateInput(cur.invoice_date),
      tax_rate: cur.tax_rate,
      amount_excluding_tax: cur.amount_excluding_tax,
      tax_amount: cur.tax_amount,
      annex: [...(cur.annex || [])],
      related_codes: [...(cur.related_codes || [])],
      remark: cur.remark || '',
    };
  } else {
    form.value = emptyForm();
  }
  saveKey = operationKey('supplier-invoice');
  editVisible.value = true;
  void loadSuppliers();
}

async function save() {
  if (saving.value || uploading.value) return;
  const ok = await formRef.value?.validate().catch(() => false);
  if (!ok) return;
  saving.value = true;
  formError.value = '';
  try {
    const payload: SupplierInvoiceSaveRequest = {
      supplier_id: form.value.supplier_id,
      ...(form.value.operating_entity_id ? { operating_entity_id: form.value.operating_entity_id } : {}),
      invoice_number: form.value.invoice_number.trim(),
      invoice_date: dayStart(form.value.invoice_date),
      tax_rate: form.value.tax_rate,
      amount_excluding_tax: form.value.amount_excluding_tax,
      tax_amount: form.value.tax_amount,
      total_amount: totalAmount.value,
      annex: [...form.value.annex],
      related_codes: [...(form.value.related_codes || [])],
      remark: form.value.remark.trim(),
      ...(form.value.id ? { id: form.value.id, version: form.value.version } : { idempotency_key: saveKey }),
    };
    const res = await saveSupplierInvoice(payload);
    if (res.code !== 200) {
      formError.value = res.msg;
      return;
    }
    ElMessage.success('保存成功');
    editVisible.value = false;
    await load();
  } finally {
    saving.value = false;
  }
}

const detailVisible = ref(false);
const detail = ref<SupplierInvoice>();
async function openDetail(row: SupplierInvoice) {
  const res = await getSupplierInvoice(row.id);
  if (res.code === 200) {
    detail.value = res.data;
    detailVisible.value = true;
  } else {
    ElMessage.error(res.msg);
  }
}

const voidVisible = ref(false);
const voidTarget = ref<SupplierInvoice>();
const voidReason = ref('');
const voiding = ref(false);
let voidKey = '';
function openVoid(row: SupplierInvoice) {
  voidTarget.value = row;
  voidReason.value = '';
  voidKey = operationKey('supplier-invoice-void');
  voidVisible.value = true;
}
async function confirmVoid() {
  if (!voidTarget.value || voiding.value) return;
  if (!voidReason.value.trim()) {
    ElMessage.warning('请填写作废原因');
    return;
  }
  voiding.value = true;
  try {
    const res = await voidSupplierInvoice({
      id: voidTarget.value.id,
      version: voidTarget.value.version,
      reason: voidReason.value.trim(),
      idempotency_key: voidKey,
    });
    if (res.code !== 200) {
      ElMessage.error(res.msg);
      return;
    }
    ElMessage.success('已作废');
    voidVisible.value = false;
    await load();
  } finally {
    voiding.value = false;
  }
}

onMounted(() => {
  if (!can('list')) return;
  void loadSuppliers();
  void load();
});
</script>

<template>
  <div>
    <el-result v-if="!can('list')" icon="warning" title="暂无查看权限" sub-title="请联系管理员开通进项发票记录权限" />
    <template v-else>
    <el-card shadow="never" class="mb-3">
      <el-form inline @submit.prevent="search">
        <el-form-item label="供应商">
          <el-select v-model="query.supplier_id" clearable filterable remote :remote-method="loadSuppliers" :loading="suppliersLoading" placeholder="全部供应商" style="width: 220px">
            <el-option v-for="s in supplierOptions" :key="s.id" :label="s.name" :value="s.id" />
          </el-select>
        </el-form-item>
        <el-form-item label="我方主体">
          <OperatingEntitySelect v-model="query.operating_entity_id" status="all" placeholder="全部经营主体" width="180px" />
        </el-form-item>
        <el-form-item label="关键词">
          <el-input v-model="query.keyword" clearable placeholder="发票号码/供应商名称" style="width: 200px" />
        </el-form-item>
        <el-form-item label="状态">
          <el-select v-model="query.status" clearable placeholder="全部" style="width: 120px">
            <el-option value="active" label="有效" />
            <el-option value="voided" label="已作废" />
          </el-select>
        </el-form-item>
        <el-form-item label="开票日期">
          <el-date-picker v-model="dates" type="daterange" value-format="YYYY-MM-DD" start-placeholder="开始日期" end-placeholder="结束日期" />
        </el-form-item>
        <el-form-item>
          <el-button type="primary" @click="search">查询</el-button>
          <el-button @click="reset">重置</el-button>
          <el-button v-if="can('add')" type="success" plain @click="openEdit()">登记进项发票</el-button>
        </el-form-item>
      </el-form>
    </el-card>

    <el-card shadow="never">
      <div class="ledger-summary-strip mb-3">
        <span>记录数：<b class="zs-num">{{ summary.count }}</b> 条</span>
        <span>有效未税金额：<b class="zs-num">¥ {{ money(summary.amount_excluding_tax) }}</b></span>
        <span>有效税额：<b class="zs-num">¥ {{ money(summary.tax_amount) }}</b></span>
        <span>有效价税合计：<b class="zs-num text-blue-600">¥ {{ money(summary.total_amount) }}</b></span>
        <span>已作废金额：<b class="zs-num text-gray-500">¥ {{ money(summary.voided_amount) }}</b></span>
      </div>
      <el-alert v-if="pageError" :title="pageError" type="error" :closable="false" class="mb-3" />
      <el-table v-loading="loading" :data="rows" border stripe row-key="id">
        <el-table-column prop="supplier_name" label="供应商" min-width="170" show-overflow-tooltip />
        <el-table-column label="我方交易主体" min-width="145" show-overflow-tooltip>
          <template #default="{ row }">{{ row.operating_entity_short_name || row.operating_entity_name || '—' }}</template>
        </el-table-column>
        <el-table-column prop="invoice_number" label="发票号码" min-width="180" show-overflow-tooltip />
        <el-table-column label="开票日期" width="115"><template #default="{ row }"><span class="zs-num">{{ dateText(row.invoice_date) }}</span></template></el-table-column>
        <el-table-column label="税率" width="80" align="right"><template #default="{ row }"><span class="zs-num">{{ row.tax_rate }}%</span></template></el-table-column>
        <el-table-column label="未税金额" width="135" align="right"><template #default="{ row }"><span class="zs-num">¥ {{ money(row.amount_excluding_tax) }}</span></template></el-table-column>
        <el-table-column label="税额" width="120" align="right"><template #default="{ row }"><span class="zs-num">¥ {{ money(row.tax_amount) }}</span></template></el-table-column>
        <el-table-column label="价税合计" width="140" align="right"><template #default="{ row }"><b class="zs-num">¥ {{ money(row.total_amount) }}</b></template></el-table-column>
        <el-table-column label="状态" width="90" align="center">
          <template #default="{ row }"><el-tag :type="row.status === 'voided' ? 'info' : 'success'">{{ row.status === 'voided' ? '已作废' : '有效' }}</el-tag></template>
        </el-table-column>
        <el-table-column label="关联单号" min-width="140" show-overflow-tooltip>
          <template #default="{ row }">{{ (row.related_codes || []).join('、') || '—' }}</template>
        </el-table-column>
        <el-table-column prop="remark" label="备注" min-width="130" show-overflow-tooltip />
        <el-table-column label="操作" width="180" fixed="right">
          <template #default="{ row }">
            <el-button link type="primary" @click="openDetail(row)">详情</el-button>
            <el-button v-if="can('edit') && row.status === 'active'" link type="primary" @click="openEdit(row)">编辑</el-button>
            <el-button v-if="can('void') && row.status === 'active'" link type="danger" @click="openVoid(row)">作废</el-button>
          </template>
        </el-table-column>
      </el-table>
      <Pagination
        v-model:page="query.page"
        v-model:size="query.size"
        :total="total"
        :page-sizes="[10, 20, 50]"
        :disabled="loading"
        @current-change="load"
        @size-change="search"
      />
    </el-card>
    </template>

    <el-dialog v-model="editVisible" :title="`${form.id ? '编辑' : '登记'}进项发票`" width="740px" destroy-on-close :close-on-click-modal="false">
      <el-form ref="formRef" :model="form" :rules="rules" label-width="110px" :disabled="saving">
        <el-form-item label="供应商" prop="supplier_id">
          <el-select v-model="form.supplier_id" :disabled="!!form.id" filterable remote :remote-method="loadSuppliers" :loading="suppliersLoading" placeholder="输入名称选择供应商" style="width: 100%" @change="handleFormSupplierChange">
            <el-option v-for="s in supplierOptions" :key="s.id" :label="s.name" :value="s.id" />
          </el-select>
        </el-form-item>
        <el-form-item label="我方交易主体">
          <OperatingEntitySelect v-model="form.operating_entity_id" :auto-select-default="!form.id" :fallback-name="form.operating_entity_name" placeholder="选供应商后自动带出，可按需改选" />
        </el-form-item>
        <el-form-item label="发票号码" prop="invoice_number"><el-input v-model="form.invoice_number" maxlength="100" /></el-form-item>
        <el-form-item label="开票日期" prop="invoice_date"><el-date-picker v-model="form.invoice_date" value-format="YYYY-MM-DD" type="date" /></el-form-item>
        <el-form-item label="未税金额" prop="amount_excluding_tax"><el-input-number v-model="form.amount_excluding_tax" :min="0" :max="9999999999.99" :precision="2" :controls="false" /><span class="ml-2">元</span></el-form-item>
        <el-form-item label="税率"><el-input-number v-model="form.tax_rate" :min="0" :max="100" :precision="2" :controls="false" /><span class="ml-2">%</span></el-form-item>
        <el-form-item label="税额" required><el-input-number v-model="form.tax_amount" :min="0" :max="9999999999.99" :precision="2" :controls="false" /><el-button link type="primary" class="ml-2" @click="calculateTax">按税率试算</el-button></el-form-item>
        <el-form-item label="价税合计"><el-text>¥ {{ money(totalAmount) }}</el-text></el-form-item>
        <el-form-item label="关联入库单号"><el-select v-model="form.related_codes" multiple filterable allow-create default-first-option placeholder="可选，输入单号后回车（仅备注并自动锁定对应单据）" style="width: 100%" /></el-form-item>
        <el-form-item label="备注"><el-input v-model="form.remark" type="textarea" :rows="2" maxlength="500" show-word-limit /></el-form-item>
        <el-form-item label="发票附件"><DocumentAttachments v-model="form.annex" scope="supplier_invoice" editable :disabled="saving" @uploading="uploading = $event" /></el-form-item>
      </el-form>
      <el-alert v-if="formError" :title="formError" type="error" :closable="false" />
      <template #footer>
        <el-button :disabled="saving || uploading" @click="editVisible = false">取消</el-button>
        <el-button type="primary" :loading="saving" :disabled="uploading" @click="save">保存</el-button>
      </template>
    </el-dialog>

    <el-dialog v-model="detailVisible" title="进项发票凭证详情" width="840px" destroy-on-close>
      <template v-if="detail">
        <div class="zs-fv-sheet">
          <div class="zs-fv-strip">
            <div class="zs-fv-strip-left">
              <span class="zs-fv-chip">采购进项发票</span>
            </div>
            <span class="zs-num">开票日期：{{ dateText(detail.invoice_date) }}</span>
          </div>

          <div class="zs-fv-body">
            <div class="zs-fv-masthead">
              <div class="zs-fv-mast-left">
                <VoucherStamp
                  :label="detail.status === 'voided' ? '已作废' : '有效进项'"
                  :tone="detail.status === 'voided' ? 'voided' : 'verified'"
                />
              </div>
              <div class="zs-fv-mast-center">
                <h3 class="zs-fv-title">进项发票凭证</h3>
                <div class="zs-fv-subtitle">正时 WMS · 采购进项留档联</div>
              </div>
              <div class="zs-fv-mast-right">
                <div class="zs-fv-serial-label">发票号码</div>
                <div class="zs-fv-serial-code">{{ detail.invoice_number }}</div>
              </div>
            </div>

            <div class="zs-fv-frame">
              <div class="zs-fv-amount-band">
                <div class="zs-fv-amount-cell">
                  <span class="zs-fv-label">未税金额</span>
                  <span class="zs-fv-amount-num">¥ {{ money(detail.amount_excluding_tax) }}</span>
                </div>
                <div class="zs-fv-amount-cell">
                  <span class="zs-fv-label">税率 / 税额</span>
                  <span class="zs-fv-amount-num">{{ detail.tax_rate }}% · ¥ {{ money(detail.tax_amount) }}</span>
                </div>
                <div class="zs-fv-amount-cell">
                  <span class="zs-fv-label">价税合计</span>
                  <span class="zs-fv-amount-num zs-fv-amount-total">¥ {{ money(detail.total_amount) }}</span>
                </div>
              </div>

              <div class="zs-fv-grid">
                <div class="zs-fv-cell">
                  <span class="zs-fv-label">供 应 商：</span>
                  <span class="zs-fv-val zs-fv-val-strong">{{ detail.supplier_name }}</span>
                </div>
                <div class="zs-fv-cell">
                  <span class="zs-fv-label">我方主体：</span>
                  <span class="zs-fv-val">{{ detail.operating_entity_name || detail.operating_entity_short_name || '—' }}</span>
                </div>
                <div class="zs-fv-cell zs-fv-cell-full">
                  <span class="zs-fv-label">关联入库单：</span>
                  <div v-if="(detail.related_codes || []).length > 0" class="zs-fv-codes">
                    <span v-for="code in detail.related_codes" :key="code" class="zs-fv-code-pill">{{ code }}</span>
                  </div>
                  <span v-else class="zs-fv-val">—</span>
                </div>
                <div class="zs-fv-cell zs-fv-cell-full">
                  <span class="zs-fv-label">备 注：</span>
                  <span class="zs-fv-val">{{ detail.remark || '—' }}</span>
                </div>
              </div>
            </div>
          </div>
        </div>

        <div class="zs-fv-section">
          <div class="zs-fv-section-title">发票附件</div>
          <div class="zs-fv-annex-box">
            <DocumentAttachments :model-value="detail.annex || []" />
          </div>
        </div>

        <div class="zs-fv-section">
          <div class="zs-fv-section-title">操作记录</div>
          <el-table :data="detail.history || []" size="small" border empty-text="暂无操作记录">
            <el-table-column label="时间" width="175"><template #default="{ row }"><span class="zs-num">{{ dateText(row.time, true) }}</span></template></el-table-column>
            <el-table-column label="操作" width="100"><template #default="{ row }">{{ historyLabel(row.action) }}</template></el-table-column>
            <el-table-column prop="operator_name" label="操作人" width="100" />
            <el-table-column prop="remark" label="说明" min-width="180" />
          </el-table>
        </div>
      </template>
    </el-dialog>

    <el-dialog v-model="voidVisible" title="作废进项发票" width="460px" destroy-on-close>
      <el-form label-width="90px">
        <el-form-item label="发票号码">{{ voidTarget?.invoice_number }}</el-form-item>
        <el-form-item label="作废原因" required><el-input v-model="voidReason" type="textarea" :rows="3" maxlength="500" /></el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="voidVisible = false">取消</el-button>
        <el-button type="danger" :loading="voiding" @click="confirmVoid">确认作废</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.ledger-summary-strip {
  display: flex;
  flex-wrap: wrap;
  gap: 10px 24px;
  align-items: center;
  padding: 11px 16px;
  font-size: 13.5px;
  color: var(--zs-ink-secondary);
  background-color: var(--zs-surface-subtle);
  border: 1px solid var(--zs-border);
  border-left: 3px solid var(--zs-brand);
  border-radius: var(--zs-radius-sm);

  b {
    color: var(--zs-ink);
  }
}

.ledger-pager {
  display: flex;
  justify-content: flex-end;
}
</style>
