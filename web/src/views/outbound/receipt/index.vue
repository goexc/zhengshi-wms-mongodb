<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from "vue";
import { ElMessage } from "element-plus";
import NP from "number-precision";
import {
  OutboundOrderTypes,
  OutboundPriceStatusOptions,
  ReceivableOutboundTypes,
} from "@/enums/outbound.ts";
import { Sizes, Types } from "@/utils/enum.ts";
import {
  OutboundOrder,
  OutboundOrderMaterial,
  OutboundOrdersRequest,
} from "@/api/outbound/types.ts";
import { reqOutboundOrders, reqOutboundOrders2 } from "@/api/outbound";
import { useAuthStore } from "@/store/modules/auth.ts";
import {
  DateFormat,
  TimeFormat,
  parseBeijingDateEndUnix,
  parseBeijingDateStartUnix,
} from "@/utils/time.ts";
import { amountToChineseUppercase } from "@/utils/rmb.ts";
import CustomerPageItem from "@/components/Customer/CustomerPageItem.vue";
import MaterialModelRemoteSelect from "@/components/Material/MaterialModelRemoteSelect.vue";
import FastOutbound from "@/components/Outbound/FastOutbound.vue";
import DocumentLockDialog from "@/components/Finance/DocumentLockDialog.vue";
import Dispatch from "./components/Dispatch.vue";
import DeliveryPrint from "./components/DeliveryPrint.vue";
import OrderQrCode from "./components/OrderQrCode.vue";
import Receipt from "./components/Receipt.vue";
import FinanceApprove from "./components/FinanceApprove.vue";
import Revise from "./components/Revise.vue";
import Correct from "./components/Correct.vue";
import Remove from "./components/Remove.vue";

defineOptions({ name: "OutboundReceiptVoucherView" });

const ossDomain = import.meta.env.VITE_OSS_DOMAIN as string;
const authStore = useAuthStore();

const permSet = computed(
  () => new Set((authStore.authButtonListGet || []).map((b) => b.perms)),
);
const hasPerm = (perm: string) => permSet.value.has(perm);

// 仅前端界面隐藏单价与金额（仓管/发货无财务或价格权限时不展示价格与金额）
const canViewPrice = computed(
  () =>
    hasPerm("outbound:price:view") ||
    hasPerm("outbound:order:finance_approve") ||
    hasPerm("outbound:order:revise") ||
    hasPerm("outbound:order:fast"),
);
const canDispatch = computed(
  () => hasPerm("outbound:order:dispatch") || hasPerm("outbound:order:add"),
);
const canReceipt = computed(
  () => hasPerm("outbound:order:receipt") || hasPerm("outbound:order:dispatch"),
);
const canEditDispatch = computed(() => canDispatch.value || canReceipt.value);
const canFinanceApprove = computed(
  () =>
    hasPerm("outbound:order:finance_approve") ||
    hasPerm("outbound:order:revise") ||
    hasPerm("outbound:price:view"),
);
const canFastOutbound = computed(
  () =>
    hasPerm("outbound:order:fast") ||
    hasPerm("outbound:order:finance_approve") ||
    hasPerm("outbound:order:revise"),
);

type TabKey = "dispatched" | "pending_finance" | "signed" | "all";
const activeTab = ref<TabKey>("dispatched");

const pendingReceiptCount = ref(0);
const pendingFinanceCount = ref(0);

const priceStatusOptions = OutboundPriceStatusOptions ?? [
  { label: "全部", value: "" },
  { label: "含未定价物料", value: "has_unpriced" },
  { label: "已全部定价", value: "fully_priced" },
];

const initQuery = (): OutboundOrdersRequest => ({
  page: 1,
  size: 20,
  status:
    activeTab.value === "dispatched"
      ? "已出库"
      : activeTab.value === "all"
        ? ""
        : "已签收",
  pending_finance: activeTab.value === "pending_finance" ? 1 : 0,
  type: "",
  price_status: "",
  code: "",
  model: "",
  customer_id: "",
  operating_entity_id: "",
  start_time: 0,
  end_time: 0,
});

const initReceipt = (): OutboundOrder => ({
  id: "",
  code: "",
  type: "销售出库",
  status: "已出库",
  total_amount: 0,
  customer_id: "",
  customer_name: "",
  operating_entity_id: "",
  operating_entity_name: "",
  operating_entity_short_name: "",
  carrier_cost: 0,
  other_cost: 0,
  departure_time: 0,
  receipt_time: 0,
  materials: [],
  annex: [],
  remark: "",
});

const form = ref<OutboundOrdersRequest>(initQuery());
const receiptStartDate = ref<string>("");
const receiptEndDate = ref<string>("");
const total = ref<number>(0);
const loading = ref<boolean>(false);
const receipts = ref<OutboundOrder[]>([]);
const currentOrder = ref<OutboundOrder>(initReceipt());
let listRequest = 0;

onBeforeUnmount(() => {
  listRequest++;
});

const refreshBadges = async () => {
  try {
    const [r1, r2] = await Promise.all([
      reqOutboundOrders({
        page: 1,
        size: 5,
        status: "已出库",
        type: "",
        code: "",
        model: "",
        customer_id: "",
      }),
      reqOutboundOrders({
        page: 1,
        size: 5,
        status: "已签收",
        pending_finance: 1,
        type: "",
        code: "",
        model: "",
        customer_id: "",
      }),
    ]);
    if (r1?.code === 200) pendingReceiptCount.value = r1.data?.total || 0;
    if (r2?.code === 200) pendingFinanceCount.value = r2.data?.total || 0;
  } catch {
    // 忽略角标刷新失败
  }
};

const getReceipts = async () => {
  const startUnix = parseBeijingDateStartUnix(receiptStartDate.value);
  const endUnix = parseBeijingDateEndUnix(receiptEndDate.value);
  if (startUnix > 0 && endUnix > 0 && startUnix > endUnix) {
    ElMessage.warning("签收开始日期不能晚于签收结束日期");
    return;
  }
  const reqId = ++listRequest;
  loading.value = true;
  try {
    const params: OutboundOrdersRequest = {
      ...form.value,
      start_time: startUnix,
      end_time: endUnix,
    };
    const res = await reqOutboundOrders2(params);
    if (reqId !== listRequest) return;
    if (res.code === 200) {
      receipts.value = res.data.list || [];
      total.value = res.data.total || 0;
    } else {
      ElMessage.error(res.msg);
    }
  } catch {
    if (reqId === listRequest) {
      ElMessage.error("出库单列表刷新失败，请重新查询");
    }
  } finally {
    if (reqId === listRequest) loading.value = false;
  }
  void refreshBadges();
};

const switchTab = async (tab: TabKey) => {
  activeTab.value = tab;
  receiptStartDate.value = "";
  receiptEndDate.value = "";
  form.value = initQuery();
  await getReceipts();
};

const reset = async () => {
  receiptStartDate.value = "";
  receiptEndDate.value = "";
  form.value = initQuery();
  await getReceipts();
};

const handleSearch = async () => {
  form.value.page = 1;
  await getReceipts();
};

// 弹窗调度
type ActionKey =
  | ""
  | "dispatch"
  | "edit_dispatch"
  | "print"
  | "qrcode"
  | "receipt"
  | "finance_approve"
  | "revise"
  | "correct"
  | "lock"
  | "remove";

const visible = ref(false);
const title = ref("");
const action = ref<ActionKey>("");
const dialogWidth = ref<string>("1200px");
const removeSubmitting = ref(false);
const lockMode = ref<"lock" | "unlock">("lock");

const openDispatchCreate = () => {
  currentOrder.value = initReceipt();
  action.value = "dispatch";
  title.value = "极速开单（无单价 · 直达待签收）";
  dialogWidth.value = "min(1380px, calc(100vw - 32px))";
  visible.value = true;
};

const openDispatchEdit = (item: OutboundOrder) => {
  currentOrder.value = item;
  action.value = "edit_dispatch";
  title.value = `修改未签收送货单：${item.code}`;
  dialogWidth.value = "min(1380px, calc(100vw - 32px))";
  visible.value = true;
};

const openPrint = (item: OutboundOrder) => {
  currentOrder.value = item;
  action.value = "print";
  title.value = `打印 A5 送货单：${item.code}`;
  dialogWidth.value = "min(1020px, calc(100vw - 32px))";
  visible.value = true;
};

const openQrCode = (item: OutboundOrder) => {
  currentOrder.value = item;
  action.value = "qrcode";
  title.value = `单号二维码：${item.code}`;
  dialogWidth.value = "380px";
  visible.value = true;
};

const openReceipt = (item: OutboundOrder) => {
  currentOrder.value = item;
  action.value = "receipt";
  title.value = `现场签收：${item.code}`;
  dialogWidth.value = "min(1040px, calc(100vw - 32px))";
  visible.value = true;
};

const openFinanceApprove = (item: OutboundOrder) => {
  currentOrder.value = item;
  action.value = "finance_approve";
  title.value = `财务核价入账（左图右表）：${item.code}`;
  dialogWidth.value = "min(1480px, calc(100vw - 24px))";
  visible.value = true;
};

const openRevise = (item: OutboundOrder) => {
  currentOrder.value = item;
  action.value = "revise";
  title.value = `修改单价：${item.code}`;
  dialogWidth.value = "min(1180px, calc(100vw - 32px))";
  visible.value = true;
};

const openCorrect = (item: OutboundOrder) => {
  currentOrder.value = item;
  action.value = "correct";
  title.value = `原单修正：${item.code}`;
  dialogWidth.value = "min(1080px, calc(100vw - 32px))";
  visible.value = true;
};

const openLock = (item: OutboundOrder, mode: "lock" | "unlock") => {
  currentOrder.value = item;
  lockMode.value = mode;
  action.value = "lock";
  title.value =
    mode === "lock" ? `锁定出库单：${item.code}` : `解锁出库单：${item.code}`;
  dialogWidth.value = "520px";
  visible.value = true;
};

const openRemove = (item: OutboundOrder) => {
  currentOrder.value = item;
  action.value = "remove";
  title.value = "删除出库单";
  dialogWidth.value = "min(960px, calc(100vw - 32px))";
  removeSubmitting.value = false;
  visible.value = true;
};

const handleDispatchSuccess = async (payload: {
  code: string;
  print: boolean;
}) => {
  visible.value = false;
  await getReceipts();
  if (payload.print) {
    const found = receipts.value.find((r) => r.code === payload.code);
    if (found) {
      openPrint(found);
      return;
    }
    const res = await reqOutboundOrders2({
      page: 1,
      size: 5,
      status: "",
      type: "",
      code: payload.code,
      model: "",
      customer_id: "",
    });
    const target =
      res.code === 200
        ? (res.data.list || []).find((r) => r.code === payload.code)
        : undefined;
    if (target) openPrint(target);
  }
};

const handleSuccess = async () => {
  visible.value = false;
  await getReceipts();
};

const handleRemoveSuccess = () => {
  const remaining = receipts.value.filter(
    (item) => item.id !== currentOrder.value.id,
  );
  total.value = Math.max(
    0,
    total.value - (receipts.value.length - remaining.length),
  );
  receipts.value = remaining;
  visible.value = false;
  void getReceipts();
};

// 单据计算与格式化
const isReceivableOrder = (item: OutboundOrder) =>
  ReceivableOutboundTypes.includes(item.type);

const hasUnpricedMaterial = (
  item: Pick<OutboundOrder, "type" | "materials" | "unpriced_line_count">,
) => {
  if (!ReceivableOutboundTypes.includes(item.type)) return false;
  if (Array.isArray(item.materials) && item.materials.length > 0) {
    return item.materials.some((m) => Number(m.price || 0) <= 0);
  }
  return Number(item.unpriced_line_count || 0) > 0;
};

const sortedMaterials = (item: OutboundOrder): OutboundOrderMaterial[] => {
  if (!Array.isArray(item.materials)) return [];
  return [...item.materials].sort((a, b) => (a.index || 0) - (b.index || 0));
};

const sumQty = (rows?: { quantity?: number }[]) =>
  NP.strip(
    (rows || []).reduce((acc, m) => NP.plus(acc, Number(m.quantity || 0)), 0),
  );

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

const lineAmount = (row: OutboundOrderMaterial): number =>
  NP.times(Number(row.quantity || 0), Number(row.price || 0));

const originalDispatchQty = (
  item: OutboundOrder,
  row: OutboundOrderMaterial,
): number | null => {
  if (!item.delivery_changed || !Array.isArray(item.dispatch_materials)) {
    return null;
  }
  const snap = item.dispatch_materials.find(
    (s) => s.material_id === row.material_id,
  );
  if (!snap) return -1; // 现场新增
  if (NP.strip(snap.quantity) !== NP.strip(row.quantity)) {
    return snap.quantity;
  }
  return null;
};

const stampInfo = (
  item: OutboundOrder,
): { text: string; tone: "verified" | "review" | "pending" | "rejected" } => {
  if (item.status === "已签收") {
    if (item.finance_status === "pending_review" || hasUnpricedMaterial(item)) {
      return { text: "待财务核价", tone: "review" };
    }
    return { text: "已签收·已核验", tone: "verified" };
  }
  if (item.reject_reason) {
    return { text: "财务退回重签", tone: "rejected" };
  }
  return { text: "已出库·待签收", tone: "pending" };
};

const lockFlagLabel = (f: string) =>
  ({ reconciled: "已对账", invoiced: "已开票", paid: "已回款" })[f] || f;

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
  if (canFinanceApprove.value && !hasPerm("outbound:order:dispatch")) {
    activeTab.value = "pending_finance";
    form.value = initQuery();
  }
  await getReceipts();
});
</script>

<template>
  <div class="outbound-voucher-page">
    <!-- 4 个核心工作队列 -->
    <el-tabs
      v-model="activeTab"
      type="card"
      class="status-tabs"
      @tab-change="(val: any) => switchTab(val)"
    >
      <el-tab-pane name="dispatched">
        <template #label>
          <span class="tab-label">
            待签收（已出库）
            <el-tag
              v-if="pendingReceiptCount > 0"
              size="small"
              type="warning"
              effect="dark"
              round
            >
              {{ pendingReceiptCount }}
            </el-tag>
          </span>
        </template>
      </el-tab-pane>
      <el-tab-pane v-if="canFinanceApprove" name="pending_finance">
        <template #label>
          <span class="tab-label">
            待核价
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
      <el-tab-pane name="signed" label="已签收" />
      <el-tab-pane name="all" label="全部单据" />
    </el-tabs>

    <el-card shadow="never">
      <!-- 顶部主操作栏 -->
      <div class="action-bar">
        <div class="action-left">
          <el-button
            v-if="canDispatch"
            type="success"
            icon="DocumentAdd"
            size="default"
            @click="openDispatchCreate"
          >
            极速开单
          </el-button>
          <FastOutbound v-if="canFastOutbound" @success="getReceipts" />
        </div>
        <div class="action-hint">
          黄联纸单凭证视图：完整展开出库单明细、大写金额与单号二维码，支持扫码查单、改单、签收与核价入账
        </div>
      </div>

      <!-- 查询筛选栏 -->
      <el-form
        v-auth="'outbound:order:list'"
        inline
        size="default"
        class="search-form"
        @submit.prevent="handleSearch"
      >
        <el-form-item label="出库类型">
          <el-radio-group v-model="form.type" @change="handleSearch">
            <el-radio-button value="">全部</el-radio-button>
            <el-radio-button
              v-for="t in OutboundOrderTypes"
              :key="t"
              :value="t"
            >
              {{ t }}
            </el-radio-button>
          </el-radio-group>
        </el-form-item>
        <el-form-item
          v-if="canViewPrice && activeTab !== 'dispatched'"
          label="定价状态"
        >
          <el-radio-group v-model="form.price_status" @change="handleSearch">
            <el-radio-button
              v-for="item in priceStatusOptions"
              :key="item.value"
              :value="item.value"
            >
              {{ item.label }}
            </el-radio-button>
          </el-radio-group>
        </el-form-item>
        <el-form-item label="单号">
          <el-input
            v-model.trim="form.code"
            clearable
            placeholder="送货单号"
            style="width: 170px"
          />
        </el-form-item>
        <el-form-item label="型号">
          <MaterialModelRemoteSelect v-model="form.model" />
        </el-form-item>
        <CustomerPageItem :form="form" />
        <el-form-item label="我方主体">
          <OperatingEntitySelect
            v-model="form.operating_entity_id"
            status="all"
            placeholder="全部经营主体"
            width="180px"
            @change="handleSearch"
          />
        </el-form-item>
        <el-form-item label="签收开始日期">
          <el-date-picker
            v-model="receiptStartDate"
            type="date"
            value-format="YYYY-MM-DD"
            placeholder="选择开始日期"
            clearable
            style="width: 160px"
            @change="handleSearch"
          />
        </el-form-item>
        <el-form-item label="签收结束日期">
          <el-date-picker
            v-model="receiptEndDate"
            type="date"
            value-format="YYYY-MM-DD"
            placeholder="选择结束日期"
            clearable
            style="width: 160px"
            @change="handleSearch"
          />
        </el-form-item>
        <el-form-item>
          <perms-button
            perms="outbound:order:list"
            :type="Types.primary"
            :size="Sizes.default"
            :plain="true"
            native-type="submit"
          />
          <perms-button
            perms="outbound:order:list"
            :type="Types.empty"
            :size="Sizes.default"
            :plain="true"
            icon="Refresh"
            text="重置"
            @click="reset"
          />
        </el-form-item>
      </el-form>

      <!-- 顶部分页 -->
      <div class="pager-bar pager-bar-top">
        <el-pagination
          v-model:current-page="form.page"
          v-model:page-size="form.size"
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

      <!-- 经典黄底蓝线黑字 · 出库纸单列表 -->
      <div v-loading="loading" class="voucher-list">
        <el-empty
          v-if="!loading && receipts.length === 0"
          description="当前视图暂无出库单"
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
                v-if="item.delivery_has_mark"
                size="small"
                type="danger"
                effect="dark"
              >
                纸单有涂改
              </el-tag>
              <el-tag
                v-else-if="item.delivery_changed"
                size="small"
                type="warning"
                effect="dark"
              >
                现场有改数
              </el-tag>
              <el-tag
                v-if="canViewPrice && hasUnpricedMaterial(item)"
                size="small"
                type="danger"
                effect="plain"
              >
                含未定价产品{{
                  item.unpriced_line_count
                    ? `（${item.unpriced_line_count} 项）`
                    : ""
                }}
              </el-tag>
              <el-tag
                v-if="item.reject_reason"
                size="small"
                type="danger"
                effect="plain"
              >
                退回原因：{{ item.reject_reason }}
              </el-tag>
              <template v-if="canViewPrice && item.lock_flags?.length">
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
            </div>

            <div class="voucher-toolbar-actions">
              <el-button
                size="small"
                plain
                icon="Printer"
                @click="openPrint(item)"
              >
                打印 A5
              </el-button>
              <el-button size="small" plain @click="openQrCode(item)">
                放大二维码
              </el-button>

              <!-- 已出库（待签收）操作 -->
              <template v-if="item.status === '已出库'">
                <el-button
                  v-if="canEditDispatch && !item.inventory_deducted"
                  size="small"
                  type="primary"
                  plain
                  @click="openDispatchEdit(item)"
                >
                  修改单据
                </el-button>
                <el-button
                  v-if="canReceipt"
                  size="small"
                  type="success"
                  @click="openReceipt(item)"
                >
                  现场签收
                </el-button>
              </template>

              <!-- 已签收操作 -->
              <template v-else-if="item.status === '已签收'">
                <el-button
                  v-if="
                    canFinanceApprove &&
                    (item.finance_status === 'pending_review' ||
                      hasUnpricedMaterial(item))
                  "
                  size="small"
                  type="primary"
                  @click="openFinanceApprove(item)"
                >
                  核价入账
                </el-button>
                <el-button
                  v-else-if="canFinanceApprove"
                  size="small"
                  type="primary"
                  plain
                  @click="openRevise(item)"
                >
                  调整单价
                </el-button>
                <el-button
                  v-if="canFinanceApprove && !item.inventory_deducted"
                  size="small"
                  plain
                  @click="openCorrect(item)"
                >
                  原单修正
                </el-button>
                <el-button
                  v-if="canFinanceApprove && !item.lock_flags?.length"
                  size="small"
                  type="warning"
                  plain
                  @click="openLock(item, 'lock')"
                >
                  锁定
                </el-button>
                <el-button
                  v-else-if="canFinanceApprove"
                  size="small"
                  type="info"
                  plain
                  @click="openLock(item, 'unlock')"
                >
                  解锁
                </el-button>
              </template>

              <perms-button
                perms="outbound:order:delete"
                :type="Types.danger"
                :size="Sizes.small"
                :plain="true"
                @action="openRemove(item)"
              />
            </div>
          </div>

          <!-- 纸质出库单本体（暖黄联底 + 蓝线表格 + 碳黑文字） -->
          <div class="voucher-body">
            <div class="voucher-main">
              <!-- 单据抬头区 -->
              <header class="voucher-masthead">
                <div class="masthead-left">
                  <div class="masthead-badges">
                    <span class="paper-chip paper-chip-blue">{{
                      item.type || "出库单"
                    }}</span>
                    <span
                      v-if="canViewPrice"
                      class="paper-chip"
                      :class="
                        item.tax_mode === 'tax_excluded'
                          ? 'paper-chip-muted'
                          : 'paper-chip-blue'
                      "
                    >
                      {{ item.tax_mode === "tax_excluded" ? "未税" : "含税" }}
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
                  <h2 class="voucher-title">出 库 单</h2>
                  <div class="voucher-subtitle">
                    {{
                      canViewPrice
                        ? "销货发货凭证 · 财务核验联"
                        : "仓库发货凭证 · 无价随货联"
                    }}
                  </div>
                </div>

                <div class="masthead-right">
                  <div class="voucher-serial-block">
                    <div class="serial-label">单据编号</div>
                    <div class="serial-code">No. {{ item.code }}</div>
                  </div>
                  <button
                    type="button"
                    class="voucher-qr-btn"
                    title="点击放大单号二维码"
                    @click="openQrCode(item)"
                  >
                    <OrderQrCode
                      :code="item.code"
                      :size="64"
                      :show-caption="false"
                    />
                    <span class="voucher-qr-cap">扫码查单</span>
                  </button>
                </div>
              </header>

              <!-- 蓝线表头元数据区 -->
              <div class="voucher-frame">
                <div class="voucher-meta-grid">
                  <div class="meta-cell meta-cell-customer">
                    <span class="meta-label">购货单位（客户）：</span>
                    <span class="meta-value meta-value-strong">{{
                      item.customer_name || "-"
                    }}</span>
                  </div>
                  <div class="meta-cell">
                    <span class="meta-label">出库日期：</span>
                    <span class="meta-value meta-num">{{
                      item.departure_time
                        ? DateFormat(item.departure_time)
                        : "-"
                    }}</span>
                  </div>
                  <div class="meta-cell">
                    <span class="meta-label">签收日期：</span>
                    <span
                      class="meta-value meta-num"
                      :class="{ 'meta-pending': !item.receipt_time }"
                    >
                      {{
                        item.receipt_time
                          ? DateFormat(item.receipt_time)
                          : "待签收"
                      }}
                    </span>
                  </div>

                  <div class="meta-cell">
                    <span class="meta-label">我方交易主体：</span>
                    <span class="meta-value" :title="item.operating_entity_name || ''">
                      {{ item.operating_entity_short_name || item.operating_entity_name || "-" }}
                    </span>
                  </div>
                  <div class="meta-cell">
                    <span class="meta-label">承运商：</span>
                    <span class="meta-value">{{
                      item.carrier_name || "-"
                    }}</span>
                  </div>
                  <template v-if="canViewPrice">
                    <div class="meta-cell">
                      <span class="meta-label">运费 / 其他费用：</span>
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
                    <span class="meta-label">单据状态：</span>
                    <span class="meta-value meta-value-strong">{{
                      item.status
                    }}</span>
                    <span
                      v-if="item.status === '已签收'"
                      class="meta-sub-status"
                    >
                      （{{
                        item.finance_status === "pending_review"
                          ? "待财务核价"
                          : hasUnpricedMaterial(item)
                            ? "含未定价项"
                            : "财务已核验"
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
                        <th class="col-name">产品名称</th>
                        <th class="col-model">型号</th>
                        <th class="col-spec">规格</th>
                        <th class="col-unit">单位</th>
                        <th class="col-qty">数量</th>
                        <th v-if="canViewPrice" class="col-price">单价(元)</th>
                        <th v-if="canViewPrice" class="col-amount">金额(元)</th>
                      </tr>
                    </thead>
                    <tbody>
                      <tr v-if="sortedMaterials(item).length === 0">
                        <td
                          :colspan="canViewPrice ? 8 : 6"
                          class="cell-empty"
                        >
                          暂无发货物料明细
                        </td>
                      </tr>
                      <tr
                        v-for="(row, idx) in sortedMaterials(item)"
                        :key="row.id || `${row.material_id}-${idx}`"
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
                            formatQty(row.quantity)
                          }}</span>
                          <span
                            v-if="originalDispatchQty(item, row) === -1"
                            class="qty-diff qty-diff-added"
                          >
                            现场新增
                          </span>
                          <span
                            v-else-if="originalDispatchQty(item, row) !== null"
                            class="qty-diff"
                          >
                            原发 {{ formatQty(originalDispatchQty(item, row)!) }}
                          </span>
                        </td>
                        <td
                          v-if="canViewPrice"
                          class="cell-right cell-num"
                          :class="{
                            'cell-unpriced':
                              isReceivableOrder(item) &&
                              Number(row.price || 0) <= 0,
                          }"
                        >
                          <span>{{ formatUnitPrice(row.price) }}</span>
                          <span
                            v-if="
                              isReceivableOrder(item) &&
                              Number(row.price || 0) <= 0
                            "
                            class="unpriced-pill"
                          >
                            未定价
                          </span>
                        </td>
                        <td
                          v-if="canViewPrice"
                          class="cell-right cell-amount"
                        >
                          {{ formatMoney(lineAmount(row)) }}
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
                          <template v-if="canViewPrice">
                            <span class="summary-divider">｜</span>
                            <span class="summary-upper-label">大写金额：</span>
                            <span class="summary-upper-value">
                              人民币{{
                                amountToChineseUppercase(item.total_amount)
                              }}
                            </span>
                          </template>
                        </td>
                        <td class="cell-right summary-qty">
                          {{ formatQty(sumQty(item.materials)) }}
                        </td>
                        <td
                          v-if="canViewPrice"
                          class="cell-center summary-dash"
                        >
                          —
                        </td>
                        <td
                          v-if="canViewPrice"
                          class="cell-right summary-total"
                        >
                          ¥{{ formatMoney(item.total_amount) }}
                        </td>
                      </tr>
                    </tfoot>
                  </table>
                </div>

                <!-- 纸单底部备注与签认信息栏 -->
                <div class="voucher-notes-bar">
                  <div class="note-line">
                    <span class="meta-label">开单备注：</span>
                    <span class="meta-value">{{ item.remark || "无" }}</span>
                  </div>
                  <div v-if="item.delivery_remark" class="note-line">
                    <span class="meta-label">现场交付说明：</span>
                    <span class="meta-value note-highlight">{{
                      item.delivery_remark
                    }}</span>
                  </div>
                </div>

                <footer class="voucher-sign-strip">
                  <div class="sign-item">
                    <span class="meta-label">制单 / 开单人：</span>
                    <span class="meta-value">{{
                      item.creator_name || "—"
                    }}</span>
                  </div>
                  <div class="sign-item">
                    <span class="meta-label">签收提交：</span>
                    <span class="meta-value">{{
                      item.delivered_by || "—"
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

              <!-- 签字回单照片区 -->
              <section
                v-if="item.annex && item.annex.length > 0"
                class="voucher-annex"
              >
                <div class="annex-heading">
                  签收回单附件（{{ item.annex.length }} 张，点击查看大图）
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
                  ? "黄联 · 仓库出库 / 财务核验凭证"
                  : "黄联 · 仓库发货 / 现场签收凭证"
              }}
            </aside>
          </div>
        </article>
      </div>

      <!-- 底部分页 -->
      <div class="pager-bar pager-bar-bottom">
        <el-pagination
          v-model:current-page="form.page"
          v-model:page-size="form.size"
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

    <!-- 业务弹窗 -->
    <el-dialog
      v-model="visible"
      :title="title"
      draggable
      destroy-on-close
      :close-on-click-modal="false"
      :show-close="action !== 'remove' || !removeSubmitting"
      :close-on-press-escape="action !== 'remove' || !removeSubmitting"
      align-center
      :width="dialogWidth"
    >
      <Dispatch
        v-if="visible && (action === 'dispatch' || action === 'edit_dispatch')"
        :order="action === 'edit_dispatch' ? currentOrder : null"
        @cancel="visible = false"
        @success="handleDispatchSuccess"
      />
      <DeliveryPrint
        v-if="visible && action === 'print'"
        :order="currentOrder"
        @close="visible = false"
      />
      <div v-if="visible && action === 'qrcode'" class="qr-dialog-body">
        <OrderQrCode
          :code="currentOrder.code"
          :customer-name="currentOrder.customer_name"
          :status="currentOrder.status"
          :size="220"
        />
        <div class="qr-dialog-actions">
          <el-button @click="visible = false">关闭</el-button>
          <el-button
            type="primary"
            icon="Printer"
            @click="openPrint(currentOrder)"
          >
            打印 A5 送货单
          </el-button>
        </div>
      </div>
      <Receipt
        v-if="visible && action === 'receipt'"
        :order="currentOrder"
        @cancel="visible = false"
        @success="handleSuccess"
      />
      <FinanceApprove
        v-if="visible && action === 'finance_approve'"
        :order="currentOrder"
        @cancel="visible = false"
        @success="handleSuccess"
      />
      <Revise
        v-if="visible && action === 'revise'"
        :code="currentOrder.code"
        :customer_id="currentOrder.customer_id"
        @cancel="visible = false"
        @success="handleSuccess"
      />
      <Correct
        v-if="visible && action === 'correct'"
        :order="currentOrder"
        @cancel="visible = false"
        @success="handleSuccess"
      />
      <DocumentLockDialog
        v-if="visible && action === 'lock'"
        doc-type="outbound"
        :ids="[currentOrder.id]"
        :codes="[currentOrder.code]"
        :mode="lockMode"
        @cancel="visible = false"
        @success="handleSuccess"
      />
      <Remove
        v-if="visible && action === 'remove'"
        :id="currentOrder.id"
        :code="currentOrder.code"
        @busy="removeSubmitting = $event"
        @cancel="visible = false"
        @success="handleRemoveSuccess"
        @missing="handleRemoveSuccess"
      />
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.outbound-voucher-page {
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

/* 单张纸质黄联出库单外框 */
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

.paper-chip-blue {
  color: var(--voucher-blue-deep);
  background-color: rgb(27 86 168 / 8%);
  border: 1px solid rgb(27 86 168 / 42%);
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

.voucher-qr-btn {
  display: inline-flex;
  flex-direction: column;
  align-items: center;
  padding: 4px 4px 2px;
  cursor: pointer;
  background: #fff;
  border: 1px solid var(--voucher-blue-line);
  border-radius: 3px;
  transition:
    transform 0.15s ease,
    box-shadow 0.15s ease;

  &:hover {
    box-shadow: 0 4px 10px rgb(27 86 168 / 20%);
    transform: translateY(-1px);
  }

  :deep(.order-qr-frame) {
    padding: 0;
    border: none;
    border-radius: 0;
  }
}

.voucher-qr-cap {
  margin-top: 2px;
  font-size: 10px;
  font-weight: 600;
  line-height: 1.2;
  color: var(--voucher-blue-deep);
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
    width: 118px;
  }

  .col-price {
    width: 126px;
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

  .qty-diff {
    display: inline-block;
    padding: 0 5px;
    margin-left: 5px;
    font-size: 11px;
    font-weight: 600;
    color: var(--voucher-stamp-amber);
    background-color: rgb(180 83 9 / 12%);
    border: 1px solid rgb(180 83 9 / 32%);
    border-radius: 2px;
  }

  .qty-diff-added {
    color: var(--voucher-blue-deep);
    background-color: rgb(27 86 168 / 10%);
    border-color: rgb(27 86 168 / 35%);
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

.note-highlight {
  font-weight: 600;
  color: var(--voucher-stamp-amber);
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

.qr-dialog-body {
  display: flex;
  flex-direction: column;
  align-items: center;
  padding: 8px 0 4px;
}

.qr-dialog-actions {
  display: flex;
  gap: 10px;
  margin-top: 16px;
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
