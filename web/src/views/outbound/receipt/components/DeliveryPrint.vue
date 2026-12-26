<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { ElMessage } from "element-plus";
import QRCode from "qrcode";
import { reqOutboundOrderMaterials } from "@/api/outbound";
import { reqAccountInfo } from "@/api/user";
import type { OutboundOrder, OutboundOrderMaterial } from "@/api/outbound/types.ts";
import { useUserStore } from "@/store/modules/user.ts";
import { DateFormat } from "@/utils/time.ts";
import {
  buildDeliveryCopySheets,
  buildDeliveryPrintHtml,
  DELIVERY_DATE_LABELS,
  DELIVERY_PAPER_PRESETS,
  DELIVERY_PAPER_SPECS,
  DELIVERY_TABLE_COLUMNS,
  groupSheetsForA4TwoUp,
  loadDeliveryPrintPreferences,
  resolveDeliveryCompanyName,
  saveDeliveryPrintPreferences,
  type DeliveryCopyPreset,
  type DeliveryCopySheet,
  type DeliveryPaperPreset,
} from "./deliveryPrintHelpers.ts";

defineOptions({ name: "OutboundDeliveryPrint" });

const props = defineProps<{
  order: OutboundOrder;
}>();

const userStore = useUserStore();
const initialPrefs = loadDeliveryPrintPreferences(
  typeof window !== "undefined" ? window.localStorage : undefined,
);
const paperPreset = ref<DeliveryPaperPreset>(initialPrefs.paperPreset);
const copyPreset = ref<DeliveryCopyPreset>(initialPrefs.copyPreset);
const previewPageIndex = ref(0);
const loading = ref(false);
const materials = ref<OutboundOrderMaterial[]>([]);
const qrDataUrl = ref("");
const fallbackCompanyName = ref<string>((userStore.account?.company_name || "").trim());
const companyName = computed<string>(() =>
  resolveDeliveryCompanyName(props.order, fallbackCompanyName.value),
);

let activePrintFrame: HTMLIFrameElement | null = null;
let activeCleanupTimer: number | null = null;

const currentSpec = computed(() => DELIVERY_PAPER_SPECS[paperPreset.value]);
const isPortraitSheet = computed(() => currentSpec.value.contentWidthMm < 170);

const totalQty = computed(() =>
  materials.value.reduce((acc, m) => acc + Number(m.quantity || 0), 0),
);

const copySheets = computed(() =>
  buildDeliveryCopySheets(
    materials.value,
    copyPreset.value,
    currentSpec.value.rowsPerPage,
  ),
);

const a4TwoUpPages = computed(() => groupSheetsForA4TwoUp(copySheets.value));

const totalPreviewPages = computed(() =>
  currentSpec.value.twoUpOnA4 ? a4TwoUpPages.value.length : copySheets.value.length,
);

const clampedPreviewIndex = computed(() =>
  Math.min(Math.max(0, previewPageIndex.value), Math.max(0, totalPreviewPages.value - 1)),
);

const activeSingleSheet = computed(
  () => copySheets.value[clampedPreviewIndex.value] || copySheets.value[0],
);

const activeA4Page = computed(
  () => a4TwoUpPages.value[clampedPreviewIndex.value] || a4TwoUpPages.value[0],
);

watch([paperPreset, copyPreset], ([nextPaper, nextCopy]) => {
  previewPageIndex.value = 0;
  saveDeliveryPrintPreferences(
    { paperPreset: nextPaper, copyPreset: nextCopy },
    typeof window !== "undefined" ? window.localStorage : undefined,
  );
});

watch(totalPreviewPages, (count) => {
  if (previewPageIndex.value >= count) {
    previewPageIndex.value = Math.max(0, count - 1);
  }
});

function escapeHtml(text: string | number | undefined): string {
  return String(text ?? "")
    .replace(/&/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;");
}

function cleanupPrintFrame() {
  if (activeCleanupTimer !== null) {
    window.clearTimeout(activeCleanupTimer);
    activeCleanupTimer = null;
  }
  if (activePrintFrame && activePrintFrame.parentNode) {
    activePrintFrame.parentNode.removeChild(activePrintFrame);
  }
  activePrintFrame = null;
}

async function initPrintData() {
  loading.value = true;
  try {
    const fallbackMaterials = Array.isArray(props.order.materials)
      ? [...props.order.materials].sort((a, b) => a.index - b.index)
      : [];
    const [matRes, qrUrl, accountRes] = await Promise.all([
      reqOutboundOrderMaterials({ order_code: props.order.code }).catch(() => null),
      QRCode.toDataURL(props.order.code, {
        errorCorrectionLevel: "Q",
        margin: 1,
        width: 260,
        color: { dark: "#000000", light: "#FFFFFF" },
      }),
      reqAccountInfo().catch(() => null),
    ]);
    qrDataUrl.value = qrUrl;
    if (accountRes && accountRes.code === 200 && accountRes.data) {
      const latestCompany = (accountRes.data.company_name || "").trim();
      userStore.setAccount({
        ...userStore.account,
        ...accountRes.data,
      });
      if (latestCompany) {
        fallbackCompanyName.value = latestCompany;
      }
    }
    if (matRes && matRes.code === 200) {
      materials.value = (matRes.data || []).sort((a, b) => a.index - b.index);
    } else if (fallbackMaterials.length > 0) {
      // 仅开通极速开单接口、未单独分配明细查询接口的角色，仍可使用本次开单快照直接打印 A5 无价送货单
      materials.value = fallbackMaterials;
    } else {
      ElMessage.error(matRes?.msg || "加载发货物料失败");
    }
  } finally {
    loading.value = false;
  }
}

function buildSheetInnerHtml(sheet: DeliveryCopySheet<OutboundOrderMaterial>): string {
  const { copyLabel, page } = sheet;
  const headerCellsHtml = DELIVERY_TABLE_COLUMNS.map(
    (col) => `<th style="width: ${col.widthPct}%">${escapeHtml(col.label)}</th>`,
  ).join("");
  const rowsHtml = page.items
    .map(
      (m, idx) => `
      <tr>
        <td class="c col-compact">${page.startIndex + idx}</td>
        <td>${escapeHtml(m.name)}</td>
        <td>${escapeHtml(m.model)}</td>
        <td>${escapeHtml(m.specification)}</td>
        <td class="c col-compact">${escapeHtml(m.unit)}</td>
        <td class="r b">${escapeHtml(m.quantity)}</td>
        <td class="c"></td>
        <td></td>
      </tr>`,
    )
    .join("");

  const summaryHtml = page.isLastPage
    ? `<tr class="summary-row">
          <td colspan="5" class="r">合计（共 ${materials.value.length} 项）</td>
          <td class="r">${escapeHtml(Number(totalQty.value.toFixed(3)))}</td>
          <td colspan="2"></td>
        </tr>`
    : `<tr class="summary-row">
          <td colspan="8" class="r">本页小计 ${page.items.length} 项（接下页 · 第 ${page.pageNumber}/${page.totalPages} 页）</td>
        </tr>`;

  const pageBadge =
    page.totalPages > 1
      ? `<span class="page-tag">第 ${page.pageNumber}/${page.totalPages} 页</span>`
      : "";

  const sheetClass = isPortraitSheet.value ? "sheet is-portrait" : "sheet";

  return `
  <div class="${sheetClass}">
    <div class="header">
      <div class="title-block">
        ${companyName.value ? `<div class="company-name">${escapeHtml(companyName.value)}</div>` : ""}
        <div class="title-line">
          <span class="title">送 货 单</span>
          <span class="copy-tag">${escapeHtml(copyLabel)}</span>
          ${pageBadge}
        </div>
        <div class="tip">【系统已建单】App 扫码可查询本单与办理签收；财务请在【待核价】核验，切勿重复补录。</div>
        <div class="meta-grid">
          <span><b>单号：</b>${escapeHtml(props.order.code)}</span>
          <span><b>类型：</b>${escapeHtml(props.order.type)}</span>
          <span><b>${DELIVERY_DATE_LABELS.outbound}：</b>${escapeHtml(DateFormat(props.order.departure_time || props.order.created_at || 0))}</span>
          <span class="meta-customer"><b>客户：</b>${escapeHtml(props.order.customer_name)}</span>
        </div>
      </div>
      <div class="qr-box">
        ${qrDataUrl.value ? `<img src="${qrDataUrl.value}" alt="单号二维码" />` : ""}
        <div class="qr-hint">App 扫码查单 / 签收</div>
        <div class="qr-code-text">${escapeHtml(props.order.code)}</div>
      </div>
    </div>

    <table>
      <thead>
        <tr>
          ${headerCellsHtml}
        </tr>
      </thead>
      <tbody>
        ${rowsHtml}
        ${summaryHtml}
      </tbody>
    </table>

    <div class="sign-area">
      <div class="sign-note">备注 / 现场改动说明：${escapeHtml(props.order.remark || "")}</div>
      <div class="sign-grid">
        <div class="sign-row">
          <div class="sign-field">
            <span class="sign-label">发货人：</span>
            <span class="sign-line"></span>
          </div>
          <div class="sign-field">
            <span class="sign-label">送货人：</span>
            <span class="sign-line"></span>
          </div>
        </div>
        <div class="sign-row">
          <div class="sign-field">
            <span class="sign-label">客户签收(盖章)：</span>
            <span class="sign-line"></span>
          </div>
          <div class="sign-field">
            <span class="sign-label">${DELIVERY_DATE_LABELS.receipt}：</span>
            <span class="sign-date-blank sign-date-year"></span>
            <span class="sign-date-unit">年</span>
            <span class="sign-date-blank sign-date-md"></span>
            <span class="sign-date-unit">月</span>
            <span class="sign-date-blank sign-date-md"></span>
            <span class="sign-date-unit">日</span>
          </div>
        </div>
      </div>
    </div>
  </div>`;
}

function buildPrintableBodyHtml(): string {
  const sheets = copySheets.value;
  if (currentSpec.value.twoUpOnA4) {
    const pages = a4TwoUpPages.value;
    return pages
      .map((a4, idx) => {
        const isLast = idx === pages.length - 1;
        return `
  <div class="a4-page${isLast ? " is-last" : ""}">
    <div class="a4-slot">${buildSheetInnerHtml(a4.top)}</div>
    <div class="a4-cut-line"><span>沿虚线裁开</span></div>
    <div class="a4-slot">${a4.bottom ? buildSheetInnerHtml(a4.bottom) : ""}</div>
  </div>`;
      })
      .join("");
  }

  if (currentSpec.value.rotatedOnPrint) {
    return sheets
      .map((sheet, idx) => {
        const isLast = idx === sheets.length - 1;
        return `
  <div class="print-page is-rotated${isLast ? " is-last" : ""}">
    <div class="rotated-inner">${buildSheetInnerHtml(sheet)}</div>
  </div>`;
      })
      .join("");
  }

  return sheets
    .map((sheet, idx) => {
      const isLast = idx === sheets.length - 1;
      return `
  <div class="print-page${isLast ? " is-last" : ""}">
    ${buildSheetInnerHtml(sheet)}
  </div>`;
    })
    .join("");
}

function triggerPrint() {
  cleanupPrintFrame();

  const titlePrefix = companyName.value ? `${escapeHtml(companyName.value)}-` : "";
  const html = buildDeliveryPrintHtml({
    title: `${titlePrefix}A5送货单-${escapeHtml(props.order.code)}`,
    preset: paperPreset.value,
    sheetsHtml: buildPrintableBodyHtml(),
  });

  const iframe = document.createElement("iframe");
  iframe.style.position = "fixed";
  iframe.style.right = "0";
  iframe.style.bottom = "0";
  iframe.style.width = "0";
  iframe.style.height = "0";
  iframe.style.border = "0";
  iframe.style.visibility = "hidden";
  activePrintFrame = iframe;

  let printed = false;
  const runPrint = () => {
    if (printed || activePrintFrame !== iframe) return;
    printed = true;
    const win = iframe.contentWindow;
    if (!win) {
      cleanupPrintFrame();
      ElMessage.error("无法拉起浏览器打印窗口");
      return;
    }
    win.addEventListener("afterprint", cleanupPrintFrame, { once: true });
    // 保留充足兜底时间，避免用户在打印弹窗中切换设置时 iframe 被提前销毁
    activeCleanupTimer = window.setTimeout(cleanupPrintFrame, 120_000);
    window.setTimeout(() => {
      if (activePrintFrame !== iframe) return;
      win.focus();
      win.print();
    }, 120);
  };

  iframe.onload = runPrint;
  document.body.appendChild(iframe);
  iframe.srcdoc = html;
}

function prevPreviewPage() {
  if (clampedPreviewIndex.value > 0) {
    previewPageIndex.value = clampedPreviewIndex.value - 1;
  }
}

function nextPreviewPage() {
  if (clampedPreviewIndex.value < totalPreviewPages.value - 1) {
    previewPageIndex.value = clampedPreviewIndex.value + 1;
  }
}

onMounted(() => {
  void initPrintData();
});

onBeforeUnmount(() => {
  cleanupPrintFrame();
});
</script>

<template>
  <div v-loading="loading" class="print-dialog-wrap">
    <div class="print-toolbar">
      <div class="toolbar-row">
        <el-radio-group v-model="paperPreset" size="default">
          <el-radio-button
            v-for="presetKey in DELIVERY_PAPER_PRESETS"
            :key="presetKey"
            :value="presetKey"
          >
            {{ DELIVERY_PAPER_SPECS[presetKey].shortLabel }}
          </el-radio-button>
        </el-radio-group>
      </div>
      <div class="toolbar-row toolbar-row-between">
        <el-radio-group v-model="copyPreset" size="default">
          <el-radio-button :value="1">1 联（单联）</el-radio-button>
          <el-radio-button :value="2">2 联（存根 + 随货）</el-radio-button>
          <el-radio-button :value="3">3 联（存根 + 随货 + 回执）</el-radio-button>
        </el-radio-group>
        <el-button type="primary" icon="Printer" @click="triggerPrint()">
          打印送货单
        </el-button>
      </div>
    </div>

    <el-alert
      type="info"
      :closable="false"
      show-icon
      class="print-hint-alert"
      :title="currentSpec.browserHint"
    />

    <el-alert
      v-if="!loading && !companyName"
      type="warning"
      :closable="false"
      show-icon
      class="company-warn"
      title="暂未获取到本企业完整名称，请确认系统企业信息已配置，以便在送货单抬头展示。"
    />

    <div class="preview-pager">
      <div class="pager-summary">
        <span>
          当前预览：
          <b>{{ currentSpec.label }}</b>
          （共 {{ totalPreviewPages }} 页实体纸 · {{ materials.length }} 项物料）
        </span>
        <el-tag v-if="currentSpec.rotatedOnPrint" size="small" type="success">
          打印时自动旋转 90° 贴合 A5 纵向纸
        </el-tag>
      </div>
      <div v-if="totalPreviewPages > 1" class="pager-controls">
        <el-button size="small" :disabled="clampedPreviewIndex <= 0" @click="prevPreviewPage">
          上一页
        </el-button>
        <span class="pager-index">
          第 {{ clampedPreviewIndex + 1 }} / {{ totalPreviewPages }} 页
        </span>
        <el-button
          size="small"
          :disabled="clampedPreviewIndex >= totalPreviewPages - 1"
          @click="nextPreviewPage"
        >
          下一页
        </el-button>
      </div>
    </div>

    <div class="preview-stage">
      <!-- A4 一页两联预览 -->
      <div
        v-if="currentSpec.twoUpOnA4 && activeA4Page"
        class="paper-a4-sheet"
      >
        <div
          v-for="(slot, slotIdx) in [activeA4Page.top, activeA4Page.bottom]"
          :key="slotIdx"
          class="a4-preview-block"
        >
          <div v-if="slotIdx === 1" class="a4-preview-cut">
            <span>沿虚线裁开</span>
          </div>
          <div class="a4-preview-slot">
            <template v-if="slot">
              <div class="sheet-header">
                <div class="sheet-title-block">
                  <div v-if="companyName" class="sheet-company">{{ companyName }}</div>
                  <div class="sheet-title-line">
                    <span class="sheet-title">送 货 单</span>
                    <span class="sheet-copy-tag">{{ slot.copyLabel }}</span>
                    <span v-if="slot.page.totalPages > 1" class="sheet-page-tag">
                      第 {{ slot.page.pageNumber }}/{{ slot.page.totalPages }} 页
                    </span>
                  </div>
                  <div class="sheet-tip">
                    【系统已建单】App 扫码可查询本单与办理签收；财务请在【待核价】核验，切勿重复补录。
                  </div>
                  <div class="sheet-meta">
                    <span><b>单号：</b>{{ order.code }}</span>
                    <span><b>类型：</b>{{ order.type }}</span>
                    <span><b>{{ DELIVERY_DATE_LABELS.outbound }}：</b>{{ DateFormat(order.departure_time || order.created_at || 0) }}</span>
                    <span class="sheet-meta-customer"><b>客户：</b>{{ order.customer_name }}</span>
                  </div>
                </div>
                <div class="sheet-qr">
                  <img v-if="qrDataUrl" :src="qrDataUrl" alt="单号二维码" />
                  <div class="sheet-qr-hint">App 扫码查单 / 签收</div>
                  <div class="sheet-qr-code">{{ order.code }}</div>
                </div>
              </div>

              <table class="sheet-table">
                <thead>
                  <tr>
                    <th
                      v-for="col in DELIVERY_TABLE_COLUMNS"
                      :key="col.key"
                      :style="{ width: `${col.widthPct}%` }"
                    >
                      {{ col.label }}
                    </th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="(m, idx) in slot.page.items" :key="`${slotIdx}-${m.id || m.material_id}-${idx}`">
                    <td class="c col-compact">{{ slot.page.startIndex + idx }}</td>
                    <td>{{ m.name }}</td>
                    <td>{{ m.model }}</td>
                    <td>{{ m.specification }}</td>
                    <td class="c col-compact">{{ m.unit }}</td>
                    <td class="r b">{{ m.quantity }}</td>
                    <td class="c"></td>
                    <td></td>
                  </tr>
                  <tr v-if="slot.page.isLastPage" class="summary-row b">
                    <td colspan="5" class="r">合计（共 {{ materials.length }} 项）</td>
                    <td class="r">{{ Number(totalQty.toFixed(3)) }}</td>
                    <td colspan="2"></td>
                  </tr>
                  <tr v-else class="summary-row b">
                    <td colspan="8" class="r">
                      本页小计 {{ slot.page.items.length }} 项（接下页 · 第 {{ slot.page.pageNumber }}/{{ slot.page.totalPages }} 页）
                    </td>
                  </tr>
                </tbody>
              </table>

              <div class="sheet-footer">
                <div class="sheet-note">备注 / 现场改动说明：{{ order.remark || "" }}</div>
                <div class="sheet-sign-grid">
                  <div class="sheet-sign-row">
                    <div class="sheet-sign-field">
                      <span class="sheet-sign-label">发货人：</span>
                      <span class="sheet-sign-line" />
                    </div>
                    <div class="sheet-sign-field">
                      <span class="sheet-sign-label">送货人：</span>
                      <span class="sheet-sign-line" />
                    </div>
                  </div>
                  <div class="sheet-sign-row">
                    <div class="sheet-sign-field">
                      <span class="sheet-sign-label">客户签收(盖章)：</span>
                      <span class="sheet-sign-line" />
                    </div>
                    <div class="sheet-sign-field">
                      <span class="sheet-sign-label">{{ DELIVERY_DATE_LABELS.receipt }}：</span>
                      <span class="sheet-date-blank sheet-date-year" />
                      <span class="sheet-date-unit">年</span>
                      <span class="sheet-date-blank sheet-date-md" />
                      <span class="sheet-date-unit">月</span>
                      <span class="sheet-date-blank sheet-date-md" />
                      <span class="sheet-date-unit">日</span>
                    </div>
                  </div>
                </div>
              </div>
            </template>
            <div v-else class="a4-empty-slot">下半联留白</div>
          </div>
        </div>
      </div>

      <!-- 单张 A5 预览（屏幕按正向可读尺寸展示，方便核对） -->
      <div
        v-else-if="activeSingleSheet"
        class="paper-sheet"
        :class="{ 'is-portrait': isPortraitSheet }"
        :style="{
          width: `${currentSpec.contentWidthMm}mm`,
          minHeight: `${currentSpec.contentHeightMm}mm`,
        }"
      >
        <div class="sheet-header">
          <div class="sheet-title-block">
            <div v-if="companyName" class="sheet-company">{{ companyName }}</div>
            <div class="sheet-title-line">
              <span class="sheet-title">送 货 单</span>
              <span class="sheet-copy-tag">{{ activeSingleSheet.copyLabel }}</span>
              <span v-if="activeSingleSheet.page.totalPages > 1" class="sheet-page-tag">
                第 {{ activeSingleSheet.page.pageNumber }}/{{ activeSingleSheet.page.totalPages }} 页
              </span>
            </div>
            <div class="sheet-tip">
              【系统已建单】App 扫码可查询本单与办理签收；财务请在【待核价】核验，切勿重复补录。
            </div>
            <div class="sheet-meta">
              <span><b>单号：</b>{{ order.code }}</span>
              <span><b>类型：</b>{{ order.type }}</span>
              <span><b>{{ DELIVERY_DATE_LABELS.outbound }}：</b>{{ DateFormat(order.departure_time || order.created_at || 0) }}</span>
              <span class="sheet-meta-customer"><b>客户：</b>{{ order.customer_name }}</span>
            </div>
          </div>
          <div class="sheet-qr">
            <img v-if="qrDataUrl" :src="qrDataUrl" alt="单号二维码" />
            <div class="sheet-qr-hint">App 扫码查单 / 签收</div>
            <div class="sheet-qr-code">{{ order.code }}</div>
          </div>
        </div>

        <table class="sheet-table">
          <thead>
            <tr>
              <th
                v-for="col in DELIVERY_TABLE_COLUMNS"
                :key="col.key"
                :style="{ width: `${col.widthPct}%` }"
              >
                {{ col.label }}
              </th>
            </tr>
          </thead>
          <tbody>
            <tr
              v-for="(m, idx) in activeSingleSheet.page.items"
              :key="`${m.id || m.material_id}-${idx}`"
            >
              <td class="c col-compact">{{ activeSingleSheet.page.startIndex + idx }}</td>
              <td>{{ m.name }}</td>
              <td>{{ m.model }}</td>
              <td>{{ m.specification }}</td>
              <td class="c col-compact">{{ m.unit }}</td>
              <td class="r b">{{ m.quantity }}</td>
              <td class="c"></td>
              <td></td>
            </tr>
            <tr v-if="activeSingleSheet.page.isLastPage" class="summary-row b">
              <td colspan="5" class="r">合计（共 {{ materials.length }} 项）</td>
              <td class="r">{{ Number(totalQty.toFixed(3)) }}</td>
              <td colspan="2"></td>
            </tr>
            <tr v-else class="summary-row b">
              <td colspan="8" class="r">
                本页小计 {{ activeSingleSheet.page.items.length }} 项（接下页 · 第 {{ activeSingleSheet.page.pageNumber }}/{{ activeSingleSheet.page.totalPages }} 页）
              </td>
            </tr>
          </tbody>
        </table>

        <div class="sheet-footer">
          <div class="sheet-note">备注 / 现场改动说明：{{ order.remark || "" }}</div>
          <div class="sheet-sign-grid">
            <div class="sheet-sign-row">
              <div class="sheet-sign-field">
                <span class="sheet-sign-label">发货人：</span>
                <span class="sheet-sign-line" />
              </div>
              <div class="sheet-sign-field">
                <span class="sheet-sign-label">送货人：</span>
                <span class="sheet-sign-line" />
              </div>
            </div>
            <div class="sheet-sign-row">
              <div class="sheet-sign-field">
                <span class="sheet-sign-label">客户签收(盖章)：</span>
                <span class="sheet-sign-line" />
              </div>
              <div class="sheet-sign-field">
                <span class="sheet-sign-label">{{ DELIVERY_DATE_LABELS.receipt }}：</span>
                <span class="sheet-date-blank sheet-date-year" />
                <span class="sheet-date-unit">年</span>
                <span class="sheet-date-blank sheet-date-md" />
                <span class="sheet-date-unit">月</span>
                <span class="sheet-date-blank sheet-date-md" />
                <span class="sheet-date-unit">日</span>
              </div>
            </div>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped lang="scss">
.print-toolbar {
  display: flex;
  flex-direction: column;
  gap: 10px;
  margin-bottom: 10px;
}

.toolbar-row {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
  align-items: center;
}

.toolbar-row-between {
  justify-content: space-between;
}

.print-hint-alert,
.company-warn {
  margin-bottom: 10px;
}

.preview-pager {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 10px;
  font-size: 13px;
  color: var(--zs-ink-secondary);
}

.pager-summary {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  align-items: center;
}

.pager-controls {
  display: flex;
  gap: 8px;
  align-items: center;
}

.pager-index {
  min-width: 78px;
  font-weight: 600;
  text-align: center;
}

.preview-stage {
  display: flex;
  justify-content: center;
  max-height: 62vh;
  padding: 16px;
  overflow: auto;
  background-color: var(--zs-surface-subtle);
  border: 1px solid var(--zs-border);
  border-radius: var(--zs-radius-sm);
}

.paper-sheet {
  box-sizing: border-box;
  display: flex;
  flex-direction: column;
  padding: 6mm 7mm;
  font-family: "Microsoft YaHei", "PingFang SC", sans-serif;
  font-size: 11.5px;
  color: #111827;
  background: #fff;
  box-shadow: 0 2px 10px rgb(0 0 0 / 12%);
}

.paper-a4-sheet {
  box-sizing: border-box;
  display: flex;
  flex-direction: column;
  width: 210mm;
  min-height: 297mm;
  font-family: "Microsoft YaHei", "PingFang SC", sans-serif;
  font-size: 11px;
  color: #111827;
  background: #fff;
  box-shadow: 0 2px 10px rgb(0 0 0 / 12%);
}

.a4-preview-block {
  display: flex;
  flex-direction: column;
}

.a4-preview-slot {
  box-sizing: border-box;
  display: flex;
  flex-direction: column;
  height: 148mm;
  padding: 5.5mm 7mm;
  overflow: hidden;
}

.a4-preview-cut {
  position: relative;
  height: 1mm;
  border-top: 1px dashed #6b7280;

  span {
    position: absolute;
    top: -8px;
    right: 8mm;
    padding: 0 4px;
    font-size: 10px;
    color: #6b7280;
    background: #fff;
  }
}

.a4-empty-slot {
  display: flex;
  flex: 1;
  align-items: center;
  justify-content: center;
  color: #9ca3af;
  border: 1px dashed #e5e7eb;
  border-radius: 4px;
}

.sheet-header {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  padding-bottom: 5px;
  margin-bottom: 6px;
  border-bottom: 1.5px solid #111827;
}

.sheet-title-block {
  flex: 1;
  min-width: 0;
}

.sheet-company {
  margin-bottom: 2px;
  font-size: 14.5px;
  font-weight: 700;
  line-height: 1.3;
  color: #111827;
  letter-spacing: 0.6px;
}

.sheet-title-line {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  align-items: baseline;
  margin-bottom: 3px;
}

.sheet-title {
  font-size: 18px;
  font-weight: 700;
  letter-spacing: 5px;
}

.sheet-copy-tag {
  padding: 1px 6px;
  font-size: 11px;
  font-weight: 600;
  border: 1px solid #374151;
  border-radius: 3px;
}

.sheet-page-tag {
  font-size: 10.5px;
  font-weight: 600;
  color: #374151;
}

.sheet-tip {
  margin-bottom: 4px;
  font-size: 10px;
  color: #374151;
}

.sheet-meta {
  display: flex;
  flex-wrap: wrap;
  gap: 3px 14px;
}

.sheet-meta-customer {
  flex-basis: 100%;
}

.sheet-qr {
  flex-shrink: 0;
  width: 26mm;
  margin-left: 8px;
  text-align: center;

  img {
    display: block;
    width: 20mm;
    height: 20mm;
    margin: 0 auto;
    image-rendering: pixelated;
  }
}

.sheet-qr-hint {
  margin-top: 1px;
  font-size: 8.5px;
  font-weight: 600;
  color: #111827;
}

.sheet-qr-code {
  font-size: 8.5px;
  color: #374151;
  word-break: break-all;
}

.sheet-table {
  width: 100%;
  table-layout: fixed;
  border-collapse: collapse;

  th,
  td {
    padding: 3.5px 4.5px;
    font-size: 11px;
    word-break: break-all;
    border: 1px solid #1f2937;
  }

  th {
    padding: 3.5px 1.5px;
    font-weight: 700;
    text-align: center;
    background: #f3f4f6;
  }

  .col-compact {
    padding: 3.5px 2px;
  }

  .summary-row td {
    background: #f9fafb;
  }

  .c {
    text-align: center;
  }

  .r {
    text-align: right;
  }

  .b {
    font-weight: 700;
  }
}

.sheet-footer {
  padding-top: 8px;
  margin-top: auto;
  font-size: 11px;
}

.sheet-note {
  padding-bottom: 4px;
  margin-bottom: 8px;
  border-bottom: 1px solid #374151;
}

.sheet-sign-grid {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.sheet-sign-row {
  display: grid;
  grid-template-columns: minmax(0, 1fr) 80mm;
  gap: 10mm;
  align-items: end;
}

.sheet-sign-field {
  display: flex;
  align-items: flex-end;
  min-width: 0;
  font-weight: 600;
  line-height: 1.3;
  white-space: nowrap;
}

.sheet-sign-label {
  flex-shrink: 0;
}

.sheet-sign-line {
  flex: 1;
  min-width: 18mm;
  height: 1em;
  margin-bottom: 1.5px;
  border-bottom: 1px solid #111827;
}

.sheet-date-blank {
  display: inline-block;
  height: 1em;
  margin-bottom: 1.5px;
  border-bottom: 1px solid #111827;
}

.sheet-date-year {
  flex: 1.5 1 18mm;
  min-width: 18mm;
}

.sheet-date-md {
  flex: 1 1 12mm;
  min-width: 12mm;
}

.sheet-date-unit {
  flex-shrink: 0;
  padding: 0 2px;

  &:last-child {
    padding-right: 0;
  }
}

.paper-sheet.is-portrait {
  .sheet-sign-row {
    grid-template-columns: minmax(0, 1fr) 68mm;
    gap: 6mm;
  }

  .sheet-date-year {
    flex: 1.5 1 16mm;
    min-width: 16mm;
  }

  .sheet-date-md {
    flex: 1 1 11mm;
    min-width: 11mm;
  }
}
</style>
