<script setup lang="ts">
import { computed, onMounted, ref } from "vue";
import { ElMessage } from "element-plus";
import QRCode from "qrcode";
import { reqOutboundOrderMaterials } from "@/api/outbound";
import type { OutboundOrder, OutboundOrderMaterial } from "@/api/outbound/types.ts";
import { DateFormat } from "@/utils/time.ts";

defineOptions({ name: "OutboundDeliveryPrint" });

const props = defineProps<{
  order: OutboundOrder;
}>();

const emit = defineEmits<{
  close: [];
}>();

type PaperPreset = "a5_landscape" | "a5_portrait";
type CopyPreset = 1 | 2 | 3;

const paperPreset = ref<PaperPreset>("a5_landscape");
const copyPreset = ref<CopyPreset>(2);
const loading = ref(false);
const materials = ref<OutboundOrderMaterial[]>([]);
const qrDataUrl = ref("");

const paperSpecs: Record<
  PaperPreset,
  { label: string; cssSize: string; widthMm: number; heightMm: number }
> = {
  a5_landscape: {
    label: "A5 横向 (210×148mm · 激光推荐)",
    cssSize: "A5 landscape",
    widthMm: 210,
    heightMm: 148,
  },
  a5_portrait: {
    label: "A5 纵向 (148×210mm)",
    cssSize: "A5 portrait",
    widthMm: 148,
    heightMm: 210,
  },
};

const copyLabelsMap: Record<CopyPreset, string[]> = {
  1: ["无价联"],
  2: ["第一联：仓库存根", "第二联：随货签收联"],
  3: ["第一联：仓库存根", "第二联：随货同行", "第三联：客户签收回执"],
};

const activeCopyLabels = computed(() => copyLabelsMap[copyPreset.value]);

const totalQty = computed(() =>
  materials.value.reduce((acc, m) => acc + Number(m.quantity || 0), 0),
);

function escapeHtml(text: string | number | undefined): string {
  return String(text ?? "")
    .replace(/&/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;");
}

async function initPrintData() {
  loading.value = true;
  try {
    const fallbackMaterials = Array.isArray(props.order.materials)
      ? [...props.order.materials].sort((a, b) => a.index - b.index)
      : [];
    const [matRes, qrUrl] = await Promise.all([
      reqOutboundOrderMaterials({ order_code: props.order.code }).catch(() => null),
      QRCode.toDataURL(props.order.code, {
        errorCorrectionLevel: "Q",
        margin: 1,
        width: 260,
        color: { dark: "#000000", light: "#FFFFFF" },
      }),
    ]);
    qrDataUrl.value = qrUrl;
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

function buildCopyHtml(copyLabel: string, isLast: boolean): string {
  const rowsHtml = materials.value
    .map(
      (m, idx) => `
      <tr>
        <td class="c">${idx + 1}</td>
        <td>${escapeHtml(m.name)}</td>
        <td>${escapeHtml(m.model)}</td>
        <td>${escapeHtml(m.specification)}</td>
        <td class="c">${escapeHtml(m.unit)}</td>
        <td class="r b">${escapeHtml(m.quantity)}</td>
        <td class="c"></td>
        <td></td>
      </tr>`,
    )
    .join("");

  return `
  <div class="sheet${isLast ? "" : " page-break"}">
    <div class="header">
      <div class="title-block">
        <div class="title-line">
          <span class="title">送 货 单</span>
          <span class="copy-tag">${escapeHtml(copyLabel)}</span>
        </div>
        <div class="tip">【系统已建单】App 扫码可查询本单与办理签收；财务请在【待核价】核验，切勿重复补录。</div>
        <div class="meta-grid">
          <span><b>单号：</b>${escapeHtml(props.order.code)}</span>
          <span><b>类型：</b>${escapeHtml(props.order.type)}</span>
          <span><b>日期：</b>${escapeHtml(DateFormat(props.order.departure_time || props.order.created_at || 0))}</span>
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
          <th style="width: 6%">序</th>
          <th style="width: 22%">物料名称</th>
          <th style="width: 19%">型号</th>
          <th style="width: 17%">规格</th>
          <th style="width: 7%">单位</th>
          <th style="width: 10%">发货数量</th>
          <th style="width: 10%">实收(改)</th>
          <th style="width: 9%">备注</th>
        </tr>
      </thead>
      <tbody>
        ${rowsHtml}
        <tr class="summary-row">
          <td colspan="5" class="r">合计（共 ${materials.value.length} 项）</td>
          <td class="r">${escapeHtml(Number(totalQty.value.toFixed(3)))}</td>
          <td colspan="2"></td>
        </tr>
      </tbody>
    </table>

    <div class="sign-area">
      <div class="sign-note">备注 / 现场改动说明：${escapeHtml(props.order.remark || "")}</div>
      <div class="sign-row">
        <span>发货人：____________</span>
        <span>送货人：____________</span>
        <span>客户签收(盖章)：________________</span>
        <span>日期：____年__月__日</span>
      </div>
    </div>
  </div>`;
}

function printNow() {
  const spec = paperSpecs[paperPreset.value];
  const sheetsHtml = activeCopyLabels.value
    .map((label, idx) => buildCopyHtml(label, idx === activeCopyLabels.value.length - 1))
    .join("");

  const html = `<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8" />
<title>A5送货单-${escapeHtml(props.order.code)}</title>
<style>
  @page { size: ${spec.cssSize}; margin: 6mm 7mm; }
  * { box-sizing: border-box; -webkit-print-color-adjust: exact; print-color-adjust: exact; }
  body { margin: 0; color: #111827; background: #fff; font-family: "Microsoft YaHei", "PingFang SC", "SimHei", sans-serif; font-size: 11.5px; line-height: 1.4; }
  .sheet { width: 100%; }
  .page-break { page-break-after: always; break-after: page; }
  .header { display: flex; justify-content: space-between; align-items: flex-start; border-bottom: 1.5px solid #111827; padding-bottom: 5px; margin-bottom: 7px; }
  .title-block { flex: 1; min-width: 0; }
  .title-line { display: flex; align-items: baseline; gap: 10px; margin-bottom: 3px; }
  .title { font-size: 19px; font-weight: 700; letter-spacing: 5px; }
  .copy-tag { font-size: 11px; font-weight: 600; border: 1px solid #374151; padding: 1px 6px; border-radius: 3px; }
  .tip { font-size: 10px; color: #374151; margin-bottom: 5px; }
  .meta-grid { display: flex; flex-wrap: wrap; gap: 4px 16px; font-size: 11.5px; }
  .meta-customer { flex-basis: 100%; }
  .qr-box { width: 28mm; text-align: center; margin-left: 8px; flex-shrink: 0; }
  .qr-box img { width: 22mm; height: 22mm; display: block; margin: 0 auto; image-rendering: pixelated; }
  .qr-hint { font-size: 8.5px; font-weight: 600; margin-top: 1px; color: #111827; }
  .qr-code-text { font-size: 8.5px; word-break: break-all; color: #374151; }
  table { width: 100%; border-collapse: collapse; margin-top: 4px; table-layout: fixed; }
  thead { display: table-header-group; }
  tr { page-break-inside: avoid; }
  th, td { border: 1px solid #1f2937; padding: 4px 5px; font-size: 11px; word-break: break-all; }
  th { font-weight: 700; text-align: center; background: #f3f4f6; }
  .c { text-align: center; }
  .r { text-align: right; }
  .b { font-weight: 700; }
  .summary-row td { font-weight: 700; background: #f9fafb; }
  .sign-area { margin-top: 9px; font-size: 11px; }
  .sign-note { border-bottom: 1px solid #374151; padding-bottom: 4px; margin-bottom: 9px; }
  .sign-row { display: flex; justify-content: space-between; gap: 8px; flex-wrap: wrap; }
</style>
</head>
<body>
  ${sheetsHtml}
</body>
</html>`;

  const iframe = document.createElement("iframe");
  iframe.style.position = "fixed";
  iframe.style.right = "0";
  iframe.style.bottom = "0";
  iframe.style.width = "0";
  iframe.style.height = "0";
  iframe.style.border = "0";
  document.body.appendChild(iframe);

  const doc = iframe.contentWindow?.document;
  if (!doc || !iframe.contentWindow) {
    document.body.removeChild(iframe);
    ElMessage.error("无法拉起浏览器打印窗口");
    return;
  }
  doc.open();
  doc.write(html);
  doc.close();
  iframe.onload = () => {
    setTimeout(() => {
      iframe.contentWindow?.focus();
      iframe.contentWindow?.print();
      setTimeout(() => {
        if (iframe.parentNode) iframe.parentNode.removeChild(iframe);
      }, 1000);
    }, 150);
  };
}

onMounted(() => {
  void initPrintData();
});
</script>

<template>
  <div v-loading="loading" class="print-dialog-wrap">
    <div class="print-toolbar">
      <div class="toolbar-controls">
        <el-radio-group v-model="paperPreset" size="default">
          <el-radio-button value="a5_landscape">{{ paperSpecs.a5_landscape.label }}</el-radio-button>
          <el-radio-button value="a5_portrait">{{ paperSpecs.a5_portrait.label }}</el-radio-button>
        </el-radio-group>
        <el-radio-group v-model="copyPreset" size="default">
          <el-radio-button :value="1">1 份（单联）</el-radio-button>
          <el-radio-button :value="2">2 份（存根 + 随货）</el-radio-button>
          <el-radio-button :value="3">3 份（存根 + 随货 + 回执）</el-radio-button>
        </el-radio-group>
      </div>
      <div class="toolbar-actions">
        <el-button @click="emit('close')">关闭</el-button>
        <el-button type="primary" icon="Printer" @click="printNow">打印 A5 送货单</el-button>
      </div>
    </div>

    <div class="preview-stage">
      <div
        class="paper-sheet"
        :style="{
          width: `${paperSpecs[paperPreset].widthMm}mm`,
          minHeight: `${paperSpecs[paperPreset].heightMm}mm`,
        }"
      >
        <div class="sheet-header">
          <div class="sheet-title-block">
            <div class="sheet-title-line">
              <span class="sheet-title">送 货 单</span>
              <span class="sheet-copy-tag">{{ activeCopyLabels[0] }}</span>
            </div>
            <div class="sheet-tip">
              【系统已建单】App 扫码可查询本单与办理签收；财务请在【待核价】核验，切勿重复补录。
            </div>
            <div class="sheet-meta">
              <span><b>单号：</b>{{ order.code }}</span>
              <span><b>类型：</b>{{ order.type }}</span>
              <span><b>日期：</b>{{ DateFormat(order.departure_time || order.created_at || 0) }}</span>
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
              <th style="width: 6%">序</th>
              <th style="width: 22%">物料名称</th>
              <th style="width: 19%">型号</th>
              <th style="width: 17%">规格</th>
              <th style="width: 7%">单位</th>
              <th style="width: 10%">发货数量</th>
              <th style="width: 10%">实收(改)</th>
              <th style="width: 9%">备注</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="(m, idx) in materials" :key="m.id || m.material_id">
              <td class="c">{{ idx + 1 }}</td>
              <td>{{ m.name }}</td>
              <td>{{ m.model }}</td>
              <td>{{ m.specification }}</td>
              <td class="c">{{ m.unit }}</td>
              <td class="r b">{{ m.quantity }}</td>
              <td class="c"></td>
              <td></td>
            </tr>
            <tr class="summary-row b">
              <td colspan="5" class="r">合计（共 {{ materials.length }} 项）</td>
              <td class="r">{{ Number(totalQty.toFixed(3)) }}</td>
              <td colspan="2"></td>
            </tr>
          </tbody>
        </table>

        <div class="sheet-footer">
          <div class="sheet-note">备注 / 现场改动说明：{{ order.remark || "" }}</div>
          <div class="sheet-signs">
            <span>发货人：____________</span>
            <span>送货人：____________</span>
            <span>客户签收(盖章)：________________</span>
            <span>日期：____年__月__日</span>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped lang="scss">
.print-toolbar {
  display: flex;
  justify-content: space-between;
  align-items: center;
  flex-wrap: wrap;
  gap: 10px;
  margin-bottom: 14px;
}

.toolbar-controls {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
}

.toolbar-actions {
  display: flex;
  gap: 8px;
}

.preview-stage {
  background: #f2f3f5;
  padding: 16px;
  overflow: auto;
  display: flex;
  justify-content: center;
  border-radius: 6px;
}

.paper-sheet {
  background: #fff;
  color: #111827;
  padding: 6mm 7mm;
  box-shadow: 0 2px 10px rgba(0, 0, 0, 0.12);
  font-family: "Microsoft YaHei", "PingFang SC", sans-serif;
  font-size: 12px;
}

.sheet-header {
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  border-bottom: 1.5px solid #111827;
  padding-bottom: 5px;
  margin-bottom: 7px;
}

.sheet-title-block {
  flex: 1;
  min-width: 0;
}

.sheet-title-line {
  display: flex;
  align-items: baseline;
  gap: 10px;
  margin-bottom: 3px;
}

.sheet-title {
  font-size: 19px;
  font-weight: 700;
  letter-spacing: 5px;
}

.sheet-copy-tag {
  font-size: 11px;
  font-weight: 600;
  border: 1px solid #374151;
  padding: 1px 6px;
  border-radius: 3px;
}

.sheet-tip {
  font-size: 10px;
  color: #374151;
  margin-bottom: 5px;
}

.sheet-meta {
  display: flex;
  flex-wrap: wrap;
  gap: 4px 16px;
}

.sheet-meta-customer {
  flex-basis: 100%;
}

.sheet-qr {
  width: 28mm;
  text-align: center;
  margin-left: 8px;
  flex-shrink: 0;
  img {
    width: 22mm;
    height: 22mm;
    display: block;
    margin: 0 auto;
    image-rendering: pixelated;
  }
}

.sheet-qr-hint {
  font-size: 9px;
  font-weight: 600;
  margin-top: 1px;
  color: #111827;
}

.sheet-qr-code {
  font-size: 9px;
  word-break: break-all;
  color: #374151;
}

.sheet-table {
  width: 100%;
  border-collapse: collapse;
  table-layout: fixed;
  th,
  td {
    border: 1px solid #1f2937;
    padding: 4px 5px;
    font-size: 11.5px;
    word-break: break-all;
  }
  th {
    text-align: center;
    font-weight: 700;
    background: #f3f4f6;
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
  margin-top: 10px;
}

.sheet-note {
  border-bottom: 1px solid #374151;
  padding-bottom: 4px;
  margin-bottom: 10px;
}

.sheet-signs {
  display: flex;
  justify-content: space-between;
  gap: 8px;
  flex-wrap: wrap;
}
</style>
