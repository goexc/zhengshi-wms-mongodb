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
  OutboundOrdersRequest,
} from "@/api/outbound/types.ts";
import {
  reqOutboundOrderMaterials,
  reqOutboundOrders,
  reqOutboundOrders2,
} from "@/api/outbound";
import { useAuthStore } from "@/store/modules/auth.ts";
import { DateFormat } from "@/utils/time.ts";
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

const ossDomain = import.meta.env.VITE_OSS_DOMAIN as string;
const authStore = useAuthStore();

const permSet = computed(
  () => new Set((authStore.authButtonListGet || []).map((b) => b.perms)),
);
const hasPerm = (perm: string) => permSet.value.has(perm);

// 仅前端界面隐藏单价与金额（仓管/发货无财务或价格权限时不展示价格与金额列）
const canViewPrice = computed(
  () =>
    hasPerm("outbound:price:view") ||
    hasPerm("outbound:order:finance_approve") ||
    hasPerm("outbound:order:revise") ||
    hasPerm("outbound:order:fast"),
);
const canDispatch = computed(
  () =>
    hasPerm("outbound:order:dispatch") ||
    hasPerm("outbound:order:add") ||
    hasPerm("outbound:order:list"),
);
const canReceipt = computed(
  () => hasPerm("outbound:order:receipt") || hasPerm("outbound:order:dispatch"),
);
// 未最终签收（已出库）单据允许仓管及发货人员随时修正
const canEditDispatch = computed(() => canDispatch.value || canReceipt.value);
const canFinanceApprove = computed(
  () =>
    hasPerm("outbound:order:finance_approve") ||
    hasPerm("outbound:order:revise") ||
    hasPerm("outbound:price:view"),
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
  status: activeTab.value === "dispatched" ? "已出库" : activeTab.value === "all" ? "" : "已签收",
  pending_finance: activeTab.value === "pending_finance" ? 1 : 0,
  type: "",
  price_status: "",
  code: "",
  model: "",
  customer_id: "",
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
  carrier_cost: 0,
  other_cost: 0,
  departure_time: 0,
  receipt_time: 0,
  materials: [],
  annex: [],
  remark: "",
});

const form = ref<OutboundOrdersRequest>(initQuery());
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
    // 忽略角标刷新失败，避免干扰主列表
  }
};

const getReceipts = async () => {
  const reqId = ++listRequest;
  loading.value = true;
  try {
    const res = await reqOutboundOrders2({ ...form.value });
    if (reqId !== listRequest) return;
    if (res.code === 200) {
      receipts.value = res.data.list || [];
      total.value = res.data.total || 0;
    } else {
      ElMessage.error(res.msg);
    }
  } catch {
    if (reqId === listRequest) ElMessage.error("出库单列表刷新失败，请重新查询");
  } finally {
    if (reqId === listRequest) loading.value = false;
  }
  void refreshBadges();
};

const switchTab = async (tab: TabKey) => {
  activeTab.value = tab;
  form.value = initQuery();
  await getReceipts();
};

const reset = async () => {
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
  title.value = mode === "lock" ? `锁定出库单：${item.code}` : `解锁出库单：${item.code}`;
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
const remove = openRemove;

const handleDispatchSuccess = async (payload: { code: string; print: boolean }) => {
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
    const target = res.code === 200 ? (res.data.list || []).find((r) => r.code === payload.code) : undefined;
    if (target) openPrint(target);
  }
};

const handleSuccess = async () => {
  visible.value = false;
  await getReceipts();
};

const handleRemoveSuccess = () => {
  const remaining = receipts.value.filter((item) => item.id !== currentOrder.value.id);
  total.value = Math.max(0, total.value - (receipts.value.length - remaining.length));
  receipts.value = remaining;
  visible.value = false;
  void getReceipts();
};

const handleExpandChange = async (row: OutboundOrder, rows: OutboundOrder[]) => {
  if (rows.length === 0 || (row.materials && row.materials.length > 0)) return;
  const res = await reqOutboundOrderMaterials({ order_code: row.code });
  if (res.code === 200) row.materials = res.data || [];
};

const sumQty = (rows?: { quantity?: number }[]) =>
  NP.strip((rows || []).reduce((acc, m) => NP.plus(acc, m.quantity || 0), 0));

const hasUnpricedMaterial = (order: Pick<OutboundOrder, "type" | "materials" | "unpriced_line_count">) => {
  if (!ReceivableOutboundTypes.includes(order.type)) return false;
  if (Array.isArray(order.materials) && order.materials.length > 0) {
    return order.materials.some((m) => Number(m.price || 0) <= 0);
  }
  return Number(order.unpriced_line_count || 0) > 0;
};

const lockFlagLabel = (f: string) => ({ reconciled: "已对账", invoiced: "已开票", paid: "已回款" }[f] || f);
const annexUrl = (key: string) => (/^https?:\/\//i.test(key) ? key : `${ossDomain}${key.replace(/^\/+/, "")}`);

const statusTagType = (status: string) => (status === "已签收" ? "success" : "warning");

onMounted(async () => {
  // 财务人员默认优先看到「待核价」，仓管人员默认看到「待签收」
  if (canFinanceApprove.value && !hasPerm("outbound:order:dispatch")) {
    activeTab.value = "pending_finance";
    form.value = initQuery();
  }
  await getReceipts();
});
</script>

<template>
  <div class="outbound-page">
    <!-- 精简 4 个核心工作视图 -->
    <el-tabs v-model="activeTab" type="card" class="status-tabs" @tab-change="(val: any) => switchTab(val)">
      <el-tab-pane name="dispatched">
        <template #label>
          <span class="tab-label">
            待签收（已出库）
            <el-tag v-if="pendingReceiptCount > 0" size="small" type="warning" effect="dark" round>{{ pendingReceiptCount }}</el-tag>
          </span>
        </template>
      </el-tab-pane>
      <el-tab-pane v-if="canFinanceApprove" name="pending_finance">
        <template #label>
          <span class="tab-label">
            待核价
            <el-tag v-if="pendingFinanceCount > 0" size="small" type="danger" effect="dark" round>{{ pendingFinanceCount }}</el-tag>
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
          <FastOutbound v-if="canViewPrice" @success="getReceipts" />
        </div>
        <div class="action-hint">
          仓库发货用【极速开单】打印无价带码送货单 → 交货后三端【签收】传回单 → 财务在【待核价】左图右表核价入账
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
            <el-radio-button v-for="t in OutboundOrderTypes" :key="t" :value="t">{{ t }}</el-radio-button>
          </el-radio-group>
        </el-form-item>
        <el-form-item v-if="canViewPrice && activeTab !== 'dispatched'" label="定价状态">
          <el-radio-group v-model="form.price_status" @change="handleSearch">
            <el-radio-button v-for="item in priceStatusOptions" :key="item.value" :value="item.value">
              {{ item.label }}
            </el-radio-button>
          </el-radio-group>
        </el-form-item>
        <el-form-item label="单号">
          <el-input v-model.trim="form.code" clearable placeholder="送货单号" style="width: 170px" />
        </el-form-item>
        <el-form-item label="型号">
          <MaterialModelRemoteSelect v-model="form.model" />
        </el-form-item>
        <CustomerPageItem :form="form" />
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

      <!-- 单据列表 -->
      <el-table
        v-loading="loading"
        border
        stripe
        size="default"
        :data="receipts"
        row-key="id"
        @expand-change="handleExpandChange"
      >
        <template #empty>
          <el-empty description="当前视图暂无出库单" />
        </template>
        <el-table-column type="expand">
          <template #default="{ row }">
            <div class="expand-box">
              <div class="expand-table-wrap">
                <el-table :data="row.materials || []" size="small" border>
                  <el-table-column label="序" prop="index" width="54" align="center" />
                  <el-table-column label="型号" prop="model" min-width="140" />
                  <el-table-column label="物料名称" prop="name" min-width="150" />
                  <el-table-column label="规格" prop="specification" min-width="130" />
                  <el-table-column label="数量" width="120" align="center">
                    <template #default="{ row: m }">
                      <b>{{ m.quantity }}</b> {{ m.unit }}
                    </template>
                  </el-table-column>
                  <el-table-column v-if="canViewPrice" label="单价" prop="price" width="110" align="right" />
                  <el-table-column v-if="canViewPrice" label="小计" width="120" align="right">
                    <template #default="{ row: m }">
                      ¥{{ NP.times(Number(m.price || 0), Number(m.quantity || 0)).toFixed(2) }}
                    </template>
                  </el-table-column>
                </el-table>
              </div>
              <div class="expand-qr-panel">
                <OrderQrCode
                  :code="row.code"
                  :customer-name="row.customer_name"
                  :status="row.status"
                  :size="118"
                />
                <el-button
                  size="small"
                  type="primary"
                  plain
                  icon="Printer"
                  class="mt-2"
                  @click="openPrint(row)"
                >
                  打印 A5 送货单
                </el-button>
              </div>
            </div>
          </template>
        </el-table-column>

        <el-table-column prop="code" label="送货单号" min-width="205">
          <template #default="{ row }">
            <div class="code-cell">
              <div class="code-line">
                <el-text tag="b">{{ row.code }}</el-text>
                <el-button
                  size="small"
                  link
                  type="primary"
                  class="qr-link-btn"
                  @click.stop="openQrCode(row)"
                >
                  二维码
                </el-button>
              </div>
              <div class="flag-row">
                <el-tag v-if="row.delivery_has_mark" size="small" type="danger">纸单有涂改</el-tag>
                <el-tag v-else-if="row.delivery_changed" size="small" type="warning">现场有改数</el-tag>
                <el-tag v-if="row.reject_reason" size="small" type="danger" effect="plain">
                  退回：{{ row.reject_reason }}
                </el-tag>
              </div>
            </div>
          </template>
        </el-table-column>

        <el-table-column label="状态与进度" width="150" align="center">
          <template #default="{ row }">
            <el-tag :type="statusTagType(row.status)" size="default">{{ row.status }}</el-tag>
            <div v-if="row.status === '已签收'" class="sub-status">
              <el-tag v-if="row.finance_status === 'pending_review'" size="small" type="danger" effect="plain">
                待财务核价
              </el-tag>
              <el-tag
                v-else-if="hasUnpricedMaterial(row)"
                size="small"
                type="warning"
                effect="plain"
              >
                待补价{{ row.unpriced_line_count ? ` (${row.unpriced_line_count}项)` : "" }}
              </el-tag>
              <el-tag v-else size="small" type="success" effect="plain">已核验</el-tag>
            </div>
          </template>
        </el-table-column>

        <el-table-column prop="customer_name" label="客户" min-width="210" show-overflow-tooltip />
        <el-table-column prop="type" label="类型" width="96" align="center" />

        <el-table-column label="项数 / 总量" width="120" align="center">
          <template #default="{ row }">
            <span>{{ (row.materials || []).length }} 项 / {{ sumQty(row.materials) }}</span>
          </template>
        </el-table-column>

        <el-table-column v-if="canViewPrice" label="合计金额" width="120" align="right">
          <template #default="{ row }">
            <b>¥{{ Number(row.total_amount || 0).toFixed(2) }}</b>
          </template>
        </el-table-column>

        <el-table-column v-if="canViewPrice" label="计税" width="76" align="center">
          <template #default="{ row }">
            <el-tag size="small" :type="row.tax_mode === 'tax_excluded' ? 'info' : 'primary'">
              {{ row.tax_mode === "tax_excluded" ? "未税" : "含税" }}
            </el-tag>
          </template>
        </el-table-column>

        <el-table-column label="出库 / 签收日期" width="145" align="center">
          <template #default="{ row }">
            <div>出：{{ row.departure_time ? DateFormat(row.departure_time) : "-" }}</div>
            <div>签：{{ row.receipt_time ? DateFormat(row.receipt_time) : "-" }}</div>
          </template>
        </el-table-column>

        <el-table-column label="签字回单" width="95" align="center">
          <template #default="{ row }">
            <el-image
              v-if="row.annex && row.annex.length > 0"
              :src="annexUrl(row.annex[0]) + (row.annex[0].endsWith('.svg') ? '' : '_148x148')"
              :preview-src-list="row.annex.map(annexUrl)"
              preview-teleported
              fit="cover"
              style="width: 44px; height: 44px; border-radius: 4px; cursor: pointer"
            />
            <span v-else class="muted-text">-</span>
          </template>
        </el-table-column>

        <el-table-column v-if="canViewPrice" label="锁定" width="110" align="center">
          <template #default="{ row }">
            <template v-if="row.lock_flags && row.lock_flags.length > 0">
              <el-tag v-for="f in row.lock_flags" :key="f" type="warning" size="small" class="mr-1">
                {{ lockFlagLabel(f) }}
              </el-tag>
            </template>
            <span v-else class="muted-text">未锁</span>
          </template>
        </el-table-column>

        <el-table-column label="操作" fixed="right" width="320">
          <template #default="{ row }">
            <div class="row-actions">
              <el-button size="small" plain icon="Printer" @click="openPrint(row)">打印</el-button>

              <!-- 已出库（待签收）操作 -->
              <template v-if="row.status === '已出库'">
                <el-button
                  v-if="canEditDispatch && !row.inventory_deducted"
                  size="small"
                  type="primary"
                  plain
                  @click="openDispatchEdit(row)"
                >
                  修改
                </el-button>
                <el-button
                  v-if="canReceipt"
                  size="small"
                  type="success"
                  @click="openReceipt(row)"
                >
                  签收
                </el-button>
              </template>

              <!-- 已签收操作 -->
              <template v-else-if="row.status === '已签收'">
                <el-button
                  v-if="
                    canFinanceApprove &&
                    (row.finance_status === 'pending_review' || hasUnpricedMaterial(row))
                  "
                  size="small"
                  type="primary"
                  @click="openFinanceApprove(row)"
                >
                  核价入账
                </el-button>
                <el-button
                  v-else-if="canFinanceApprove"
                  size="small"
                  type="primary"
                  plain
                  @click="openRevise(row)"
                >
                  调价
                </el-button>
                <el-button
                  v-if="canFinanceApprove && !row.inventory_deducted"
                  size="small"
                  plain
                  @click="openCorrect(row)"
                >
                  修正
                </el-button>
                <el-button
                  v-if="canFinanceApprove && !(row.lock_flags && row.lock_flags.length > 0)"
                  size="small"
                  type="warning"
                  plain
                  @click="openLock(row, 'lock')"
                >
                  锁
                </el-button>
                <el-button
                  v-else-if="canFinanceApprove"
                  size="small"
                  type="info"
                  plain
                  @click="openLock(row, 'unlock')"
                >
                  解
                </el-button>
              </template>

              <perms-button
                perms="outbound:order:delete"
                :type="Types.danger"
                :size="Sizes.small"
                :plain="true"
                @action="remove(row)"
              />
            </div>
          </template>
        </el-table-column>
      </el-table>

      <div class="pager-wrap">
        <el-pagination
          v-model:current-page="form.page"
          v-model:page-size="form.size"
          :page-sizes="[20, 30, 50]"
          background
          layout="total, sizes, prev, pager, next, ->, jumper"
          :total="total"
          :disabled="loading"
          @size-change="getReceipts"
          @current-change="getReceipts"
        />
      </div>
    </el-card>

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
          <el-button type="primary" icon="Printer" @click="openPrint(currentOrder)">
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
.outbound-page {
  .status-tabs {
    margin-bottom: 10px;
  }
}
.tab-label {
  display: inline-flex;
  align-items: center;
  gap: 6px;
}
.action-bar {
  display: flex;
  justify-content: space-between;
  align-items: center;
  flex-wrap: wrap;
  gap: 10px;
  margin-bottom: 14px;
  padding-bottom: 12px;
  border-bottom: 1px solid #ebeef5;
}
.action-left {
  display: flex;
  align-items: center;
  gap: 10px;
}
.action-hint {
  font-size: 12px;
  color: #909399;
}
.search-form {
  margin-bottom: 10px;
}
.expand-box {
  padding: 12px 20px;
  display: flex;
  align-items: flex-start;
  gap: 18px;
}
.expand-table-wrap {
  flex: 1;
  min-width: 0;
}
.expand-qr-panel {
  width: 156px;
  flex-shrink: 0;
  display: flex;
  flex-direction: column;
  align-items: center;
  padding: 10px;
  background: #fafafa;
  border: 1px solid #ebeef5;
  border-radius: 6px;
}
.mt-2 {
  margin-top: 8px;
}
.code-cell {
  display: flex;
  flex-direction: column;
  gap: 4px;
}
.code-line {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;
}
.qr-link-btn {
  padding: 0 2px;
  font-size: 12px;
}
.qr-dialog-body {
  display: flex;
  flex-direction: column;
  align-items: center;
  padding: 8px 0 4px;
}
.qr-dialog-actions {
  margin-top: 16px;
  display: flex;
  gap: 10px;
}
.flag-row {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
}
.sub-status {
  margin-top: 4px;
}
.muted-text {
  color: #c0c4cc;
  font-size: 12px;
}
.row-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  align-items: center;
}
.pager-wrap {
  margin-top: 14px;
}
.mr-1 {
  margin-right: 4px;
}
</style>
