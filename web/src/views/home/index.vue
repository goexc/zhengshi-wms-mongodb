<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref } from "vue";
import { useRouter } from "vue-router";
import {
  ArrowRight,
  Calendar,
  CircleCheckFilled,
  Close,
  DocumentAdd,
  Printer,
  Tickets,
} from "@element-plus/icons-vue";
import { useUserStore } from "@/store/modules/user.ts";
import { useAuthStore } from "@/store/modules/auth.ts";
import { reqOutboundOrders2 } from "@/api/outbound";
import type { OutboundOrder } from "@/api/outbound/types.ts";
import Dispatch from "@/views/outbound/receipt/components/Dispatch.vue";
import DeliveryPrint from "@/views/outbound/receipt/components/DeliveryPrint.vue";
import OrderQrCode from "@/views/outbound/receipt/components/OrderQrCode.vue";
import {
  buildFallbackDispatchedOrder,
  collectQuickEntries,
  findOutboundReceiptPath,
  getAvatarMonogram,
  getBeijingGreeting,
  hasDispatchPermission,
  type DispatchSuccessInput,
} from "./homeHelpers.ts";

defineOptions({ name: "HomeWorkspace" });

const router = useRouter();
const userStore = useUserStore();
const authStore = useAuthStore();

const systemTitle = import.meta.env.VITE_TITLE || "正时 WMS";
const nowTick = ref(Date.now());
let clockTimer: ReturnType<typeof setInterval> | null = null;

onMounted(() => {
  clockTimer = setInterval(() => {
    nowTick.value = Date.now();
  }, 60_000);
});

onBeforeUnmount(() => {
  if (clockTimer) {
    clearInterval(clockTimer);
    clockTimer = null;
  }
});

const greetingInfo = computed(() => getBeijingGreeting(nowTick.value));
const displayName = computed(() => userStore.account.name?.trim() || "同事");
const avatarMonogram = computed(() => getAvatarMonogram(userStore.account.name));
const accountDesc = computed(() => userStore.account.desc?.trim() || "");

const permSet = computed(
  () => new Set((authStore.authButtonListGet || []).map((b) => b.perms)),
);
const canDispatch = computed(() => hasDispatchPermission(permSet.value));
const outboundReceiptPath = computed(() =>
  findOutboundReceiptPath(authStore.authMenuListGet || []),
);
const quickEntries = computed(() =>
  collectQuickEntries(authStore.authMenuListGet || [], canDispatch.value ? 6 : 8),
);

const navigateTo = (path: string) => {
  if (path) {
    void router.push(path);
  }
};

const dispatchSteps = [
  { num: "01", title: "选客户", desc: "选收货客户" },
  { num: "02", title: "选货物", desc: "按型号规格选货" },
  { num: "03", title: "填数打印", desc: "核数量打 A5 单" },
];

const dispatchDialogVisible = ref(false);
const printDialogVisible = ref(false);
const qrDialogVisible = ref(false);

const activePrintOrder = ref<OutboundOrder | null>(null);
const lastDispatchedOrder = ref<OutboundOrder | null>(null);
const lastDispatchedItemCount = ref(0);

const printDialogTitle = computed(() =>
  activePrintOrder.value
    ? `打印 A5 送货单：${activePrintOrder.value.code}`
    : "打印 A5 送货单",
);
const qrDialogTitle = computed(() =>
  activePrintOrder.value
    ? `单号二维码：${activePrintOrder.value.code}`
    : "单号二维码",
);

const openDispatchDialog = () => {
  dispatchDialogVisible.value = true;
};

const openPrintDialog = (order: OutboundOrder) => {
  activePrintOrder.value = order;
  qrDialogVisible.value = false;
  printDialogVisible.value = true;
};

const openQrDialog = (order: OutboundOrder) => {
  activePrintOrder.value = order;
  qrDialogVisible.value = true;
};

const goOutboundReceipt = () => {
  if (outboundReceiptPath.value) {
    void router.push(outboundReceiptPath.value);
  }
};

const dismissLastOrder = () => {
  lastDispatchedOrder.value = null;
  lastDispatchedItemCount.value = 0;
};

const handleDispatchSuccess = async (payload: DispatchSuccessInput) => {
  dispatchDialogVisible.value = false;
  let resolvedOrder = buildFallbackDispatchedOrder(payload);
  lastDispatchedItemCount.value = payload.order?.item_count ?? 0;

  if (payload.print) {
    try {
      const res = await reqOutboundOrders2({
        page: 1,
        size: 5,
        status: "",
        type: "",
        code: payload.code,
        model: "",
        customer_id: "",
      });
      const matched =
        res.code === 200
          ? (res.data.list || []).find((item) => item.code === payload.code)
          : undefined;
      if (matched) {
        resolvedOrder = matched;
      }
    } catch {
      // 若当前角色仅开通开单权限或网络波动，仍使用本次开单快照拉起打印
    }
  }

  lastDispatchedOrder.value = resolvedOrder;

  if (payload.print) {
    await nextTick();
    openPrintDialog(resolvedOrder);
  }
};
</script>

<template>
  <div class="home-page">
    <!-- 顶部问候栏 -->
    <header class="greeting-bar">
      <div class="greeting-identity">
        <div class="avatar-shell">
          <el-image
            v-if="userStore.account.avatar"
            class="avatar-img"
            :src="userStore.account.avatar"
            fit="cover"
          >
            <template #error>
              <div class="avatar-fallback">{{ avatarMonogram }}</div>
            </template>
          </el-image>
          <div v-else class="avatar-fallback">{{ avatarMonogram }}</div>
        </div>
        <div class="greeting-copy">
          <h2 class="greeting-title">
            {{ greetingInfo.greeting }}，{{ displayName }}
          </h2>
          <p class="greeting-subtitle">
            <span>{{ systemTitle }}</span>
            <span v-if="accountDesc" class="subtitle-sep">·</span>
            <span v-if="accountDesc">{{ accountDesc }}</span>
          </p>
        </div>
      </div>

      <div class="greeting-date" aria-label="当前日期">
        <el-icon class="date-icon"><Calendar /></el-icon>
        <span class="date-num">{{ greetingInfo.dateLabel }}</span>
        <span class="date-week">{{ greetingInfo.weekdayLabel }}</span>
      </div>
    </header>

    <!-- 极速开单核心区 -->
    <section v-if="canDispatch" class="dispatch-hero" aria-label="极速开单核心区">
      <div class="hero-accent-line" aria-hidden="true"></div>

      <div class="hero-grid">
        <div class="hero-main">
          <div class="hero-eyebrow">
            <span class="eyebrow-dot" aria-hidden="true"></span>
            <span>仓库发货 · 无单价直达待签收</span>
          </div>

          <h1 class="hero-title">极速开单</h1>
          <p class="hero-desc">
            无需填写单价，三步选货直接生成待签收送货单，开单完成后可立即打印带二维码的 A5 激光送货单。
          </p>

          <ol class="step-strip">
            <li v-for="(step, idx) in dispatchSteps" :key="step.num" class="step-item">
              <div class="step-pill">
                <span class="step-num">{{ step.num }}</span>
                <div class="step-text">
                  <span class="step-name">{{ step.title }}</span>
                  <span class="step-note">{{ step.desc }}</span>
                </div>
              </div>
              <el-icon
                v-if="idx < dispatchSteps.length - 1"
                class="step-arrow"
                aria-hidden="true"
              >
                <ArrowRight />
              </el-icon>
            </li>
          </ol>

          <div class="hero-actions">
            <el-button
              type="success"
              size="large"
              class="dispatch-cta"
              @click="openDispatchDialog"
            >
              <el-icon class="cta-icon"><DocumentAdd /></el-icon>
              <span>立即极速开单</span>
            </el-button>

            <el-button
              v-if="outboundReceiptPath"
              size="large"
              class="outbound-link-btn"
              @click="goOutboundReceipt"
            >
              <span>出库单管理</span>
              <el-icon class="el-icon--right"><ArrowRight /></el-icon>
            </el-button>
          </div>
        </div>

        <!-- 实体 A5 送货单视觉示意，强化现场发货心智 -->
        <div class="hero-visual" aria-hidden="true">
          <div class="slip-card">
            <div class="slip-head">
              <div class="slip-title-area">
                <div class="slip-title-row">
                  <span class="slip-title">送 货 单</span>
                  <span class="slip-badge">A5 无价带码</span>
                </div>
                <div class="slip-meta-row">
                  <span>单号：自动生成</span>
                  <span>状态：待签收</span>
                </div>
              </div>
              <svg class="slip-qr" viewBox="0 0 36 36" fill="none">
                <rect x="2" y="2" width="10" height="10" rx="1.5" stroke="currentColor" stroke-width="2" />
                <rect x="5" y="5" width="4" height="4" fill="currentColor" />
                <rect x="24" y="2" width="10" height="10" rx="1.5" stroke="currentColor" stroke-width="2" />
                <rect x="27" y="5" width="4" height="4" fill="currentColor" />
                <rect x="2" y="24" width="10" height="10" rx="1.5" stroke="currentColor" stroke-width="2" />
                <rect x="5" y="27" width="4" height="4" fill="currentColor" />
                <rect x="16" y="4" width="4" height="4" fill="currentColor" />
                <rect x="16" y="12" width="4" height="4" fill="currentColor" />
                <rect x="4" y="16" width="6" height="4" fill="currentColor" />
                <rect x="14" y="18" width="8" height="4" fill="currentColor" />
                <rect x="26" y="16" width="8" height="4" fill="currentColor" />
                <rect x="16" y="26" width="4" height="8" fill="currentColor" />
                <rect x="24" y="24" width="4" height="4" fill="currentColor" />
                <rect x="30" y="24" width="4" height="10" fill="currentColor" />
                <rect x="24" y="30" width="4" height="4" fill="currentColor" />
              </svg>
            </div>

            <div class="slip-table">
              <div class="slip-row slip-row-head">
                <span>货物型号 / 规格</span>
                <span>发货数量</span>
              </div>
              <div class="slip-row">
                <span class="slip-line slip-line-long"></span>
                <span class="slip-line slip-line-short"></span>
              </div>
              <div class="slip-row">
                <span class="slip-line slip-line-mid"></span>
                <span class="slip-line slip-line-short"></span>
              </div>
              <div class="slip-row">
                <span class="slip-line slip-line-long"></span>
                <span class="slip-line slip-line-short"></span>
              </div>
            </div>

            <div class="slip-foot">
              <span>仓库存根 · 随货签收联</span>
              <span class="slip-foot-accent">App 扫码签收</span>
            </div>
          </div>
        </div>
      </div>

      <!-- 本次会话刚开出的送货单快捷回执条（初始进入不展示，开单后便于随时补打或看码） -->
      <div v-if="lastDispatchedOrder" class="last-order-bar">
        <div class="last-order-info">
          <el-icon class="last-order-icon"><CircleCheckFilled /></el-icon>
          <span class="last-order-label">刚刚开单</span>
          <strong class="last-order-code">{{ lastDispatchedOrder.code }}</strong>
          <span v-if="lastDispatchedOrder.customer_name" class="last-order-customer">
            {{ lastDispatchedOrder.customer_name }}
          </span>
          <el-tag v-if="lastDispatchedItemCount > 0" size="small" type="success" effect="plain">
            共 {{ lastDispatchedItemCount }} 种货物
          </el-tag>
        </div>

        <div class="last-order-actions">
          <el-button
            type="primary"
            plain
            size="default"
            @click="openPrintDialog(lastDispatchedOrder)"
          >
            <el-icon class="el-icon--left"><Printer /></el-icon>
            打印 A5 送货单
          </el-button>
          <el-button
            size="default"
            plain
            @click="openQrDialog(lastDispatchedOrder)"
          >
            二维码
          </el-button>
          <el-button
            size="default"
            text
            aria-label="关闭本次开单提示"
            @click="dismissLastOrder"
          >
            <el-icon><Close /></el-icon>
          </el-button>
        </div>
      </div>
    </section>

    <!-- 无开单权限时的安静回退态 -->
    <section v-else class="fallback-card">
      <div class="fallback-icon-wrap">
        <el-icon class="fallback-icon"><Tickets /></el-icon>
      </div>
      <h1 class="fallback-title">欢迎使用 {{ systemTitle }}</h1>
      <p class="fallback-desc">
        当前账号未开通「极速开单」操作权限，请通过左侧菜单进入您已授权的业务模块。
      </p>
      <el-button
        v-if="outboundReceiptPath"
        type="primary"
        plain
        size="large"
        class="fallback-action"
        @click="goOutboundReceipt"
      >
        <span>前往出库单管理</span>
        <el-icon class="el-icon--right"><ArrowRight /></el-icon>
      </el-button>
    </section>

    <!-- 按当前账号授权菜单动态呈现的常用账簿直达区 -->
    <section
      v-if="quickEntries.length > 0"
      class="quick-ledgers"
      aria-label="常用账簿直达"
    >
      <div class="quick-head">
        <h3 class="quick-title">常用账簿直达</h3>
        <span class="quick-sub">按您当前账号权限动态呈现</span>
      </div>
      <div class="quick-grid">
        <button
          v-for="entry in quickEntries"
          :key="entry.path"
          type="button"
          class="quick-card"
          :class="`tone-${entry.tone}`"
          @click="navigateTo(entry.path)"
        >
          <div class="quick-card-top">
            <span class="quick-badge">{{ entry.badge }}</span>
            <el-icon class="quick-arrow" aria-hidden="true"><ArrowRight /></el-icon>
          </div>
          <div class="quick-card-title">{{ entry.title }}</div>
          <div class="quick-card-desc">{{ entry.desc }}</div>
        </button>
      </div>
    </section>

    <!-- 极速开单三步向导弹窗 -->
    <el-dialog
      v-model="dispatchDialogVisible"
      title="极速开单（无单价 · 直达待签收）"
      draggable
      destroy-on-close
      :close-on-click-modal="false"
      align-center
      width="min(1380px, calc(100vw - 32px))"
    >
      <Dispatch
        v-if="dispatchDialogVisible"
        @cancel="dispatchDialogVisible = false"
        @success="handleDispatchSuccess"
      />
    </el-dialog>

    <!-- 开单后自动衔接 / 随时补打 A5 带码送货单弹窗 -->
    <el-dialog
      v-model="printDialogVisible"
      :title="printDialogTitle"
      draggable
      destroy-on-close
      :close-on-click-modal="false"
      align-center
      width="min(1020px, calc(100vw - 32px))"
    >
      <DeliveryPrint
        v-if="printDialogVisible && activePrintOrder"
        :order="activePrintOrder"
        @close="printDialogVisible = false"
      />
    </el-dialog>

    <!-- 单号二维码弹窗 -->
    <el-dialog
      v-model="qrDialogVisible"
      :title="qrDialogTitle"
      draggable
      destroy-on-close
      align-center
      width="380px"
    >
      <div v-if="qrDialogVisible && activePrintOrder" class="qr-dialog-body">
        <OrderQrCode
          :code="activePrintOrder.code"
          :customer-name="activePrintOrder.customer_name"
          :status="activePrintOrder.status"
          :size="220"
        />
        <div class="qr-dialog-actions">
          <el-button @click="qrDialogVisible = false">关闭</el-button>
          <el-button type="primary" @click="openPrintDialog(activePrintOrder)">
            <el-icon class="el-icon--left"><Printer /></el-icon>
            打印 A5 送货单
          </el-button>
        </div>
      </div>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.home-page {
  --home-surface: var(--zs-surface, #fff);
  --home-subtle-surface: var(--zs-surface-subtle, #f5f8f7);
  --home-border: var(--zs-border, #dce3e0);
  --home-ink: var(--zs-ink, #14202e);
  --home-muted: var(--zs-ink-secondary, #4a5a6e);
  --home-accent: var(--zs-success, #168053);
  --home-accent-hover: var(--zs-success-hover, #116944);
  --home-accent-soft: var(--zs-success-soft, #ebf7f1);
  --home-accent-border: var(--zs-success-border, #b4dfca);
  --home-slip-bg: #fdfaf2;
  --home-slip-border: #d8ccb4;
  --home-slip-ink: #1f2937;
  --home-slip-line: #e5dcc8;

  display: flex;
  flex-direction: column;
  gap: 22px;
  max-width: 1080px;
  padding: 12px 4px 32px;
  margin: 0 auto;
  font-family: var(--zs-font-sans, "PingFang SC", "Microsoft YaHei", "Hiragino Sans GB", sans-serif);
  line-height: 1.5;
  color: var(--home-ink);
  white-space: normal;
}

:global(html.dark) .home-page {
  --home-surface: var(--zs-surface, #18201f);
  --home-subtle-surface: var(--zs-surface-subtle, #1f2a28);
  --home-border: var(--zs-border, #2a3835);
  --home-ink: var(--zs-ink, #e8f0ec);
  --home-muted: var(--zs-ink-secondary, #a8b9b2);
  --home-accent: var(--zs-success, #27b57a);
  --home-accent-hover: var(--zs-success-hover, #209e69);
  --home-accent-soft: var(--zs-success-soft, rgb(39 181 122 / 15%));
  --home-accent-border: var(--zs-success-border, rgb(39 181 122 / 35%));
  --home-slip-bg: #26231a;
  --home-slip-border: #433c2a;
  --home-slip-ink: #efe8d5;
  --home-slip-line: #3c3627;
}

/* 顶部问候栏 */
.greeting-bar {
  display: flex;
  flex-wrap: wrap;
  gap: 16px;
  align-items: center;
  justify-content: space-between;
  padding: 20px 26px;
  background: var(--home-surface);
  border: 1px solid var(--home-border);
  border-radius: 14px;
}

.greeting-identity {
  display: flex;
  gap: 16px;
  align-items: center;
  min-width: 0;
}

.avatar-shell {
  flex-shrink: 0;
  width: 58px;
  height: 58px;
  overflow: hidden;
  border: 2px solid var(--home-accent-border);
  border-radius: 50%;
}

.avatar-img {
  display: block;
  width: 100%;
  height: 100%;
}

.avatar-fallback {
  display: flex;
  align-items: center;
  justify-content: center;
  width: 100%;
  height: 100%;
  font-size: 22px;
  font-weight: 700;
  color: var(--home-accent);
  background: var(--home-accent-soft);
}

.greeting-copy {
  min-width: 0;
}

.greeting-title {
  margin: 0;
  font-size: 22px;
  font-weight: 700;
  line-height: 1.3;
  color: var(--home-ink);
}

.greeting-subtitle {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  align-items: center;
  margin: 4px 0 0;
  font-size: 14px;
  color: var(--home-muted);
}

.subtitle-sep {
  opacity: 0.6;
}

.greeting-date {
  display: inline-flex;
  gap: 8px;
  align-items: center;
  padding: 9px 15px;
  font-size: 14px;
  color: var(--home-muted);
  background: var(--home-subtle-surface);
  border: 1px solid var(--home-border);
  border-radius: 999px;
}

.date-icon {
  font-size: 16px;
  color: var(--home-accent);
}

.date-num {
  font-family: DIN, ui-monospace, SFMono-Regular, Consolas, monospace;
  font-size: 15px;
  font-weight: 700;
  font-variant-numeric: tabular-nums;
  color: var(--home-ink);
}

.date-week {
  font-weight: 500;
}

/* 极速开单核心区 */
.dispatch-hero {
  position: relative;
  overflow: hidden;
  background: var(--home-surface);
  border: 1px solid var(--home-border);
  border-radius: 16px;
  box-shadow: 0 10px 28px rgb(20 32 46 / 5%);
}

.hero-accent-line {
  height: 4px;
  background: linear-gradient(90deg, var(--home-accent) 0%, #26a67b 65%, #d99b38 100%);
}

.hero-grid {
  display: grid;
  grid-template-columns: minmax(0, 1.35fr) minmax(260px, 0.85fr);
  gap: 32px;
  align-items: center;
  padding: 36px 40px;
}

.hero-main {
  min-width: 0;
}

.hero-eyebrow {
  display: inline-flex;
  gap: 8px;
  align-items: center;
  padding: 5px 12px;
  margin-bottom: 16px;
  font-size: 13px;
  font-weight: 600;
  color: var(--home-accent);
  background: var(--home-accent-soft);
  border: 1px solid var(--home-accent-border);
  border-radius: 999px;
}

.eyebrow-dot {
  width: 7px;
  height: 7px;
  background: var(--home-accent);
  border-radius: 50%;
}

.hero-title {
  margin: 0 0 12px;
  font-size: 34px;
  font-weight: 800;
  line-height: 1.2;
  color: var(--home-ink);
  letter-spacing: 0.02em;
}

.hero-desc {
  max-width: 560px;
  margin: 0 0 26px;
  font-size: 15px;
  line-height: 1.65;
  color: var(--home-muted);
}

.step-strip {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
  align-items: center;
  padding: 0;
  margin: 0 0 30px;
  list-style: none;
}

.step-item {
  display: inline-flex;
  gap: 10px;
  align-items: center;
}

.step-pill {
  display: inline-flex;
  gap: 10px;
  align-items: center;
  padding: 10px 14px;
  background: var(--home-subtle-surface);
  border: 1px solid var(--home-border);
  border-radius: 10px;
}

.step-num {
  font-family: DIN, ui-monospace, SFMono-Regular, Consolas, monospace;
  font-size: 17px;
  font-weight: 700;
  font-variant-numeric: tabular-nums;
  line-height: 1;
  color: var(--home-accent);
}

.step-text {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.step-name {
  font-size: 14px;
  font-weight: 700;
  line-height: 1.2;
  color: var(--home-ink);
}

.step-note {
  font-size: 12px;
  line-height: 1.2;
  color: var(--home-muted);
}

.step-arrow {
  font-size: 14px;
  color: var(--home-muted);
  opacity: 0.65;
}

.hero-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 14px;
  align-items: center;
}

.dispatch-cta {
  height: auto;
  min-height: 56px;
  padding: 14px 32px;
  font-size: 18px;
  font-weight: 700;
  letter-spacing: 0.03em;
  background-color: var(--home-accent);
  border-color: var(--home-accent);
  border-radius: 12px;
  box-shadow: 0 8px 20px rgb(14 138 95 / 22%);
  transition: transform 0.16s ease, box-shadow 0.16s ease, background-color 0.16s ease;

  &:hover,
  &:focus-visible {
    background-color: var(--home-accent-hover);
    border-color: var(--home-accent-hover);
    box-shadow: 0 10px 24px rgb(14 138 95 / 28%);
    transform: translateY(-1px);
  }

  &:active {
    transform: translateY(0);
  }
}

.cta-icon {
  margin-right: 8px;
  font-size: 20px;
}

.outbound-link-btn {
  height: auto;
  min-height: 56px;
  padding: 14px 22px;
  font-size: 15px;
  font-weight: 600;
  border-radius: 12px;
}

/* 右侧 A5 送货单实物示意卡 */
.hero-visual {
  display: flex;
  justify-content: center;
}

.slip-card {
  width: 100%;
  max-width: 320px;
  padding: 18px 18px 16px;
  color: var(--home-slip-ink);
  background: var(--home-slip-bg);
  border: 1px solid var(--home-slip-border);
  border-radius: 10px;
  box-shadow:
    0 12px 24px rgb(20 32 46 / 8%),
    0 2px 4px rgb(20 32 46 / 5%);
  transition: transform 0.2s ease;

  &:hover {
    transform: translateY(-2px);
  }
}

.slip-head {
  display: flex;
  gap: 12px;
  align-items: flex-start;
  justify-content: space-between;
  padding-bottom: 12px;
  margin-bottom: 12px;
  border-bottom: 1.5px solid var(--home-slip-ink);
}

.slip-title-area {
  min-width: 0;
}

.slip-title-row {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  align-items: center;
  margin-bottom: 6px;
}

.slip-title {
  font-size: 18px;
  font-weight: 800;
  letter-spacing: 0.2em;
}

.slip-badge {
  padding: 2px 6px;
  font-size: 11px;
  font-weight: 700;
  color: var(--home-accent);
  background: var(--home-accent-soft);
  border: 1px solid var(--home-accent-border);
  border-radius: 4px;
}

.slip-meta-row {
  display: flex;
  flex-direction: column;
  gap: 3px;
  font-size: 12px;
  opacity: 0.78;
}

.slip-qr {
  flex-shrink: 0;
  width: 52px;
  height: 52px;
  color: var(--home-slip-ink);
}

.slip-table {
  overflow: hidden;
  border: 1px solid var(--home-slip-border);
  border-radius: 4px;
}

.slip-row {
  display: flex;
  gap: 12px;
  align-items: center;
  justify-content: space-between;
  padding: 8px 10px;
  border-top: 1px solid var(--home-slip-line);
}

.slip-row-head {
  padding: 6px 10px;
  font-size: 11px;
  font-weight: 700;
  background: rgb(20 32 46 / 4%);
  border-top: none;
}

.slip-line {
  display: block;
  height: 7px;
  background: var(--home-slip-line);
  border-radius: 999px;
}

.slip-line-long {
  width: 62%;
}

.slip-line-mid {
  width: 48%;
}

.slip-line-short {
  width: 20%;
}

.slip-foot {
  display: flex;
  gap: 8px;
  align-items: center;
  justify-content: space-between;
  padding-top: 10px;
  margin-top: 12px;
  font-size: 11px;
  border-top: 1px dashed var(--home-slip-border);
  opacity: 0.8;
}

.slip-foot-accent {
  font-weight: 700;
  color: var(--home-accent);
  opacity: 1;
}

/* 本次开单完成后的回执条 */
.last-order-bar {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
  align-items: center;
  justify-content: space-between;
  padding: 14px 40px;
  background: var(--home-accent-soft);
  border-top: 1px solid var(--home-accent-border);
}

.last-order-info {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
  align-items: center;
  font-size: 14px;
}

.last-order-icon {
  font-size: 18px;
  color: var(--home-accent);
}

.last-order-label {
  font-weight: 600;
  color: var(--home-accent);
}

.last-order-code {
  font-family: DIN, ui-monospace, SFMono-Regular, Consolas, monospace;
  font-size: 16px;
  font-weight: 700;
  font-variant-numeric: tabular-nums;
  color: var(--home-ink);
}

.last-order-customer {
  color: var(--home-muted);
}

.last-order-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  align-items: center;
}

/* 无权限回退态 */
.fallback-card {
  display: flex;
  flex-direction: column;
  align-items: center;
  padding: 56px 28px;
  text-align: center;
  background: var(--home-surface);
  border: 1px solid var(--home-border);
  border-radius: 16px;
}

.fallback-icon-wrap {
  display: flex;
  align-items: center;
  justify-content: center;
  width: 64px;
  height: 64px;
  margin-bottom: 18px;
  background: var(--home-subtle-surface);
  border: 1px solid var(--home-border);
  border-radius: 16px;
}

.fallback-icon {
  font-size: 28px;
  color: var(--home-accent);
}

.fallback-title {
  margin: 0 0 8px;
  font-size: 22px;
  font-weight: 700;
  color: var(--home-ink);
}

.fallback-desc {
  max-width: 420px;
  margin: 0;
  font-size: 14px;
  color: var(--home-muted);
}

.fallback-action {
  margin-top: 22px;
  border-radius: 10px;
}

/* 常用账簿快捷直达区 */
.quick-ledgers {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.quick-head {
  display: flex;
  flex-wrap: wrap;
  gap: 6px 12px;
  align-items: baseline;
  justify-content: space-between;
  padding: 0 2px;
}

.quick-title {
  margin: 0;
  font-size: 16px;
  font-weight: 700;
  color: var(--home-ink);
}

.quick-sub {
  font-size: 12.5px;
  color: var(--home-muted);
}

.quick-grid {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 14px;
}

.quick-card {
  position: relative;
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: 16px 18px;
  text-align: left;
  cursor: pointer;
  background-color: var(--home-surface);
  border: 1px solid var(--home-border);
  border-left: 3px solid var(--zs-brand);
  border-radius: 10px;
  transition: transform 0.15s ease, border-color 0.15s ease, box-shadow 0.15s ease;

  &:hover {
    border-color: var(--zs-brand-border);
    border-left-color: var(--zs-brand);
    box-shadow: 0 8px 20px rgb(20 32 46 / 6%);
    transform: translateY(-1px);

    .quick-arrow {
      color: var(--zs-brand);
      transform: translateX(2px);
    }
  }

  &.tone-voucher {
    border-left-color: #d4a438;
  }

  &.tone-finance {
    border-left-color: var(--zs-brand);
  }

  &.tone-partner {
    border-left-color: var(--zs-success);
  }

  &.tone-ops {
    border-left-color: var(--zs-info);
  }
}

.quick-card-top {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.quick-badge {
  padding: 2px 7px;
  font-size: 11px;
  font-weight: 600;
  color: var(--home-muted);
  background-color: var(--home-subtle-surface);
  border: 1px solid var(--home-border);
  border-radius: 3px;
}

.quick-arrow {
  font-size: 14px;
  color: var(--home-muted);
  transition: transform 0.15s ease, color 0.15s ease;
}

.quick-card-title {
  margin-top: 4px;
  font-size: 15px;
  font-weight: 700;
  color: var(--home-ink);
}

.quick-card-desc {
  font-size: 12.5px;
  line-height: 1.45;
  color: var(--home-muted);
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

@media (width <= 920px) {
  .hero-grid {
    grid-template-columns: 1fr;
    padding: 28px 24px;
  }

  .quick-grid {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }

  .hero-visual {
    justify-content: flex-start;
  }

  .slip-card {
    max-width: 100%;
  }

  .last-order-bar {
    padding: 14px 24px;
  }
}

@media (width <= 640px) {
  .greeting-bar {
    padding: 16px 18px;
  }

  .quick-grid {
    grid-template-columns: 1fr;
  }

  .hero-title {
    font-size: 28px;
  }

  .step-arrow {
    display: none;
  }

  .dispatch-cta,
  .outbound-link-btn {
    width: 100%;
  }
}

@media (prefers-reduced-motion: reduce) {
  .dispatch-cta,
  .slip-card {
    transition: none;

    &:hover {
      transform: none;
    }
  }
}
</style>
