<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from "vue";
import { ElMessage } from "element-plus";
import NP from "number-precision";
import {
  InboundFilterTypes,
  InboundLedgerStatusLabels,
  InboundPriceStatusOptions,
} from "@/enums/inbound.ts";
import { reqInboundReceipts } from "@/api/inbound";
import type {
  InboundMaterialItem,
  InboundReceipt,
  InboundReceiptsRequest,
} from "@/api/inbound/types.ts";
import { useAuthStore } from "@/store/modules/auth.ts";
import {
  DateFormat,
  TimeFormat,
  parseBeijingDateEndUnix,
  parseBeijingDateStartUnix,
} from "@/utils/time.ts";
import { amountToChineseUppercase } from "@/utils/rmb.ts";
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
const permSet = computed(
  () => new Set((authStore.authButtonListGet || []).map((b) => b.perms)),
);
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
const canEdit = computed(
  () => hasPerm("inbound:receipt:edit") || hasPerm("inbound:receipt:add"),
);
const canFinanceApprove = computed(
  () =>
    hasPerm("inbound:receipt:finance_approve") ||
    hasPerm("inbound:receipt:revise"),
);
const canFastAdd = computed(
  () =>
    hasPerm("inbound:receipt:fast") ||
    hasPerm("inbound:receipt:finance_approve"),
);
const canReviseOrCorrect = computed(
  () =>
    hasPerm("inbound:receipt:revise") ||
    hasPerm("inbound:receipt:finance_approve"),
);
const canLock = computed(
  () =>
    hasPerm("inbound:receipt:revise") ||
    hasPerm("inbound:receipt:finance_approve"),
);
const canDelete = computed(() => hasPerm("inbound:receipt:delete"));
const canViewRecord = computed(
  () => hasPerm("inbound:receipt:record") || hasPerm("inbound:receipt:list"),
);

type TabKey = "pending_finance" | "approved" | "all";
const activeTab = ref<TabKey>("pending_finance");
const pendingFinanceCount = ref(0);
const startDate = ref<string>("");
const endDate = ref<string>("");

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
  operating_entity_id: "",
  start_time: 0,
  end_time: 0,
  include_auto_in: false,
});

const query = ref<InboundReceiptsRequest>(initQuery());
const loading = ref(false);
const total = ref(0);
const receipts = ref<InboundReceipt[]>([]);
const currentReceipt = ref<InboundReceipt | undefined>(undefined);
let listRequest = 0;

onBeforeUnmount(() => {
  listRequest++;
});

const refreshPendingBadge = async () => {
  try {
    const res = await reqInboundReceipts({
      page: 1,
      size: 5,
      pending_finance: 1,
    });
    if (res?.code === 200) {
      pendingFinanceCount.value = res.data?.total || 0;
    }
  } catch {
    // 忽略角标刷新失败
  }
};

const getReceipts = async () => {
  const startUnix = parseBeijingDateStartUnix(startDate.value);
  const endUnix = parseBeijingDateEndUnix(endDate.value);
  if (startUnix > 0 && endUnix > 0 && startUnix > endUnix) {
    ElMessage.warning("入库开始日期不能晚于入库结束日期");
    return;
  }

  const reqId = ++listRequest;
  loading.value = true;
  try {
    const params: InboundReceiptsRequest = {
      ...query.value,
      finance_status:
        activeTab.value === "pending_finance"
          ? "pending_review"
          : activeTab.value === "approved"
            ? "approved"
            : "",
      pending_finance: activeTab.value === "pending_finance" ? 1 : 0,
      start_time: startUnix,
      end_time: endUnix,
    };
    const res = await reqInboundReceipts(params);
    if (reqId !== listRequest) return;
    if (res.code === 200) {
      receipts.value = res.data.list || [];
      total.value = res.data.total || 0;
    } else {
      receipts.value = [];
      total.value = 0;
      ElMessage.error(res.msg || "查询入库单失败");
    }
  } catch {
    if (reqId === listRequest) {
      ElMessage.error("入库单列表刷新失败，请重新查询");
    }
  } finally {
    if (reqId === listRequest) loading.value = false;
  }
  void refreshPendingBadge();
};

const switchTab = async (tab: TabKey) => {
  activeTab.value = tab;
  startDate.value = "";
  endDate.value = "";
  query.value = initQuery();
  await getReceipts();
};

const handleSearch = async () => {
  query.value.page = 1;
  await getReceipts();
};

const reset = async () => {
  startDate.value = "";
  endDate.value = "";
  query.value = initQuery();
  await getReceipts();
};

// 弹窗调度
type DialogAction =
  | ""
  | "add"
  | "edit"
  | "fast"
  | "approve"
  | "revise"
  | "correct"
  | "remove"
  | "lock"
  | "record";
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
  title.value =
    mode === "lock" ? `锁定入库单：${row.code}` : `解锁入库单：${row.code}`;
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
  await getReceipts();
};

// 状态与计算辅助
const lockFlagLabel = (f: string) =>
  ({ reconciled: "已对账", invoiced: "已开票", paid: "已回款" })[f] || f;

const isPendingFinance = (row: InboundReceipt) =>
  row.finance_status === "pending_review";
const isLocked = (row: InboundReceipt) =>
  Boolean(row.lock_flags && row.lock_flags.length > 0);
const isLegacyProduction = (row: InboundReceipt) => row.type === "生产入库";

const materialQty = (m: InboundMaterialItem): number =>
  Number(m.quantity || m.actual_quantity || m.estimated_quantity || 0);

const sortedMaterials = (item: InboundReceipt): InboundMaterialItem[] => {
  if (!Array.isArray(item.materials)) return [];
  return [...item.materials].sort((a, b) => (a.index || 0) - (b.index || 0));
};

const sumQty = (rows?: InboundMaterialItem[]): number =>
  NP.strip(
    (rows || []).reduce((acc, m) => NP.plus(acc, materialQty(m)), 0),
  );

const hasUnpricedMaterial = (item: InboundReceipt): boolean => {
  if (isPendingFinance(item) || isLegacyProduction(item)) return false;
  if (Array.isArray(item.materials) && item.materials.length > 0) {
    return item.materials.some((m) => Number(m.price || 0) <= 0);
  }
  return Number(item.unpriced_line_count || 0) > 0;
};

const unpricedCount = (item: InboundReceipt): number => {
  if (Number(item.unpriced_line_count || 0) > 0) {
    return Number(item.unpriced_line_count);
  }
  return (item.materials || []).filter((m) => Number(m.price || 0) <= 0).length;
};

const formatQty = (value: number | undefined): string => {
  const num = Number(value || 0);
  return Number.isFinite(num) ? String(NP.strip(num)) : "0";
};

const formatMoney = (value: number | undefined): string => {
  const num = Number(value || 0);
  if (!Number.isFinite(num)) return "0.00";
  return num.toLocaleString("zh-CN", {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  });
};

const formatUnitPrice = (value: number | undefined): string => {
  const num = Number(value || 0);
  if (!Number.isFinite(num)) return "0.00";
  const stripped = NP.strip(num);
  const str = String(stripped);
  const dot = str.indexOf(".");
  if (dot >= 0 && str.length - dot - 1 > 2) {
    return str;
  }
  return stripped.toFixed(2);
};

const lineAmount = (row: InboundMaterialItem): number =>
  NP.times(materialQty(row), Number(row.price || 0));

const partnerLabel = (item: InboundReceipt): string =>
  item.type === "退货入库" ? "退货客户：" : "供货单位（供应商）：";

const partnerName = (item: InboundReceipt): string =>
  item.supplier_name || item.customer_name || "—";

const voucherSubtitle = (item: InboundReceipt): string => {
  if (item.type === "退货入库") {
    return canViewPrice.value
      ? "客户退货凭证 · 财务核验联"
      : "客户退货凭证 · 仓库验收联";
  }
  return canViewPrice.value
    ? "收货入库凭证 · 财务核验联"
    : "仓库收货凭证 · 无价验收联";
};

const ledgerChipClass = (status?: string) => {
  if (status === "posted" || status === "adjusted") return "paper-chip-green";
  if (status === "pending") return "paper-chip-amber";
  return "paper-chip-muted";
};

const stampInfo = (
  item: InboundReceipt,
): { text: string; tone: "verified" | "review" | "pending" | "rejected" } => {
  if (item.reject_reason) {
    return { text: "已退回待改", tone: "rejected" };
  }
  if (isPendingFinance(item)) {
    return { text: "待财务核价", tone: "pending" };
  }
  if (canViewPrice.value && hasUnpricedMaterial(item)) {
    return { text: "已核验·待补价", tone: "review" };
  }
  return { text: "已核验入账", tone: "verified" };
};

const annexFullUrl = (key: string) =>
  /^https?:\/\//i.test(key) ? key : `${ossDomain}${key.replace(/^\/+/, "")}`;

const annexThumbUrl = (key: string) => {
  const base = annexFullUrl(key);
  return base.toLowerCase().endsWith(".svg") ? base : `${base}_296x148`;
};

const annexPreviewList = (annex?: string[]) =>
  (annex || []).map((key) => {
    const base = annexFullUrl(key);
    return base.toLowerCase().endsWith(".svg") ? base : `${base}_1024x1024`;
  });

onMounted(async () => {
  await getReceipts();
});
</script>

<template>
  <div class="inbound-voucher-page">
    <!-- 工作队列 Tabs（对齐出库纸单视图） -->
    <el-tabs
      v-model="activeTab"
      type="card"
      class="status-tabs"
      @tab-change="(val: any) => switchTab(val)"
    >
      <el-tab-pane name="pending_finance">
        <template #label>
          <span class="tab-label">
            待财务核价
            <el-tag
              v-if="pendingFinanceCount > 0"
              size="small"
              type="danger"
              effect="dark"
              round
            >
              {{ pendingFinanceCount }}
            </el-tag>
          </span>
        </template>
      </el-tab-pane>
      <el-tab-pane name="approved" label="已核验入账" />
      <el-tab-pane name="all" label="全部单据" />
    </el-tabs>

    <el-card shadow="never">
      <!-- 顶部主操作栏 -->
      <div class="action-bar">
        <div class="action-left">
          <el-button
            v-if="canAdd"
            type="primary"
            icon="DocumentAdd"
            size="default"
            @click="openAdd"
          >
            仓库一步入库
          </el-button>
          <el-button
            v-if="canFastAdd"
            type="success"
            plain
            icon="Promotion"
            size="default"
            @click="openFast"
          >
            财务一步录单
          </el-button>
        </div>
        <div class="action-hint">
          黄联纸单凭证视图：完整展开入库单明细、大写金额与核验印章，支持改单、核价入账、调价与原单修正
        </div>
      </div>

      <!-- 查询筛选栏 -->
      <el-form
        v-auth="'inbound:receipt:list'"
        inline
        size="default"
        class="search-form"
        @submit.prevent="handleSearch"
      >
        <el-form-item label="入库类型">
          <el-radio-group v-model="query.type" @change="handleSearch">
            <el-radio-button value="">全部</el-radio-button>
            <el-radio-button
              v-for="t in InboundFilterTypes"
              :key="t"
              :value="t"
            >
              {{ t }}
            </el-radio-button>
          </el-radio-group>
        </el-form-item>
        <el-form-item
          v-if="canViewPrice && activeTab !== 'pending_finance'"
          label="定价状态"
        >
          <el-radio-group v-model="query.price_status" @change="handleSearch">
            <el-radio-button
              v-for="opt in InboundPriceStatusOptions"
              :key="opt.value"
              :value="opt.value"
            >
              {{ opt.label }}
            </el-radio-button>
          </el-radio-group>
        </el-form-item>
        <el-form-item label="入库单号">
          <el-input
            v-model.trim="query.code"
            clearable
            placeholder="单号关键字"
            style="width: 170px"
          />
        </el-form-item>
        <el-form-item label="物料型号">
          <el-input
            v-model.trim="query.model"
            clearable
            placeholder="型号关键字"
            style="width: 160px"
          />
        </el-form-item>
        <SupplierPageItem :form="query" />
        <CustomerPageItem :form="query" />
        <el-form-item label="我方主体">
          <OperatingEntitySelect
            v-model="query.operating_entity_id"
            status="all"
            placeholder="全部经营主体"
            width="180px"
            @change="handleSearch"
          />
        </el-form-item>
        <el-form-item label="入库开始日期">
          <el-date-picker
            v-model="startDate"
            type="date"
            value-format="YYYY-MM-DD"
            placeholder="选择开始日期"
            clearable
            style="width: 160px"
            @change="handleSearch"
          />
        </el-form-item>
        <el-form-item label="入库结束日期">
          <el-date-picker
            v-model="endDate"
            type="date"
            value-format="YYYY-MM-DD"
            placeholder="选择结束日期"
            clearable
            style="width: 160px"
            @change="handleSearch"
          />
        </el-form-item>
        <el-form-item v-if="activeTab === 'all'">
          <el-checkbox v-model="query.include_auto_in" @change="handleSearch">
            含历史 AUTO_IN
          </el-checkbox>
        </el-form-item>
        <el-form-item>
          <el-button
            type="primary"
            plain
            native-type="submit"
            icon="Search"
          >
            查询
          </el-button>
          <el-button plain icon="Refresh" @click="reset">重置</el-button>
        </el-form-item>
      </el-form>

      <!-- 顶部分页 -->
      <div class="pager-bar pager-bar-top">
        <el-pagination
          v-model:current-page="query.page"
          v-model:page-size="query.size"
          :page-sizes="[10, 20, 30, 50]"
          background
          layout="total, sizes, prev, pager, next, ->, jumper"
          :pager-count="9"
          :disabled="loading"
          :total="total"
          @size-change="getReceipts"
          @current-change="getReceipts"
        />
      </div>

      <!-- 经典黄底蓝线黑字 · 入库纸单列表 -->
      <div v-loading="loading" class="voucher-list">
        <el-empty
          v-if="!loading && receipts.length === 0"
          description="当前视图暂无符合条件的入库单"
        />

        <article
          v-for="item in receipts"
          :key="item.id || item.code"
          class="voucher-sheet"
        >
          <!-- 单据顶部操作与异常提示栏（撕边虚线分隔） -->
          <div class="voucher-toolbar">
            <div class="voucher-toolbar-flags">
              <el-tag
                v-if="item.reject_reason"
                size="small"
                type="danger"
                effect="dark"
              >
                已退回待改：{{ item.reject_reason }}
              </el-tag>
              <el-tag
                v-if="canViewPrice && hasUnpricedMaterial(item)"
                size="small"
                type="danger"
                effect="plain"
              >
                含未定价物料（{{ unpricedCount(item) }} 项）
              </el-tag>
              <template v-if="isLocked(item)">
                <el-tag
                  v-for="f in item.lock_flags"
                  :key="f"
                  size="small"
                  type="warning"
                  effect="plain"
                >
                  {{ lockFlagLabel(f) }}
                </el-tag>
              </template>
              <el-tag
                v-if="item.has_legacy_records"
                size="small"
                type="info"
                effect="plain"
              >
                历史分批旧单
              </el-tag>
            </div>

            <div class="voucher-toolbar-actions">
              <!-- 待财务核价阶段操作 -->
              <el-button
                v-if="isPendingFinance(item) && canEdit && !isLocked(item)"
                type="primary"
                size="small"
                plain
                @click="openEdit(item)"
              >
                修改
              </el-button>
              <el-button
                v-if="
                  isPendingFinance(item) &&
                  canFinanceApprove &&
                  !isLegacyProduction(item)
                "
                type="success"
                size="small"
                @click="openApprove(item)"
              >
                核价入账
              </el-button>

              <!-- 已核验阶段操作 -->
              <el-button
                v-if="
                  !isPendingFinance(item) &&
                  canReviseOrCorrect &&
                  !isLegacyProduction(item) &&
                  !isLocked(item)
                "
                type="warning"
                size="small"
                plain
                @click="openRevise(item)"
              >
                调价
              </el-button>
              <el-button
                v-if="
                  !isPendingFinance(item) &&
                  canReviseOrCorrect &&
                  !isLegacyProduction(item) &&
                  !item.has_legacy_records &&
                  !isLocked(item)
                "
                type="primary"
                size="small"
                plain
                @click="openCorrect(item)"
              >
                原单修正
              </el-button>

              <!-- 锁定/解锁 -->
              <el-button
                v-if="canLock && !isLocked(item)"
                type="info"
                size="small"
                plain
                @click="openLock(item, 'lock')"
              >
                锁定
              </el-button>
              <el-button
                v-if="canLock && isLocked(item)"
                type="danger"
                size="small"
                plain
                @click="openLock(item, 'unlock')"
              >
                解锁
              </el-button>

              <!-- 历史旧单分批只读追溯 -->
              <el-button
                v-if="item.has_legacy_records && canViewRecord"
                size="small"
                plain
                @click="openRecord(item)"
              >
                历史批次
              </el-button>

              <!-- 安全删除预览 -->
              <el-button
                v-if="canDelete && !isLocked(item) && !item.has_legacy_records"
                type="danger"
                size="small"
                plain
                @click="openRemove(item)"
              >
                删除
              </el-button>
            </div>
          </div>

          <!-- 纸质入库单本体（暖黄联底 + 蓝线表格 + 碳黑文字） -->
          <div class="voucher-body">
            <div class="voucher-main">
              <!-- 单据抬头区 -->
              <header class="voucher-masthead">
                <div class="masthead-left">
                  <div class="masthead-badges">
                    <span
                      class="paper-chip"
                      :class="
                        item.type === '退货入库'
                          ? 'paper-chip-red'
                          : 'paper-chip-blue'
                      "
                    >
                      {{ item.type || "入库单" }}
                    </span>
                    <span
                      v-if="canViewPrice && !isPendingFinance(item)"
                      class="paper-chip"
                      :class="
                        item.tax_mode === 'tax_excluded'
                          ? 'paper-chip-muted'
                          : 'paper-chip-blue'
                      "
                    >
                      {{ item.tax_mode === "tax_excluded" ? "未税" : "含税" }}
                    </span>
                    <span
                      v-if="
                        canViewPrice &&
                        !isPendingFinance(item) &&
                        item.ledger_status
                      "
                      class="paper-chip"
                      :class="ledgerChipClass(item.ledger_status)"
                    >
                      {{
                        InboundLedgerStatusLabels[item.ledger_status] ||
                        item.ledger_status
                      }}
                    </span>
                  </div>
                  <div
                    class="voucher-stamp"
                    :class="`stamp-${stampInfo(item).tone}`"
                  >
                    <span class="stamp-inner">{{ stampInfo(item).text }}</span>
                  </div>
                </div>

                <div class="masthead-center">
                  <h2 class="voucher-title">入 库 单</h2>
                  <div class="voucher-subtitle">
                    {{ voucherSubtitle(item) }}
                  </div>
                </div>

                <div class="masthead-right">
                  <div class="voucher-serial-block">
                    <div class="serial-label">单据编号</div>
                    <div class="serial-code">No. {{ item.code }}</div>
                  </div>
                </div>
              </header>

              <!-- 蓝线表头元数据区 -->
              <div class="voucher-frame">
                <div class="voucher-meta-grid">
                  <div class="meta-cell meta-cell-partner">
                    <span class="meta-label">{{ partnerLabel(item) }}</span>
                    <span class="meta-value meta-value-strong">{{
                      partnerName(item)
                    }}</span>
                  </div>
                  <div class="meta-cell">
                    <span class="meta-label">入库日期：</span>
                    <span class="meta-value meta-num">{{
                      DateFormat(item.receiving_date || item.created_at || 0)
                    }}</span>
                  </div>
                  <div class="meta-cell">
                    <span class="meta-label">核验状态：</span>
                    <span
                      class="meta-value meta-value-strong"
                      :class="{
                        'meta-pending': isPendingFinance(item),
                      }"
                    >
                      {{ isPendingFinance(item) ? "待财务核价" : "已核验入账" }}
                    </span>
                  </div>

                  <div class="meta-cell">
                    <span class="meta-label">我方交易主体：</span>
                    <span class="meta-value" :title="item.operating_entity_name || ''">
                      {{ item.operating_entity_short_name || item.operating_entity_name || "—" }}
                    </span>
                  </div>
                  <div class="meta-cell">
                    <span class="meta-label">承运商：</span>
                    <span class="meta-value">{{
                      item.carrier_name || "—"
                    }}</span>
                  </div>
                  <template v-if="canViewPrice">
                    <div class="meta-cell">
                      <span class="meta-label">运费 / 杂费：</span>
                      <span class="meta-value meta-num">
                        ¥{{ formatMoney(item.carrier_cost) }} / ¥{{
                          formatMoney(item.other_cost)
                        }}
                      </span>
                    </div>
                  </template>
                  <div
                    class="meta-cell"
                    :class="{ 'meta-cell-span2': !canViewPrice }"
                  >
                    <span class="meta-label">送货单附件：</span>
                    <span class="meta-value meta-num">
                      {{
                        item.annex && item.annex.length > 0
                          ? `${item.annex.length} 张`
                          : "无"
                      }}
                    </span>
                    <span v-if="isLocked(item)" class="meta-sub-status">
                      （已锁定：{{
                        item.lock_flags!.map(lockFlagLabel).join("、")
                      }}）
                    </span>
                  </div>
                </div>

                <!-- 蓝线黑字物料明细表 -->
                <div class="voucher-table-wrap">
                  <table class="voucher-ledger">
                    <thead>
                      <tr>
                        <th class="col-seq">序号</th>
                        <th class="col-name">物料名称</th>
                        <th class="col-model">型号</th>
                        <th class="col-spec">规格</th>
                        <th class="col-unit">单位</th>
                        <th class="col-qty">实收数量</th>
                        <th v-if="canViewPrice" class="col-price">单价(元)</th>
                        <th v-if="canViewPrice" class="col-tax">计税</th>
                        <th v-if="canViewPrice" class="col-amount">金额(元)</th>
                      </tr>
                    </thead>
                    <tbody>
                      <tr v-if="sortedMaterials(item).length === 0">
                        <td
                          :colspan="canViewPrice ? 9 : 6"
                          class="cell-empty"
                        >
                          暂无入库物料明细
                        </td>
                      </tr>
                      <tr
                        v-for="(row, idx) in sortedMaterials(item)"
                        :key="row.id || `${row.model}-${idx}`"
                      >
                        <td class="cell-center cell-num">
                          {{ row.index || idx + 1 }}
                        </td>
                        <td class="cell-name">{{ row.name || "-" }}</td>
                        <td class="cell-model">{{ row.model || "-" }}</td>
                        <td class="cell-spec">
                          {{ row.specification || "-" }}
                        </td>
                        <td class="cell-center">{{ row.unit || "-" }}</td>
                        <td class="cell-right cell-qty">
                          <span class="qty-main">{{
                            formatQty(materialQty(row))
                          }}</span>
                        </td>
                        <td
                          v-if="canViewPrice"
                          class="cell-right cell-num"
                          :class="{
                            'cell-unpriced':
                              !isPendingFinance(item) &&
                              !isLegacyProduction(item) &&
                              Number(row.price || 0) <= 0,
                          }"
                        >
                          <span
                            v-if="isPendingFinance(item)"
                            class="cell-muted-text"
                          >
                            待核价
                          </span>
                          <template v-else>
                            <span>{{ formatUnitPrice(row.price) }}</span>
                            <span
                              v-if="
                                !isLegacyProduction(item) &&
                                Number(row.price || 0) <= 0
                              "
                              class="unpriced-pill"
                            >
                              未定价
                            </span>
                          </template>
                        </td>
                        <td v-if="canViewPrice" class="cell-center">
                          <span
                            v-if="!isPendingFinance(item)"
                            class="paper-chip paper-chip-mini"
                            :class="
                              row.tax_mode === 'tax_excluded'
                                ? 'paper-chip-muted'
                                : 'paper-chip-blue'
                            "
                          >
                            {{
                              row.tax_mode === "tax_excluded" ? "未税" : "含税"
                            }}
                          </span>
                          <span v-else class="cell-muted-text">—</span>
                        </td>
                        <td
                          v-if="canViewPrice"
                          class="cell-right cell-amount"
                        >
                          <span
                            v-if="isPendingFinance(item)"
                            class="cell-muted-text"
                          >
                            —
                          </span>
                          <span v-else>{{
                            formatMoney(lineAmount(row))
                          }}</span>
                        </td>
                      </tr>
                    </tbody>
                    <tfoot>
                      <tr class="summary-row">
                        <td class="cell-center summary-label">合计</td>
                        <td colspan="4" class="summary-words">
                          <span class="summary-count">
                            共 {{ sortedMaterials(item).length }} 项
                          </span>
                          <template
                            v-if="canViewPrice && !isPendingFinance(item)"
                          >
                            <span class="summary-divider">｜</span>
                            <span class="summary-upper-label">大写金额：</span>
                            <span class="summary-upper-value">
                              人民币{{
                                amountToChineseUppercase(item.total_amount)
                              }}
                            </span>
                          </template>
                          <template
                            v-else-if="canViewPrice && isPendingFinance(item)"
                          >
                            <span class="summary-divider">｜</span>
                            <span class="cell-muted-text">
                              待财务核价后生成入账金额
                            </span>
                          </template>
                        </td>
                        <td class="cell-right summary-qty">
                          {{ formatQty(sumQty(item.materials)) }}
                        </td>
                        <td
                          v-if="canViewPrice"
                          colspan="2"
                          class="cell-center summary-dash"
                        >
                          —
                        </td>
                        <td
                          v-if="canViewPrice"
                          class="cell-right summary-total"
                          :class="{
                            'summary-total-neg':
                              !isPendingFinance(item) &&
                              Number(item.total_amount || 0) < 0,
                          }"
                        >
                          <span
                            v-if="isPendingFinance(item)"
                            class="summary-pending"
                          >
                            待核价
                          </span>
                          <span v-else>
                            ¥{{ formatMoney(item.total_amount) }}
                          </span>
                        </td>
                      </tr>
                    </tfoot>
                  </table>
                </div>

                <!-- 纸单底部备注与签认信息栏 -->
                <div class="voucher-notes-bar">
                  <div class="note-line">
                    <span class="meta-label">入库备注：</span>
                    <span class="meta-value">{{ item.remark || "无" }}</span>
                  </div>
                  <div v-if="item.reject_reason" class="note-line">
                    <span class="meta-label">退回原因：</span>
                    <span class="meta-value note-danger">{{
                      item.reject_reason
                    }}</span>
                  </div>
                </div>

                <footer class="voucher-sign-strip">
                  <div class="sign-item">
                    <span class="meta-label">制单 / 录单人：</span>
                    <span class="meta-value">{{
                      item.creator_name || "—"
                    }}</span>
                  </div>
                  <div class="sign-item">
                    <span class="meta-label">录单时间：</span>
                    <span class="meta-value meta-num">{{
                      item.created_at ? TimeFormat(item.created_at) : "—"
                    }}</span>
                  </div>
                  <div class="sign-item">
                    <span class="meta-label">财务核验：</span>
                    <span class="meta-value">
                      {{
                        item.approved_by
                          ? `${item.approved_by}${item.approved_at ? `（${TimeFormat(item.approved_at)}）` : ""}`
                          : "—"
                      }}
                    </span>
                  </div>
                </footer>
              </div>

              <!-- 送货单/回单照片区 -->
              <section
                v-if="item.annex && item.annex.length > 0"
                class="voucher-annex"
              >
                <div class="annex-heading">
                  送货单 / 回单附件（{{ item.annex.length }} 张，点击查看大图）
                </div>
                <div class="annex-gallery">
                  <el-image
                    v-for="(annexKey, annexIdx) in item.annex"
                    :key="`${annexKey}-${annexIdx}`"
                    class="annex-thumb"
                    :src="annexThumbUrl(annexKey)"
                    :initial-index="annexIdx"
                    :infinite="false"
                    :hide-on-click-modal="true"
                    :preview-teleported="true"
                    :preview-src-list="annexPreviewList(item.annex)"
                    fit="cover"
                  />
                </div>
              </section>
            </div>

            <!-- 右侧传统多联单竖排联次边注 -->
            <aside class="voucher-stub" aria-hidden="true">
              {{
                canViewPrice
                  ? "黄联 · 仓库入库 / 财务核验凭证"
                  : "黄联 · 仓库验收 / 财务待核凭证"
              }}
            </aside>
          </div>
        </article>
      </div>

      <!-- 底部分页 -->
      <div class="pager-bar pager-bar-bottom">
        <el-pagination
          v-model:current-page="query.page"
          v-model:page-size="query.size"
          :page-sizes="[10, 20, 30, 50]"
          background
          layout="total, sizes, prev, pager, next, ->, jumper"
          :pager-count="9"
          :disabled="loading"
          :total="total"
          @size-change="getReceipts"
          @current-change="getReceipts"
        />
      </div>
    </el-card>

    <!-- 统一业务弹窗容器 -->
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
.inbound-voucher-page {
  --voucher-paper: #fdf6d3;
  --voucher-paper-top: #fffceb;
  --voucher-paper-head: #f6e8a6;
  --voucher-paper-stripe: #faf0c1;
  --voucher-paper-hover: #fffbe6;
  --voucher-blue: #1b56a8;
  --voucher-blue-deep: #144080;
  --voucher-blue-line: #467bc2;
  --voucher-ink: #111827;
  --voucher-ink-muted: #3f4b5c;
  --voucher-stamp-red: #c62828;
  --voucher-stamp-green: #1e7e45;
  --voucher-stamp-amber: #b45309;

  white-space: normal;

  .status-tabs {
    margin-bottom: 10px;
  }
}

.tab-label {
  display: inline-flex;
  gap: 6px;
  align-items: center;
}

.action-bar {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
  align-items: center;
  justify-content: space-between;
  padding-bottom: 12px;
  margin-bottom: 14px;
  border-bottom: 1px solid var(--el-border-color-lighter);
}

.action-left {
  display: flex;
  gap: 10px;
  align-items: center;
}

.action-hint {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.search-form {
  display: flex;
  flex-wrap: wrap;
  gap: 0 16px;
  align-items: center;
  margin-bottom: 6px;

  :deep(.el-form-item) {
    max-width: 100%;
    margin-right: 0;
    margin-bottom: 12px;
  }

  :deep(.el-form-item__content) {
    min-width: 0;
  }

  :deep(.el-radio-group) {
    flex-wrap: wrap;
    row-gap: 6px;
  }
}

.pager-bar-top {
  margin: 4px 0 18px;
}

.pager-bar-bottom {
  margin-top: 20px;
}

.voucher-list {
  display: flex;
  flex-direction: column;
  gap: 24px;
  min-height: 140px;
}

/* 单张纸质黄联入库单外框 */
.voucher-sheet {
  position: relative;
  overflow: hidden;
  color: var(--voucher-ink);
  background: linear-gradient(
    180deg,
    #fef9de 0%,
    var(--voucher-paper) 54%,
    #fbf0bd 100%
  );
  border: 1.5px solid var(--voucher-blue);
  border-radius: 3px;
  box-shadow:
    0 6px 18px rgb(27 86 168 / 10%),
    0 1px 3px rgb(17 24 39 / 8%);
  transition: box-shadow 0.2s ease;

  &:hover {
    box-shadow:
      0 10px 24px rgb(27 86 168 / 15%),
      0 2px 6px rgb(17 24 39 / 10%);
  }
}

/* 顶部操作与提示区（模拟虚线撕边） */
.voucher-toolbar {
  display: flex;
  flex-wrap: wrap;
  gap: 8px 12px;
  align-items: center;
  justify-content: space-between;
  padding: 9px 18px;
  background-color: var(--voucher-paper-top);
  border-bottom: 1.5px dashed var(--voucher-blue-line);
}

.voucher-toolbar-flags {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  align-items: center;
}

.voucher-toolbar-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  align-items: center;
  margin-left: auto;
}

/* 纸单主体 + 右侧联次竖排边栏 */
.voucher-body {
  display: flex;
  gap: 10px;
  align-items: stretch;
  padding: 16px 12px 18px 20px;
}

.voucher-main {
  flex: 1;
  min-width: 0;
}

.voucher-stub {
  display: flex;
  flex-shrink: 0;
  align-items: center;
  justify-content: center;
  width: 20px;
  padding-left: 4px;
  font-size: 11px;
  font-weight: 600;
  color: var(--voucher-blue);
  letter-spacing: 3px;
  user-select: none;
  border-left: 1px dotted rgb(27 86 168 / 35%);
  opacity: 0.78;
  writing-mode: vertical-rl;
  text-orientation: upright;
}

/* 单据抬头（三列居中，真票据排版） */
.voucher-masthead {
  display: grid;
  grid-template-columns: 1fr auto 1fr;
  gap: 12px;
  align-items: center;
  margin-bottom: 12px;
}

.masthead-left {
  display: flex;
  flex-direction: column;
  gap: 8px;
  align-items: flex-start;
}

.masthead-badges {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  align-items: center;
}

.paper-chip {
  display: inline-flex;
  align-items: center;
  padding: 2px 8px;
  font-size: 12px;
  font-weight: 600;
  line-height: 1.4;
  border-radius: 2px;
}

.paper-chip-mini {
  padding: 1px 6px;
  font-size: 11.5px;
}

.paper-chip-blue {
  color: var(--voucher-blue-deep);
  background-color: rgb(27 86 168 / 8%);
  border: 1px solid rgb(27 86 168 / 42%);
}

.paper-chip-green {
  color: var(--voucher-stamp-green);
  background-color: rgb(30 126 69 / 8%);
  border: 1px solid rgb(30 126 69 / 42%);
}

.paper-chip-amber {
  color: var(--voucher-stamp-amber);
  background-color: rgb(180 83 9 / 10%);
  border: 1px solid rgb(180 83 9 / 40%);
}

.paper-chip-red {
  color: var(--voucher-stamp-red);
  background-color: rgb(198 40 40 / 8%);
  border: 1px solid rgb(198 40 40 / 42%);
}

.paper-chip-muted {
  color: var(--voucher-ink-muted);
  background-color: rgb(17 24 39 / 6%);
  border: 1px solid rgb(17 24 39 / 24%);
}

/* 仿真业务印章 */
.voucher-stamp {
  display: inline-flex;
  padding: 2px;
  user-select: none;
  border: 2px solid currentcolor;
  border-radius: 4px;
  opacity: 0.9;
  transform: rotate(-3.5deg);

  .stamp-inner {
    display: inline-block;
    padding: 2px 9px;
    font-family: "Songti SC", SimSun, STSong, "Microsoft YaHei", serif;
    font-size: 13px;
    font-weight: 700;
    line-height: 1.25;
    letter-spacing: 2px;
    border: 1px dashed currentcolor;
    border-radius: 2px;
  }

  &.stamp-verified {
    color: var(--voucher-stamp-green);
  }

  &.stamp-review,
  &.stamp-rejected {
    color: var(--voucher-stamp-red);
  }

  &.stamp-pending {
    color: var(--voucher-stamp-amber);
  }
}

.masthead-center {
  text-align: center;
}

.voucher-title {
  display: inline-block;
  padding: 0 0 5px 0.45em;
  margin: 0;
  font-family: "Songti SC", SimSun, STSong, "Noto Serif SC", "Microsoft YaHei", serif;
  font-size: 27px;
  font-weight: 700;
  line-height: 1.2;
  color: var(--voucher-blue-deep);
  letter-spacing: 0.45em;
  border-bottom: 3px double var(--voucher-blue);
}

.voucher-subtitle {
  margin-top: 5px;
  font-size: 12px;
  color: var(--voucher-blue);
  letter-spacing: 2px;
  opacity: 0.88;
}

.masthead-right {
  display: flex;
  gap: 12px;
  align-items: center;
  justify-content: flex-end;
}

.voucher-serial-block {
  text-align: right;
}

.serial-label {
  font-size: 11px;
  font-weight: 600;
  color: var(--voucher-blue);
  letter-spacing: 1px;
}

.serial-code {
  margin-top: 2px;
  font-family: Consolas, SFMono-Regular, "Courier New", monospace;
  font-size: 16px;
  font-weight: 700;
  color: var(--voucher-stamp-red);
  letter-spacing: 0.5px;
  word-break: break-all;
}

/* 蓝线主票据框（元数据 + 明细表 + 底部签认一体衔接） */
.voucher-frame {
  background-color: rgb(255 253 238 / 45%);
  border: 2px solid var(--voucher-blue);
}

.voucher-meta-grid {
  display: grid;
  grid-template-columns: minmax(260px, 1.8fr) minmax(180px, 1fr) minmax(180px, 1fr);
}

.meta-cell {
  display: flex;
  flex-wrap: wrap;
  gap: 2px 4px;
  align-items: baseline;
  padding: 7px 11px;
  font-size: 14px;
  line-height: 1.45;
  border-right: 1px solid var(--voucher-blue-line);
  border-bottom: 1px solid var(--voucher-blue-line);

  &:nth-child(3n) {
    border-right: none;
  }
}

.meta-cell-span2 {
  grid-column: span 2;
  border-right: none;
}

.meta-label {
  flex-shrink: 0;
  font-size: 13px;
  font-weight: 600;
  color: var(--voucher-blue-deep);
}

.meta-value {
  color: var(--voucher-ink);
  overflow-wrap: anywhere;
}

.meta-value-strong {
  font-size: 15px;
  font-weight: 700;
}

.meta-num {
  font-weight: 600;
  font-variant-numeric: tabular-nums;
}

.meta-pending {
  color: var(--voucher-stamp-amber);
}

.meta-sub-status {
  font-size: 12.5px;
  color: var(--voucher-ink-muted);
}

/* 蓝线黑字物料明细表 */
.voucher-table-wrap {
  width: 100%;
  overflow-x: auto;
}

.voucher-ledger {
  width: 100%;
  font-size: 14.5px;
  color: var(--voucher-ink);
  table-layout: auto;
  border-collapse: collapse;

  th,
  td {
    padding: 8px 10px;
    line-height: 1.45;
    vertical-align: middle;
    border: 1px solid var(--voucher-blue-line);
  }

  th:first-child,
  td:first-child {
    border-left: none;
  }

  th:last-child,
  td:last-child {
    border-right: none;
  }

  thead tr th {
    font-size: 13.5px;
    font-weight: 700;
    color: var(--voucher-blue-deep);
    text-align: center;
    letter-spacing: 0.5px;
    white-space: nowrap;
    background-color: var(--voucher-paper-head);
    border-top: none;
  }

  tbody tr {
    background-color: rgb(254 248 214 / 72%);

    &:nth-child(even) {
      background-color: var(--voucher-paper-stripe);
    }

    &:hover {
      background-color: var(--voucher-paper-hover);
    }
  }

  .col-seq {
    width: 58px;
  }

  .col-unit {
    width: 68px;
  }

  .col-qty {
    width: 112px;
  }

  .col-price {
    width: 122px;
  }

  .col-tax {
    width: 78px;
  }

  .col-amount {
    width: 132px;
  }

  .cell-center {
    text-align: center;
  }

  .cell-right {
    text-align: right;
  }

  .cell-num {
    font-variant-numeric: tabular-nums;
  }

  .cell-name {
    font-weight: 600;
    color: var(--voucher-ink);
  }

  .cell-model {
    font-family: Consolas, "Microsoft YaHei", monospace;
    font-weight: 600;
    color: var(--voucher-ink);
  }

  .cell-spec {
    color: #1f2937;
  }

  .cell-qty {
    font-variant-numeric: tabular-nums;
    white-space: nowrap;
  }

  .qty-main {
    font-size: 15px;
    font-weight: 700;
    color: var(--voucher-ink);
  }

  .cell-muted-text {
    font-size: 12.5px;
    color: var(--voucher-ink-muted);
  }

  .cell-unpriced {
    font-weight: 700;
    color: var(--voucher-stamp-red);
    background-color: rgb(198 40 40 / 7%);
  }

  .unpriced-pill {
    display: inline-block;
    padding: 0 5px;
    margin-left: 5px;
    font-size: 11px;
    font-weight: 700;
    color: var(--voucher-stamp-red);
    background-color: #fff5f5;
    border: 1px solid rgb(198 40 40 / 55%);
    border-radius: 2px;
  }

  .cell-amount {
    font-weight: 700;
    font-variant-numeric: tabular-nums;
    color: var(--voucher-ink);
  }

  .cell-empty {
    padding: 18px 10px;
    font-size: 13.5px;
    color: var(--voucher-ink-muted);
    text-align: center;
  }

  .summary-row td {
    padding: 9px 10px;
    background-color: var(--voucher-paper-head);
    border-top: 1.5px solid var(--voucher-blue);
    border-bottom: 1px solid var(--voucher-blue-line);
  }

  .summary-label {
    font-weight: 700;
    color: var(--voucher-blue-deep);
    letter-spacing: 2px;
  }

  .summary-words {
    font-size: 14px;
    color: var(--voucher-ink);
  }

  .summary-count {
    font-weight: 700;
    color: var(--voucher-blue-deep);
  }

  .summary-divider {
    margin: 0 6px;
    color: var(--voucher-blue-line);
  }

  .summary-upper-label {
    font-size: 13px;
    font-weight: 600;
    color: var(--voucher-blue-deep);
  }

  .summary-upper-value {
    font-family: "Songti SC", SimSun, STSong, "Microsoft YaHei", serif;
    font-size: 15px;
    font-weight: 700;
    color: var(--voucher-ink);
    letter-spacing: 0.5px;
  }

  .summary-qty {
    font-size: 15px;
    font-weight: 700;
    font-variant-numeric: tabular-nums;
    color: var(--voucher-ink);
  }

  .summary-dash {
    color: var(--voucher-blue-line);
  }

  .summary-total {
    font-size: 16px;
    font-weight: 700;
    font-variant-numeric: tabular-nums;
    color: var(--voucher-stamp-red);
    white-space: nowrap;
  }

  .summary-pending {
    font-size: 13px;
    font-weight: 600;
    color: var(--voucher-stamp-amber);
  }
}

/* 备注与底部签认条 */
.voucher-notes-bar {
  display: flex;
  flex-wrap: wrap;
  gap: 6px 24px;
  padding: 7px 11px;
  font-size: 13.5px;
  border-bottom: 1px solid var(--voucher-blue-line);
}

.note-line {
  display: flex;
  gap: 4px;
  align-items: baseline;
}

.note-danger {
  font-weight: 600;
  color: var(--voucher-stamp-red);
}

.voucher-sign-strip {
  display: grid;
  grid-template-columns: repeat(3, minmax(160px, 1fr));
  padding: 7px 11px;
  font-size: 13px;
  background-color: rgb(246 232 166 / 38%);
}

.sign-item {
  display: flex;
  gap: 4px;
  align-items: baseline;
}

/* 回单附件区 */
.voucher-annex {
  padding: 10px 12px;
  margin-top: 12px;
  background-color: rgb(255 252 235 / 72%);
  border: 1px dashed var(--voucher-blue-line);
  border-radius: 3px;
}

.annex-heading {
  margin-bottom: 8px;
  font-size: 12.5px;
  font-weight: 700;
  color: var(--voucher-blue-deep);
}

.annex-gallery {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
}

.annex-thumb {
  width: 176px;
  height: 112px;
  cursor: pointer;
  background-color: #fff;
  border: 1.5px solid var(--voucher-blue-line);
  border-radius: 3px;
}

@media (width <= 1080px) {
  .voucher-masthead {
    grid-template-columns: 1fr;
    text-align: center;
  }

  .masthead-left,
  .masthead-right {
    align-items: center;
    justify-content: center;
  }

  .voucher-serial-block {
    text-align: center;
  }

  .voucher-meta-grid,
  .voucher-sign-strip {
    grid-template-columns: 1fr;
  }

  .meta-cell,
  .meta-cell-span2 {
    grid-column: span 1;
    border-right: none;
  }

  .voucher-stub {
    display: none;
  }

  .voucher-body {
    padding: 14px;
  }
}
</style>
