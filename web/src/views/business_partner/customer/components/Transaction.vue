<script setup lang="ts">
import {computed, onBeforeUnmount, onMounted, reactive, ref, watch} from "vue";
import {
  CustomerTransaction,
  CustomerTransactionAddRequest,
  CustomerTransactionPageRequest
} from "@/api/customer/types.ts";
import {reqAddCustomerTransaction, reqCustomerTransactions} from "@/api/customer";
import {ElMessage, FormRules} from "element-plus";
import {DateFormat, parseBeijingDateStartUnix} from "@/utils/time.ts";
import {CustomerTransactionTypeLabels, CustomerTransactionTypes, CustomerTransactionSourceLabels, CustomerTransactionStatusLabels} from "@/enums/customer.ts";
import DocumentAttachments from '@/views/finance/components/DocumentAttachments.vue';
import dayjs from "dayjs";

defineOptions({
  name: 'Transaction'
})

const props = defineProps(['customer'])
const emit = defineEmits(['success'])

const form = ref<CustomerTransactionPageRequest>({
  page: 1,
  size: 20,
  customer_id: props.customer.id,
})
const loading = ref<boolean>(false)
const visible = ref<boolean>(false)
const submitting = ref(false)
const uploading = ref(false)
const recordError = ref('')
const pendingRecord = ref<CustomerTransactionAddRequest>()
let recordWasUncertain = false
let loadGeneration = 0
let disposed = false

//交易流水
const list = ref<CustomerTransaction[]>([])
//交易金额
const total = ref<number>(0)

//获取交易流水
const getTransactions = async () => {
  const generation = ++loadGeneration
  loading.value = true
  list.value = []
  try {
  const res = await reqCustomerTransactions({...form.value})
  if (generation !== loadGeneration) return
  if (res.code !== 200) throw new Error(res.msg)
    list.value = res.data.list
    total.value = res.data.total
  } catch (error) {
    if (generation !== loadGeneration) return
    list.value = []
    total.value = 0
    ElMessage.error(error instanceof Error ? error.message : '交易流水加载失败，请重试')
  } finally { if (generation === loadGeneration) loading.value = false }
}

const handleSizeChange = () => {
  getTransactions()
}
const handleCurrentChange = () => {
  getTransactions()
}

//交易类型样式
const transactionType = (type: string): 'primary' | 'success' | 'danger' | 'info' => {
  switch (type) {
    case 'outbound_ar':
    case 'opening_ar':
    case 'manual_adjustment':
      return 'primary'
    case 'payment':
      return 'success'
    case 'return_credit':
    case 'ar_adjustment':
      return 'danger'
    default:
      return 'info'
  }
}

const transactionLabel = (row: CustomerTransaction) => {
  return row.type || CustomerTransactionTypeLabels[row.transaction_type] || row.transaction_type
}
const transactionAnnex = (value: string) => (value || '').split(',').map(item => item.trim()).filter(Boolean);

const createIdempotencyKey = () => {
  const uuid = globalThis.crypto?.randomUUID?.() || `${Date.now()}-${Math.random().toString(16).slice(2)}`
  return `manual:${props.customer.id}:${uuid}`
}

//添加回款记录
const handleRecord = () => {
  if (submitting.value || uploading.value) return
  if (!pendingRecord.value) {
    recordError.value = ''
    recordForm.value = { customer_id: props.customer.id, time: 0, transaction_type: 'payment', direction: 'receivable_decrease', idempotency_key: createIdempotencyKey(), amount: 0, remark: '', annex: [] }
  }
  visible.value = true
}

//添加交易记录表单
const recordForm = ref<CustomerTransactionAddRequest>({
  customer_id: props.customer.id,
  time: 0,
  transaction_type: 'payment',
  direction: 'receivable_decrease',
  idempotency_key: '',
  amount: 0,
  remark: '',
  annex: [],
})
const recordFormRef = ref()

const recordTimeYmd = computed<string>({
  get: () => (recordForm.value.time > 0 ? DateFormat(recordForm.value.time) : ''),
  set: (ymd: string) => {
    recordForm.value.time = ymd ? parseBeijingDateStartUnix(ymd) : 0
  },
})

//图片域名
const oss_domain = ref<string>(import.meta.env.VITE_OSS_DOMAIN)

//添加交易记录参数校验规则
const rules = reactive<FormRules>({
  time: [
    {required: true, message: '必填', trigger: ['blur', 'change']},
    {type: "number", min: 1, message: '请选择交易时间', trigger: ['blur', 'change']},
    {
      validator: (_rule, value, callback) => {
        if (Number(value) > dayjs().unix()) {
          callback(new Error('交易时间不能超过当前时间'))
          return
        }
        callback()
      },
      trigger: ['blur', 'change']
    },
  ],
  transaction_type: [
    {required: true, message: '必填', trigger: ['blur', 'change']},
    {type: 'enum', enum: CustomerTransactionTypes.map(one => one.value), message: '请选择指定的交易类型', trigger: ['blur', 'change']},
  ],
  amount: [
    {required: true, message: '必填', trigger: ['blur', 'change']},
    {type: "number", min: 0.001, message: '请填写交易金额', trigger: ['blur', 'change']},
  ],
  remark: [
    {required: true, message: '必填', trigger: ['blur', 'change']},
  ]
})

//更换附件
const handleSelect = (image: string) => {
  if (submitting.value || pendingRecord.value) return
  if(!recordForm.value.annex.includes(image)) {
    recordForm.value.annex.push(image)
  }
}
//删除附件
const handleRemove = (image: string) => {
  if (submitting.value || pendingRecord.value) return
  recordForm.value.annex = recordForm.value.annex.filter(item => item !== image)
}

//添加交易记录
const handleAdd = async () => {
  if (disposed || submitting.value || uploading.value) return
  submitting.value = true
  recordError.value = ''
  try {
  if (!pendingRecord.value) {
  if (!(await recordFormRef.value?.validate().catch(() => false)) || disposed) return
  if (!recordForm.value.idempotency_key) {
    recordForm.value.idempotency_key = createIdempotencyKey()
  }
  const option = CustomerTransactionTypes.find(one => one.value === recordForm.value.transaction_type)
  recordForm.value.direction = option?.direction || 'receivable_decrease'
  pendingRecord.value = {...recordForm.value, annex: [...recordForm.value.annex]}
  }
  const res = await reqAddCustomerTransaction(pendingRecord.value)
  if (disposed) return
  if (res.code !== 200) throw Object.assign(new Error(res.msg), {status: res.code})
    pendingRecord.value = undefined
    recordWasUncertain = false
    ElMessage.success(res.msg)
    visible.value = false
    await getTransactions()
    emit('success')
  } catch (error) {
    if (disposed) return
    const candidate = error as {status?: number; response?: {status?: number; data?: {msg?: string}}; message?: string}
    const status = candidate.response?.status ?? candidate.status
    recordWasUncertain ||= !status || status >= 500
    if (!recordWasUncertain) pendingRecord.value = undefined
    recordError.value = `${candidate.response?.data?.msg || candidate.message || '请求失败'}。${pendingRecord.value ? '尚未确认结果，已保留本次提交，请点击“重试确认”。' : '请按提示修正后提交。'}`
  } finally { if (!disposed) submitting.value = false }
}

onMounted(() => {
  getTransactions()
})
watch(() => props.customer.id, customerID => {
  pendingRecord.value = undefined
  recordWasUncertain = false
  recordError.value = ''
  visible.value = false
  form.value.customer_id = customerID
  form.value.page = 1
  void getTransactions()
})
onBeforeUnmount(() => { disposed = true; ++loadGeneration })

</script>

<template>
  <div class="customer-tx">
    <div class="tx-summary-bar">
      <div class="tx-summary-metrics">
        <div class="tx-metric-item">
          <span class="tx-metric-label">客户名称</span>
          <strong class="tx-metric-name">{{ props.customer.name }}</strong>
        </div>
        <div class="tx-metric-item">
          <span class="tx-metric-label">当前应收余额</span>
          <MoneyText :value="props.customer.receivable_balance" :precision="4" tone="danger" bold class="tx-metric-num" />
        </div>
        <div class="tx-metric-item">
          <span class="tx-metric-label">贷项余额</span>
          <MoneyText
            :value="props.customer.credit_balance"
            :precision="4"
            :tone="Number(props.customer.credit_balance ?? 0) > 0 ? 'success' : 'muted'"
            bold
            class="tx-metric-num"
          />
        </div>
      </div>
      <div class="tx-summary-actions">
        <el-button type="primary" icon="CirclePlus" :disabled="loading" @click="handleRecord">
          新增交易记录
        </el-button>
        <el-button plain icon="Refresh" :loading="loading" @click="getTransactions">
          刷新
        </el-button>
      </div>
    </div>

    <el-table v-loading="loading" :data="list" border stripe class="tx-table">
      <template #empty>
        <el-empty description="暂无往来交易流水" :image-size="68" />
      </template>
      <el-table-column label="#" type="index" width="56" align="center" />
      <el-table-column label="交易类型" width="130" align="center">
        <template #default="{ row }">
          <el-tag :type="transactionType(row.transaction_type)" size="small">
            {{ transactionLabel(row) }}
          </el-tag>
        </template>
      </el-table-column>
      <el-table-column label="来源 / 单号" min-width="175" show-overflow-tooltip>
        <template #default="{ row }">
          <div class="source-title">{{ CustomerTransactionSourceLabels[row.source_type] || "其他来源" }}</div>
          <div v-if="row.source_code" class="source-code zs-num">{{ row.source_code }}</div>
        </template>
      </el-table-column>
      <el-table-column label="状态" width="90" align="center">
        <template #default="{ row }">
          {{ CustomerTransactionStatusLabels[row.status] || "—" }}
        </template>
      </el-table-column>
      <el-table-column label="交易日期" width="118" align="center">
        <template #default="{ row }">
          <span class="zs-num">{{ DateFormat(row.time) }}</span>
        </template>
      </el-table-column>
      <el-table-column label="交易金额" width="150" align="right">
        <template #default="{ row }">
          <MoneyText
            :value="row.amount"
            :precision="4"
            :tone="row.transaction_type === 'payment' ? 'success' : 'default'"
            bold
          />
        </template>
      </el-table-column>
      <el-table-column label="备注" prop="remark" min-width="150" show-overflow-tooltip>
        <template #default="{ row }">{{ row.remark || "—" }}</template>
      </el-table-column>
      <el-table-column label="附件" width="150" align="center">
        <template #default="{ row }">
          <DocumentAttachments
            v-if="row.source_type === 'customer_acceptance'"
            :model-value="transactionAnnex(row.annex)"
          />
          <div v-else-if="transactionAnnex(row.annex).length > 0" class="annex-list">
            <el-image
              v-for="($annex, $idx) in transactionAnnex(row.annex)"
              :key="$idx"
              class="annex-thumb"
              fit="cover"
              :src="`${oss_domain}${$annex}_148x148`"
              :infinite="false"
              :hide-on-click-modal="true"
              :preview-teleported="true"
              :preview-src-list="transactionAnnex(row.annex).map((one: string) => oss_domain + one + '_1024x1024')"
            />
          </div>
          <span v-else class="text-gray-500">—</span>
        </template>
      </el-table-column>
    </el-table>

    <Pagination
      v-model:page="form.page"
      v-model:size="form.size"
      :total="total"
      :page-sizes="[20, 30, 50]"
      :disabled="loading"
      @size-change="handleSizeChange"
      @current-change="handleCurrentChange"
    />

    <el-dialog
      v-model.trim="visible"
      title="新增交易记录"
      draggable
      append-to-body
      width="680px"
      :close-on-click-modal="false"
      :close-on-press-escape="!submitting && !uploading && !pendingRecord"
      :show-close="!submitting && !uploading && !pendingRecord"
    >
      <el-form
        ref="recordFormRef"
        label-width="92px"
        :model="recordForm"
        :rules="rules"
        :disabled="submitting || !!pendingRecord"
      >
        <el-form-item label="客户">
          <strong>{{ props.customer.name }}</strong>
        </el-form-item>
        <el-form-item label="交易日期" prop="time">
          <el-date-picker
            v-model="recordTimeYmd"
            type="date"
            placeholder="请选择交易日期"
            value-format="YYYY-MM-DD"
            style="width: 100%"
          />
        </el-form-item>
        <el-form-item label="交易类型" prop="transaction_type">
          <el-radio-group v-model.trim="recordForm.transaction_type">
            <el-radio-button
              v-for="($type, $idx) in CustomerTransactionTypes"
              :key="$idx"
              :label="$type.value"
            >
              {{ $type.label }}
            </el-radio-button>
          </el-radio-group>
        </el-form-item>
        <el-form-item label="交易金额" prop="amount">
          <el-input v-model.number="recordForm.amount" placeholder="请填写交易金额" clearable />
        </el-form-item>
        <el-form-item label="备注" prop="remark">
          <el-input v-model.trim="recordForm.remark" type="textarea" :rows="2" placeholder="请填写收款方式或调账说明" clearable />
        </el-form-item>
        <el-form-item label="附件凭证">
          <ImageUpload
            :multiple="true"
            :limit="10"
            :urls="recordForm.annex"
            :disabled="submitting || !!pendingRecord"
            @select="handleSelect"
            @remove="handleRemove"
            @uploading="uploading = $event"
          />
        </el-form-item>
        <el-form-item v-if="recordForm.annex.length > 0">
          <div class="uploaded-preview">
            <div v-for="($image, $index) in recordForm.annex" :key="$index" class="preview-item">
              <el-image
                class="preview-img"
                fit="cover"
                :src="`${oss_domain}${$image}_148x148`"
                :infinite="true"
                :preview-teleported="true"
                :preview-src-list="[`${oss_domain}${$image}`]"
              />
              <el-button
                class="preview-remove"
                type="danger"
                icon="Delete"
                circle
                size="small"
                :disabled="submitting || !!pendingRecord"
                @click="handleRemove($image)"
              />
            </div>
          </div>
        </el-form-item>
      </el-form>
      <el-alert v-if="recordError" :title="recordError" type="error" :closable="false" show-icon />
      <template #footer>
        <el-button :disabled="submitting || uploading || !!pendingRecord" @click="visible = false">
          取消
        </el-button>
        <el-button type="primary" :loading="submitting" :disabled="uploading" @click="handleAdd">
          {{ pendingRecord ? "重试确认" : "确认记账" }}
        </el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.customer-tx {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.tx-summary-bar {
  display: flex;
  flex-wrap: wrap;
  gap: 12px 16px;
  align-items: center;
  justify-content: space-between;
  padding: 12px 16px;
  background-color: var(--zs-surface-subtle);
  border: 1px solid var(--zs-border);
  border-left: 3px solid var(--zs-brand);
  border-radius: var(--zs-radius-sm);
}

.tx-summary-metrics {
  display: flex;
  flex-wrap: wrap;
  gap: 12px 28px;
  align-items: center;
}

.tx-metric-item {
  display: flex;
  flex-direction: column;
  gap: 3px;
}

.tx-metric-label {
  font-size: 12px;
  color: var(--zs-ink-muted);
}

.tx-metric-name {
  font-size: 15px;
  color: var(--zs-ink);
}

.tx-metric-num {
  font-size: 17px;
}

.tx-summary-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
}

.tx-table {
  width: 100%;
}

.source-title {
  color: var(--zs-ink);
}

.source-code {
  font-size: 12px;
  color: var(--zs-ink-muted);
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
  border: 1px solid var(--zs-border);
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
  border: 1px solid var(--zs-border);
  border-radius: 4px;
}

.preview-remove {
  position: absolute;
  top: 4px;
  right: 4px;
}
</style>
