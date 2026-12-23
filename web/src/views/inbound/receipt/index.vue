<script setup lang="ts">
import { computed, onMounted, ref } from "vue";
import { ElMessage } from "element-plus";
import NP from "number-precision";
import {
  InboundFilterTypes,
  InboundLedgerStatusLabels,
  InboundPriceStatusOptions,
} from "@/enums/inbound.ts";
import { reqInboundReceipts } from "@/api/inbound";
import type {
  InboundReceipt,
  InboundReceiptsRequest,
} from "@/api/inbound/types.ts";
import { useAuthStore } from "@/store/modules/auth.ts";
import { DateFormat, TimeFormat } from "@/utils/time.ts";
import SupplierPageItem from "@/components/Supplier/SupplierPageItem.vue";
import CustomerPageItem from "@/components/Customer/CustomerPageItem.vue";
import DocumentLockDialog from "@/components/Finance/DocumentLockDialog.vue";
import QuickInbound from "./components/QuickInbound.vue";
import FastInbound from "./components/FastInbound.vue";
import FinanceApprove from "./components/FinanceApprove.vue";
import Revise from "./components/Revise.vue";
import Correct from "./components/Correct.vue";
import Remove from "./components/Remove.vue";
import Record from "./components/Record.vue";

defineOptions({ name: "InboundReceiptList" });

const ossDomain = import.meta.env.VITE_OSS_DOMAIN as string;
const authStore = useAuthStore();
const permSet = computed(() => new Set((authStore.authButtonListGet || []).map((b) => b.perms)));
const hasPerm = (perm: string) => permSet.value.has(perm);

// 价格与财务操作权限隔离（对齐出库：无价格权限的仓管人员完全不可见单价与金额）
const canViewPrice = computed(
  () =>
    hasPerm("inbound:price:view") ||
    hasPerm("inbound:receipt:finance_approve") ||
    hasPerm("inbound:receipt:revise") ||
    hasPerm("inbound:receipt:fast"),
);
const canAdd = computed(() => hasPerm("inbound:receipt:add"));
const canEdit = computed(() => hasPerm("inbound:receipt:edit") || hasPerm("inbound:receipt:add"));
const canFinanceApprove = computed(
  () => hasPerm("inbound:receipt:finance_approve") || hasPerm("inbound:receipt:revise"),
);
const canFastAdd = computed(
  () => hasPerm("inbound:receipt:fast") || hasPerm("inbound:receipt:finance_approve"),
);
const canReviseOrCorrect = computed(
  () => hasPerm("inbound:receipt:revise") || hasPerm("inbound:receipt:finance_approve"),
);
const canLock = computed(
  () => hasPerm("inbound:receipt:revise") || hasPerm("inbound:receipt:finance_approve"),
);
const canDelete = computed(() => hasPerm("inbound:receipt:delete"));
const canViewRecord = computed(() => hasPerm("inbound:receipt:record") || hasPerm("inbound:receipt:list"));

type TabKey = "pending_finance" | "approved" | "all";
const activeTab = ref<TabKey>("pending_finance");
const pendingFinanceCount = ref(0);
const dateRange = ref<[string, string] | null>(null);

const initQuery = (): InboundReceiptsRequest => ({
  page: 1,
  size: 20,
  code: "",
  type: "",
  finance_status:
    activeTab.value === "pending_finance"
      ? "pending_review"
      : activeTab.value === "approved"
        ? "approved"
        : "",
  pending_finance: activeTab.value === "pending_finance" ? 1 : 0,
  price_status: "",
  model: "",
  supplier_id: "",
  customer_id: "",
  start_time: 0,
  end_time: 0,
  include_auto_in: false,
});

const query = ref<InboundReceiptsRequest>(initQuery());
const loading = ref(false);
const total = ref(0);
const receipts = ref<InboundReceipt[]>([]);
const currentReceipt = ref<InboundReceipt | undefined>(undefined);

const syncDateRange = () => {
  if (dateRange.value && dateRange.value[0] && dateRange.value[1]) {
    query.value.start_time = Number(dateRange.value[0]);
    query.value.end_time = Number(dateRange.value[1]) + 86399;
  } else {
    query.value.start_time = 0;
    query.value.end_time = 0;
  }
};

const refreshPendingBadge = async () => {
  const res = await reqInboundReceipts({ page: 1, size: 5, pending_finance: 1 });
  if (res.code === 200) {
    pendingFinanceCount.value = res.data.total || 0;
  }
};

const getReceipts = async () => {
  loading.value = true;
  try {
    syncDateRange();
    query.value.finance_status =
      activeTab.value === "pending_finance"
        ? "pending_review"
        : activeTab.value === "approved"
          ? "approved"
          : "";
    query.value.pending_finance = activeTab.value === "pending_finance" ? 1 : 0;
    const res = await reqInboundReceipts(query.value);
    if (res.code === 200) {
      receipts.value = res.data.list || [];
      total.value = res.data.total || 0;
    } else {
      receipts.value = [];
      total.value = 0;
      ElMessage.error(res.msg || "查询入库单失败");
    }
  } finally {
    loading.value = false;
  }
};

const handleTabChange = async () => {
  query.value.page = 1;
  await getReceipts();
};

const handleSearch = async () => {
  query.value.page = 1;
  await getReceipts();
};

const reset = async () => {
  dateRange.value = null;
  query.value = initQuery();
  await getReceipts();
};

// 弹窗调度
type DialogAction = "" | "add" | "edit" | "fast" | "approve" | "revise" | "correct" | "remove" | "lock" | "record";
const visible = ref(false);
const title = ref("");
const action = ref<DialogAction>("");
const lockMode = ref<"lock" | "unlock">("lock");

const dialogWidth = computed(() => {
  switch (action.value) {
    case "approve":
      return "92%";
    case "add":
    case "edit":
    case "fast":
    case "correct":
    case "record":
      return "960px";
    case "revise":
      return "840px";
    case "remove":
      return "640px";
    default:
      return "560px";
  }
});

const openAdd = () => {
  currentReceipt.value = undefined;
  action.value = "add";
  title.value = "仓库一步入库（无价）";
  visible.value = true;
};

const openFast = () => {
  currentReceipt.value = undefined;
  action.value = "fast";
  title.value = "财务一步带价录单";
  visible.value = true;
};

const openEdit = (row: InboundReceipt) => {
  currentReceipt.value = row;
  action.value = "edit";
  title.value = `修改未核价入库单：${row.code}`;
  visible.value = true;
};

const openApprove = (row: InboundReceipt) => {
  currentReceipt.value = row;
  action.value = "approve";
  title.value = `财务核价入账：${row.code}`;
  visible.value = true;
};

const openRevise = (row: InboundReceipt) => {
  currentReceipt.value = row;
  action.value = "revise";
  title.value = `调价与计税修正：${row.code}`;
  visible.value = true;
};

const openCorrect = (row: InboundReceipt) => {
  currentReceipt.value = row;
  action.value = "correct";
  title.value = `原单修正：${row.code}`;
  visible.value = true;
};

const openRemove = (row: InboundReceipt) => {
  currentReceipt.value = row;
  action.value = "remove";
  title.value = `删除入库单预览：${row.code}`;
  visible.value = true;
};

const openLock = (row: InboundReceipt, mode: "lock" | "unlock") => {
  currentReceipt.value = row;
  lockMode.value = mode;
  action.value = "lock";
  title.value = mode === "lock" ? `锁定入库单：${row.code}` : `解锁入库单：${row.code}`;
  visible.value = true;
};

const openRecord = (row: InboundReceipt) => {
  currentReceipt.value = row;
  action.value = "record";
  title.value = `历史分批入库记录：${row.code}`;
  visible.value = true;
};

const handleSuccess = async () => {
  visible.value = false;
  await Promise.all([getReceipts(), refreshPendingBadge()]);
};

const lockFlagLabel = (f: string) => ({ reconciled: "已对账", invoiced: "已开票", paid: "已回款" }[f] || f);

const typeTagType = (t: string) => {
  switch (t) {
    case "采购入库":
      return "primary";
    case "外协入库":
      return "success";
    case "退货入库":
      return "danger";
    default:
      return "info";
  }
};

const isPendingFinance = (row: InboundReceipt) => row.finance_status === "pending_review";
const isLocked = (row: InboundReceipt) => Boolean(row.lock_flags && row.lock_flags.length > 0);
const isLegacyProduction = (row: InboundReceipt) => row.type === "生产入库";

onMounted(async () => {
  // 无财务权限的用户（仓管）与财务人员均默认进入待核价队列，清晰查看待处理单据
  await Promise.all([getReceipts(), refreshPendingBadge()]);
});
</script>

<template>
  <div class="inbound-page">
    <!-- 工作队列 Tabs -->
    <el-card shadow="never" class="mb-3">
      <div class="top-header">
        <el-tabs v-model="activeTab" class="queue-tabs" @tab-change="handleTabChange">
          <el-tab-pane name="pending_finance">
            <template #label>
              <span>待财务核价</span>
              <el-badge v-if="pendingFinanceCount > 0" :value="pendingFinanceCount" type="danger" class="ml-1" />
            </template>
          </el-tab-pane>
          <el-tab-pane label="已核验入账" name="approved" />
          <el-tab-pane label="全部单据" name="all" />
        </el-tabs>

        <div class="top-actions">
          <el-button v-if="canAdd" type="primary" icon="DocumentAdd" @click="openAdd">
            仓库一步入库
          </el-button>
          <el-button v-if="canFastAdd" type="success" plain icon="Promotion" @click="openFast">
            财务一步录单
          </el-button>
        </div>
      </div>

      <!-- 筛选表单 -->
      <el-form
        v-auth="'inbound:receipt:list'"
        inline
        size="default"
        class="filter-form"
        @submit.prevent="handleSearch"
      >
        <el-form-item label="入库类型">
          <el-radio-group v-model="query.type" @change="handleSearch">
            <el-radio-button value="" label="">全部</el-radio-button>
            <el-radio-button v-for="t in InboundFilterTypes" :key="t" :value="t" :label="t" />
          </el-radio-group>
        </el-form-item>
        <el-form-item label="入库单号">
          <el-input v-model.trim="query.code" clearable placeholder="单号关键字" style="width: 170px" />
        </el-form-item>
        <el-form-item label="物料型号">
          <el-input v-model.trim="query.model" clearable placeholder="型号关键字" style="width: 160px" />
        </el-form-item>
        <SupplierPageItem :form="query" />
        <CustomerPageItem :form="query" />
        <el-form-item label="入库日期">
          <el-date-picker
            v-model="dateRange"
            type="daterange"
            value-format="X"
            range-separator="至"
            start-placeholder="开始日期"
            end-placeholder="结束日期"
            style="width: 240px"
          />
        </el-form-item>
        <el-form-item v-if="canViewPrice && activeTab !== 'pending_finance'" label="定价状态">
          <el-select v-model="query.price_status" clearable style="width: 140px">
            <el-option v-for="opt in InboundPriceStatusOptions" :key="opt.value" :label="opt.label" :value="opt.value" />
          </el-select>
        </el-form-item>
        <el-form-item v-if="activeTab === 'all'">
          <el-checkbox v-model="query.include_auto_in" @change="handleSearch">含历史 AUTO_IN</el-checkbox>
        </el-form-item>
        <el-form-item>
          <el-button type="primary" plain native-type="submit" icon="Search">查询</el-button>
          <el-button plain icon="Refresh" @click="reset">重置</el-button>
        </el-form-item>
      </el-form>
    </el-card>

    <!-- 入库单主表 -->
    <el-card shadow="never">
      <el-table v-loading="loading" border stripe :data="receipts" row-key="id">
        <template #empty>
          <el-empty description="暂无符合条件的入库单" />
        </template>

        <el-table-column type="expand">
          <template #default="{ row }">
            <div class="expand-box">
              <el-alert
                v-if="row.reject_reason"
                type="error"
                :closable="false"
                show-icon
                class="mb-2"
                :title="`财务退回待修改原因：${row.reject_reason}`"
              />
              <div v-if="row.annex && row.annex.length > 0" class="expand-annex mb-3">
                <el-text size="small" type="info" class="mr-2">送货单/回单附件：</el-text>
                <el-image
                  v-for="(img, idx) in row.annex"
                  :key="img"
                  :src="img.endsWith('.svg') ? `${ossDomain}${img}` : `${ossDomain}${img}_148x148`"
                  :preview-src-list="row.annex.map((u: string) => `${ossDomain}${u}`)"
                  :initial-index="idx"
                  preview-teleported
                  fit="cover"
                  class="expand-thumb"
                />
              </div>

              <el-table :data="row.materials" size="small" border>
                <el-table-column label="序号" prop="index" width="60" align="center" />
                <el-table-column label="物料名称" prop="name" min-width="150" />
                <el-table-column label="型号" prop="model" min-width="130" />
                <el-table-column label="规格" prop="specification" min-width="110" />
                <el-table-column label="实收数量" width="120" align="center">
                  <template #default="{ row: m }">
                    <b>{{ m.quantity || m.actual_quantity || m.estimated_quantity }}</b> {{ m.unit }}
                  </template>
                </el-table-column>
                <el-table-column v-if="canViewPrice" label="单价" width="110" align="right">
                  <template #default="{ row: m }">
                    <span v-if="m.price > 0">￥{{ Number(m.price).toFixed(3) }}</span>
                    <el-tag v-else size="small" type="warning">未定价</el-tag>
                  </template>
                </el-table-column>
                <el-table-column v-if="canViewPrice" label="计税" width="80" align="center">
                  <template #default="{ row: m }">
                    <el-tag size="small" :type="m.tax_mode === 'tax_excluded' ? 'info' : 'primary'">
                      {{ m.tax_mode === "tax_excluded" ? "未税" : "含税" }}
                    </el-tag>
                  </template>
                </el-table-column>
                <el-table-column v-if="canViewPrice" label="小计金额" width="120" align="right">
                  <template #default="{ row: m }">
                    ￥{{ NP.times(Number(m.price || 0), Number(m.quantity || m.actual_quantity || m.estimated_quantity || 0)).toFixed(2) }}
                  </template>
                </el-table-column>
              </el-table>

              <div class="expand-meta">
                <span>录单人：{{ row.creator_name || "—" }}</span>
                <span>创建时间：{{ TimeFormat(row.created_at) }}</span>
                <span v-if="row.approved_by">核价人：{{ row.approved_by }}（{{ TimeFormat(row.approved_at) }}）</span>
                <span v-if="row.carrier_name">承运商：{{ row.carrier_name }}</span>
                <span v-if="canViewPrice && (row.carrier_cost || row.other_cost)">
                  运费 ￥{{ Number(row.carrier_cost || 0).toFixed(2) }} / 杂费 ￥{{ Number(row.other_cost || 0).toFixed(2) }}
                </span>
              </div>
            </div>
          </template>
        </el-table-column>

        <el-table-column prop="code" label="入库单号" min-width="165">
          <template #default="{ row }">
            <div class="font-medium">{{ row.code }}</div>
            <el-tag v-if="row.reject_reason" type="danger" size="small" effect="dark" class="mt-1">已退回待改</el-tag>
          </template>
        </el-table-column>

        <el-table-column prop="type" label="入库类型" width="100" align="center">
          <template #default="{ row }">
            <el-tag size="small" :type="typeTagType(row.type)">{{ row.type }}</el-tag>
          </template>
        </el-table-column>

        <el-table-column label="入库日期" width="110" align="center">
          <template #default="{ row }">{{ DateFormat(row.receiving_date || row.created_at) }}</template>
        </el-table-column>

        <el-table-column label="往来单位" min-width="150" show-overflow-tooltip>
          <template #default="{ row }">
            <span>{{ row.supplier_name || row.customer_name || "—" }}</span>
          </template>
        </el-table-column>

        <el-table-column label="核验状态" width="115" align="center">
          <template #default="{ row }">
            <el-tag v-if="isPendingFinance(row)" type="warning" size="small">待财务核价</el-tag>
            <el-tag v-else type="success" size="small">已核验</el-tag>
          </template>
        </el-table-column>

        <el-table-column v-if="canViewPrice" label="物料金额" width="120" align="right">
          <template #default="{ row }">
            <template v-if="isPendingFinance(row)">
              <el-text type="info" size="small">待核价</el-text>
            </template>
            <template v-else>
              <el-text :type="row.total_amount >= 0 ? 'primary' : 'danger'" tag="b">
                ￥{{ Number(row.total_amount || 0).toFixed(2) }}
              </el-text>
              <div v-if="row.unpriced_line_count > 0">
                <el-tag type="warning" size="small">{{ row.unpriced_line_count }}项未定价</el-tag>
              </div>
            </template>
          </template>
        </el-table-column>

        <el-table-column v-if="canViewPrice" label="计税 / 账务" width="135" align="center">
          <template #default="{ row }">
            <template v-if="!isPendingFinance(row)">
              <el-tag size="small" :type="row.tax_mode === 'tax_excluded' ? 'info' : 'primary'">
                {{ row.tax_mode === "tax_excluded" ? "未税" : "含税" }}
              </el-tag>
              <el-tag
                v-if="row.ledger_status"
                size="small"
                effect="plain"
                :type="row.ledger_status === 'posted' || row.ledger_status === 'adjusted' ? 'success' : 'warning'"
                class="ml-1"
              >
                {{ InboundLedgerStatusLabels[row.ledger_status] || row.ledger_status }}
              </el-tag>
            </template>
            <span v-else>—</span>
          </template>
        </el-table-column>

        <el-table-column label="附件" width="66" align="center">
          <template #default="{ row }">
            <el-tag v-if="row.annex && row.annex.length > 0" size="small" type="info">{{ row.annex.length }}张</el-tag>
            <span v-else>—</span>
          </template>
        </el-table-column>

        <el-table-column label="锁定" width="120" align="center">
          <template #default="{ row }">
            <template v-if="isLocked(row)">
              <el-tag v-for="f in row.lock_flags" :key="f" type="warning" size="small" class="mr-1">
                {{ lockFlagLabel(f) }}
              </el-tag>
            </template>
            <el-text v-else type="info" size="small">未锁</el-text>
          </template>
        </el-table-column>

        <el-table-column prop="remark" label="备注" min-width="120" show-overflow-tooltip />

        <el-table-column label="操作" width="320" fixed="right">
          <template #default="{ row }">
            <div class="row-actions">
              <!-- 待财务核价阶段操作 -->
              <el-button
                v-if="isPendingFinance(row) && canEdit && !isLocked(row)"
                type="primary"
                size="small"
                plain
                @click="openEdit(row)"
              >修改</el-button>
              <el-button
                v-if="isPendingFinance(row) && canFinanceApprove && !isLegacyProduction(row)"
                type="success"
                size="small"
                @click="openApprove(row)"
              >核价入账</el-button>

              <!-- 已核验阶段操作 -->
              <el-button
                v-if="!isPendingFinance(row) && canReviseOrCorrect && !isLegacyProduction(row) && !isLocked(row)"
                type="warning"
                size="small"
                plain
                @click="openRevise(row)"
              >调价</el-button>
              <el-button
                v-if="!isPendingFinance(row) && canReviseOrCorrect && !isLegacyProduction(row) && !row.has_legacy_records && !isLocked(row)"
                type="primary"
                size="small"
                plain
                @click="openCorrect(row)"
              >原单修正</el-button>

              <!-- 锁定/解锁 -->
              <el-button
                v-if="canLock && !isLocked(row)"
                type="info"
                size="small"
                plain
                @click="openLock(row, 'lock')"
              >锁定</el-button>
              <el-button
                v-if="canLock && isLocked(row)"
                type="danger"
                size="small"
                plain
                @click="openLock(row, 'unlock')"
              >解锁</el-button>

              <!-- 历史旧单分批只读追溯 -->
              <el-button
                v-if="row.has_legacy_records && canViewRecord"
                size="small"
                plain
                @click="openRecord(row)"
              >历史批次</el-button>

              <!-- 安全删除预览 -->
              <el-button
                v-if="canDelete && !isLocked(row) && !row.has_legacy_records"
                type="danger"
                size="small"
                plain
                @click="openRemove(row)"
              >删除</el-button>
            </div>
          </template>
        </el-table-column>
      </el-table>

      <div class="mt-4 flex justify-end">
        <el-pagination
          v-model:current-page="query.page"
          v-model:page-size="query.size"
          :page-sizes="[10, 20, 30, 50]"
          background
          layout="total, sizes, prev, pager, next, jumper"
          :total="total"
          @size-change="getReceipts"
          @current-change="getReceipts"
        />
      </div>
    </el-card>

    <!-- 统一弹窗容器 -->
    <el-dialog
      v-model="visible"
      :title="title"
      :width="dialogWidth"
      draggable
      :close-on-click-modal="false"
      top="4vh"
      destroy-on-close
    >
      <QuickInbound
        v-if="visible && (action === 'add' || action === 'edit')"
        :mode="action === 'edit' ? 'edit' : 'add'"
        :receipt="currentReceipt"
        @cancel="visible = false"
        @success="handleSuccess"
      />
      <FastInbound
        v-if="visible && action === 'fast'"
        @cancel="visible = false"
        @success="handleSuccess"
      />
      <FinanceApprove
        v-if="visible && action === 'approve' && currentReceipt"
        :receipt="currentReceipt"
        @cancel="visible = false"
        @success="handleSuccess"
      />
      <Revise
        v-if="visible && action === 'revise' && currentReceipt"
        :receipt="currentReceipt"
        @cancel="visible = false"
        @success="handleSuccess"
      />
      <Correct
        v-if="visible && action === 'correct' && currentReceipt"
        :receipt="currentReceipt"
        @cancel="visible = false"
        @success="handleSuccess"
      />
      <Remove
        v-if="visible && action === 'remove' && currentReceipt"
        :id="currentReceipt.id"
        :code="currentReceipt.code"
        @cancel="visible = false"
        @success="handleSuccess"
      />
      <Record
        v-if="visible && action === 'record' && currentReceipt"
        :form="currentReceipt"
        :can-view-price="canViewPrice"
      />
      <DocumentLockDialog
        v-if="visible && action === 'lock' && currentReceipt"
        doc-type="inbound"
        :ids="[currentReceipt.id]"
        :codes="[currentReceipt.code]"
        :mode="lockMode"
        @cancel="visible = false"
        @success="handleSuccess"
      />
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.inbound-page {
  .top-header {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 12px;
    flex-wrap: wrap;
    margin-bottom: 10px;
  }
  .queue-tabs {
    flex: 1;
    :deep(.el-tabs__header) {
      margin: 0;
    }
  }
  .top-actions {
    display: flex;
    gap: 8px;
  }
  .filter-form {
    display: flex;
    flex-wrap: wrap;
    row-gap: 4px;
  }
  .expand-box {
    padding: 12px 18px;
    background: #fafafa;
  }
  .expand-annex {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 8px;
  }
  .expand-thumb {
    width: 60px;
    height: 60px;
    border-radius: 4px;
    border: 1px solid #dcdfe6;
  }
  .expand-meta {
    display: flex;
    flex-wrap: wrap;
    gap: 18px;
    margin-top: 10px;
    font-size: 12px;
    color: #606266;
  }
  .row-actions {
    display: flex;
    flex-wrap: wrap;
    gap: 4px;
  }
}
</style>
