<script setup lang="ts">
import { onMounted, ref } from 'vue';
import { ElMessage } from 'element-plus';
import { useAuthStore } from '@/store/modules/auth';
import { getInvoiceReconciliation, saveInvoiceOpening } from '@/api/finance_invoice';
import { reqSetCustomerReconciledDate } from '@/api/customer';
import { reqSetSupplierReconciledDate } from '@/api/supplier';
import type { InvoiceReconciliationData, InvoiceReconciliationPartner } from '@/api/finance_invoice/types';
import { normalizePartnerTaxMode, partnerTaxModeShortLabel, partnerTaxModeTagType } from '@/enums/tax.ts';
import { dateInput } from '../components/document-utils';

defineOptions({ name: 'InvoiceReconciliation' });

const auth = useAuthStore();
const can = (action: string) =>
  (auth.authButtonListGet || []).some(item => item.perms === `finance:reconciliation:${action}`);

const side = ref<'supplier' | 'customer'>('supplier');
const operatingEntityId = ref('');
const keyword = ref('');
const dates = ref<string[]>([]);
const onlyNonzero = ref(false);
const loading = ref(false);
const data = ref<InvoiceReconciliationData>({
  side: 'supplier',
  summary: {
    partner_count: 0,
    total_opening_balance: 0,
    total_business_amount: 0,
    total_invoice_amount: 0,
    total_closing_gap: 0,
    total_unpriced_count: 0,
  },
  list: [],
});

const money = (v?: number) => (v ?? 0).toLocaleString('zh-CN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const dateText = (v?: number) => (v ? dateInput(v) : '—');
const gapLabel = () => (side.value === 'supplier' ? '未收票差额' : '待开票差额');
const bizLabel = () => (side.value === 'supplier' ? '采购/外协含税实收' : '已签收含税出库(扣退货)');
const invLabel = () => (side.value === 'supplier' ? '有效进项发票' : '有效销项发票');

async function load() {
  if (!can('list')) return;
  loading.value = true;
  try {
    const res = await getInvoiceReconciliation({
      side: side.value,
      ...(operatingEntityId.value ? { operating_entity_id: operatingEntityId.value } : {}),
      keyword: keyword.value.trim(),
      date_start: dates.value?.length === 2 ? dates.value[0] : undefined,
      date_end: dates.value?.length === 2 ? dates.value[1] : undefined,
      only_nonzero: onlyNonzero.value,
    });
    if (res.code !== 200) {
      ElMessage.error(res.msg);
      return;
    }
    data.value = res.data;
  } finally {
    loading.value = false;
  }
}

function switchSide() {
  keyword.value = '';
  dates.value = [];
  void load();
}

// 期初差额弹窗
const openingVisible = ref(false);
const openingSaving = ref(false);
const openingForm = ref({
  partner_id: '',
  partner_name: '',
  as_of_date: dateInput(Math.floor(Date.now() / 1000)),
  amount: 0,
  remark: '',
  version: 0,
});
function openOpeningDialog(row: InvoiceReconciliationPartner) {
  if (!can('opening')) return;
  openingForm.value = {
    partner_id: row.partner_id,
    partner_name: row.partner_name,
    as_of_date: row.opening_as_of_date ? dateInput(row.opening_as_of_date) : dateInput(Math.floor(Date.now() / 1000)),
    amount: row.opening_balance || 0,
    remark: '',
    version: row.opening_version || 0,
  };
  openingVisible.value = true;
}
async function submitOpening() {
  if (!openingForm.value.as_of_date) {
    ElMessage.warning('请选择截点日期');
    return;
  }
  openingSaving.value = true;
  try {
    const res = await saveInvoiceOpening({
      partner_type: side.value,
      partner_id: openingForm.value.partner_id,
      as_of_date: openingForm.value.as_of_date,
      amount: openingForm.value.amount,
      remark: openingForm.value.remark.trim(),
      version: openingForm.value.version || undefined,
    });
    if (res.code !== 200) {
      ElMessage.error(res.msg);
      return;
    }
    ElMessage.success('期初差额已保存');
    openingVisible.value = false;
    await load();
  } finally {
    openingSaving.value = false;
  }
}

// 对账关账日期弹窗
const lockDateVisible = ref(false);
const lockDateSaving = ref(false);
const lockDateForm = ref({ partner_id: '', partner_name: '', reconciled_until_date: '' });
function openLockDateDialog(row: InvoiceReconciliationPartner) {
  if (!can('opening')) return;
  lockDateForm.value = {
    partner_id: row.partner_id,
    partner_name: row.partner_name,
    reconciled_until_date: row.reconciled_until_date ? dateInput(row.reconciled_until_date) : '',
  };
  lockDateVisible.value = true;
}
async function submitLockDate() {
  lockDateSaving.value = true;
  try {
    const req = { id: lockDateForm.value.partner_id, reconciled_until_date: lockDateForm.value.reconciled_until_date || '' };
    const res = side.value === 'supplier' ? await reqSetSupplierReconciledDate(req) : await reqSetCustomerReconciledDate(req);
    if (res.code !== 200) {
      ElMessage.error(res.msg);
      return;
    }
    ElMessage.success('已对账截至日期已更新');
    lockDateVisible.value = false;
    await load();
  } finally {
    lockDateSaving.value = false;
  }
}

onMounted(() => {
  if (can('list')) void load();
});
</script>

<template>
  <div>
    <el-result v-if="!can('list')" icon="warning" title="暂无查看权限" sub-title="请联系管理员开通发票差额对账权限" />
    <template v-else>
    <el-card shadow="never" class="mb-3">
      <el-tabs v-model="side" @tab-change="switchSide">
        <el-tab-pane label="采购 / 进项发票（供应商）" name="supplier" />
        <el-tab-pane label="销售 / 销项发票（客户）" name="customer" />
      </el-tabs>
      <el-form inline @submit.prevent="load">
        <el-form-item label="伙伴名称/编号">
          <el-input v-model="keyword" clearable placeholder="输入名称或编号" style="width: 200px" />
        </el-form-item>
        <el-form-item label="我方主体">
          <OperatingEntitySelect v-model="operatingEntityId" status="all" placeholder="全部经营主体" width="180px" @change="load" />
        </el-form-item>
        <el-form-item label="期间范围">
          <el-date-picker v-model="dates" type="daterange" value-format="YYYY-MM-DD" start-placeholder="开始日期" end-placeholder="结束日期" />
        </el-form-item>
        <el-form-item>
          <el-checkbox v-model="onlyNonzero" @change="load">只看有差额或未定价</el-checkbox>
        </el-form-item>
        <el-form-item>
          <el-button type="primary" @click="load">查询</el-button>
        </el-form-item>
      </el-form>
    </el-card>

    <div class="recon-kpi-grid mb-3">
      <div class="recon-kpi-cell">
        <div class="recon-kpi-label">往来伙伴数</div>
        <div class="recon-kpi-value zs-num">
          {{ data.summary.partner_count }}<small>家</small>
        </div>
      </div>
      <div class="recon-kpi-cell">
        <div class="recon-kpi-label">期初差额合计</div>
        <div class="recon-kpi-value zs-num">¥ {{ money(data.summary.total_opening_balance) }}</div>
      </div>
      <div class="recon-kpi-cell recon-kpi-brand">
        <div class="recon-kpi-label">本期{{ bizLabel() }}</div>
        <div class="recon-kpi-value zs-num">¥ {{ money(data.summary.total_business_amount) }}</div>
      </div>
      <div class="recon-kpi-cell recon-kpi-success">
        <div class="recon-kpi-label">本期{{ invLabel() }}</div>
        <div class="recon-kpi-value zs-num">¥ {{ money(data.summary.total_invoice_amount) }}</div>
      </div>
      <div class="recon-kpi-cell recon-kpi-danger">
        <div class="recon-kpi-label">期末{{ gapLabel() }}</div>
        <div class="recon-kpi-value recon-kpi-value-danger zs-num">¥ {{ money(data.summary.total_closing_gap) }}</div>
      </div>
    </div>

    <el-card shadow="never">
      <el-alert
        v-if="data.summary.total_unpriced_count > 0"
        :title="`存在 ${data.summary.total_unpriced_count} 项未定价记录，补价后差额会自动更新，当前差额暂未完整。`"
        type="warning"
        show-icon
        :closable="false"
        class="mb-3"
      />
      <el-table v-loading="loading" :data="data.list" border stripe row-key="partner_id">
        <el-table-column type="expand">
          <template #default="{ row }">
            <div class="recon-monthly-panel">
              <div class="recon-monthly-head">按月时间轴（展开仅展示截点日期后的月份明细，差额实时累计）</div>
              <el-table :data="row.monthly || []" size="small" border empty-text="该范围内无发生额">
                <el-table-column prop="month" label="月份" width="110">
                  <template #default="scope"><span class="zs-num">{{ scope.row.month }}</span></template>
                </el-table-column>
                <el-table-column :label="bizLabel()" align="right">
                  <template #default="scope"><span class="zs-num">¥ {{ money(scope.row.business_amount) }}</span></template>
                </el-table-column>
                <el-table-column :label="invLabel()" align="right">
                  <template #default="scope"><span class="zs-num">¥ {{ money(scope.row.invoice_amount) }}</span></template>
                </el-table-column>
                <el-table-column label="当月变动" align="right">
                  <template #default="scope"><span class="zs-num">¥ {{ money(scope.row.delta_amount) }}</span></template>
                </el-table-column>
                <el-table-column :label="`期末累计${gapLabel()}`" align="right">
                  <template #default="scope"><b class="zs-num" :class="scope.row.cumulative_gap > 0 ? 'text-red-600' : 'text-green-600'">¥ {{ money(scope.row.cumulative_gap) }}</b></template>
                </el-table-column>
                <el-table-column label="未定价" width="90" align="center">
                  <template #default="scope">
                    <el-tag v-if="scope.row.unpriced_count > 0" type="warning" size="small">{{ scope.row.unpriced_count }}</el-tag>
                    <span v-else>—</span>
                  </template>
                </el-table-column>
              </el-table>
            </div>
          </template>
        </el-table-column>
        <el-table-column prop="partner_name" :label="side === 'supplier' ? '供应商' : '客户'" min-width="170" show-overflow-tooltip />
        <el-table-column label="我方交易主体" min-width="140" show-overflow-tooltip>
          <template #default="{ row }">{{ row.operating_entity_short_name || row.operating_entity_name || '—' }}</template>
        </el-table-column>
        <el-table-column label="默认计税" width="110" align="center">
          <template #default="{ row }">
            <el-tag
              :type="partnerTaxModeTagType(row.default_tax_mode)"
              :effect="normalizePartnerTaxMode(row.default_tax_mode) === 'tax_unset' ? 'dark' : 'light'"
              size="small"
            >
              {{ partnerTaxModeShortLabel(row.default_tax_mode) }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="期初截点" width="110" align="center"><template #default="{ row }"><span class="zs-num">{{ dateText(row.opening_as_of_date) }}</span></template></el-table-column>
        <el-table-column label="期初差额" width="130" align="right"><template #default="{ row }"><span class="zs-num">¥ {{ money(row.opening_balance) }}</span></template></el-table-column>
        <el-table-column label="本期业务额" width="135" align="right"><template #default="{ row }"><span class="zs-num">¥ {{ money(row.period_business_amount) }}</span></template></el-table-column>
        <el-table-column label="本期发票额" width="135" align="right"><template #default="{ row }"><span class="zs-num">¥ {{ money(row.period_invoice_amount) }}</span></template></el-table-column>
        <el-table-column :label="`期末${gapLabel()}`" width="145" align="right">
          <template #default="{ row }"><b class="zs-num" :class="row.closing_gap > 0 ? 'text-red-600' : row.closing_gap < 0 ? 'text-green-600' : ''">¥ {{ money(row.closing_gap) }}</b></template>
        </el-table-column>
        <el-table-column label="未定价" width="80" align="center">
          <template #default="{ row }">
            <el-tag v-if="row.unpriced_count > 0" type="warning" size="small">{{ row.unpriced_count }}</el-tag>
            <span v-else>—</span>
          </template>
        </el-table-column>
        <el-table-column label="对账锁至" width="110" align="center"><template #default="{ row }">{{ dateText(row.reconciled_until_date) }}</template></el-table-column>
        <el-table-column v-if="can('opening')" label="操作" width="190" fixed="right">
          <template #default="{ row }">
            <el-button link type="primary" @click="openOpeningDialog(row)">设置期初</el-button>
            <el-button link type="warning" @click="openLockDateDialog(row)">对账关账</el-button>
          </template>
        </el-table-column>
      </el-table>
    </el-card>
    </template>

    <el-dialog v-model="openingVisible" title="设置历史期初差额" width="480px" destroy-on-close>
      <el-alert title="仅统计严格晚于「截点日期」的单据与发票；正值表示欠票/待开票，负值表示提前收/预开票。" type="info" :closable="false" class="mb-3" />
      <el-form label-width="100px">
        <el-form-item label="往来单位">{{ openingForm.partner_name }}</el-form-item>
        <el-form-item label="截点日期" required><el-date-picker v-model="openingForm.as_of_date" value-format="YYYY-MM-DD" type="date" style="width: 100%" /></el-form-item>
        <el-form-item label="期初差额"><el-input-number v-model="openingForm.amount" :precision="2" :controls="false" style="width: 100%" /></el-form-item>
        <el-form-item label="备注"><el-input v-model="openingForm.remark" type="textarea" :rows="2" maxlength="500" /></el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="openingVisible = false">取消</el-button>
        <el-button type="primary" :loading="openingSaving" @click="submitOpening">保存</el-button>
      </template>
    </el-dialog>

    <el-dialog v-model="lockDateVisible" title="设置已对账截至日期" width="460px" destroy-on-close>
      <el-alert title="截至日期当日及之前的单据将自动冻结，禁止修正、核价或删除。清空表示取消关账锁。" type="warning" :closable="false" class="mb-3" />
      <el-form label-width="100px">
        <el-form-item label="往来单位">{{ lockDateForm.partner_name }}</el-form-item>
        <el-form-item label="截至日期"><el-date-picker v-model="lockDateForm.reconciled_until_date" value-format="YYYY-MM-DD" type="date" clearable style="width: 100%" /></el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="lockDateVisible = false">取消</el-button>
        <el-button type="primary" :loading="lockDateSaving" @click="submitLockDate">保存</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.recon-kpi-grid {
  display: grid;
  grid-template-columns: minmax(120px, 0.72fr) repeat(4, minmax(170px, 1fr));
  overflow: hidden;
  background-color: var(--zs-surface);
  border: 1px solid var(--zs-border);
  border-radius: var(--zs-radius-md);
  box-shadow: var(--zs-shadow-card);
}

.recon-kpi-cell {
  position: relative;
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: 14px 18px;
  border-right: 1px solid var(--zs-border);

  &:last-child {
    border-right: none;
  }

  &::before {
    position: absolute;
    top: 0;
    right: 0;
    left: 0;
    height: 3px;
    content: "";
    background-color: var(--zs-border-strong);
  }
}

.recon-kpi-brand::before {
  background-color: var(--zs-brand);
}

.recon-kpi-success::before {
  background-color: var(--zs-success);
}

.recon-kpi-danger {
  background-color: var(--zs-danger-soft);

  &::before {
    background-color: var(--zs-danger);
  }
}

.recon-kpi-label {
  font-size: 12px;
  font-weight: 500;
  color: var(--zs-ink-secondary);
}

.recon-kpi-value {
  font-size: 20px;
  font-weight: 700;
  line-height: 1.2;
  color: var(--zs-ink);
  white-space: nowrap;

  small {
    margin-left: 3px;
    font-family: var(--zs-font-sans);
    font-size: 12px;
    font-weight: 500;
    color: var(--zs-ink-muted);
  }
}

.recon-kpi-value-danger {
  color: var(--zs-danger);
}

.recon-monthly-panel {
  padding: 12px 16px;
  background-color: var(--zs-surface-subtle);
}

.recon-monthly-head {
  margin-bottom: 8px;
  font-size: 12px;
  font-weight: 600;
  color: var(--zs-ink-secondary);
}

@media (width <= 1120px) {
  .recon-kpi-grid {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }

  .recon-kpi-cell {
    border-bottom: 1px solid var(--zs-border);

    &:nth-child(2n) {
      border-right: none;
    }
  }
}
</style>
