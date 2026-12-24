<script setup lang="ts">
import { computed, ref, watch } from "vue";
import QRCode from "qrcode";

defineOptions({ name: "OutboundOrderQrCode" });

const props = withDefaults(
  defineProps<{
    code: string;
    customerName?: string;
    subtitle?: string;
    status?: string;
    size?: number;
    showCaption?: boolean;
    altPrefix?: string;
    hint?: string;
  }>(),
  {
    customerName: "",
    subtitle: "",
    status: "",
    size: 160,
    showCaption: true,
    altPrefix: "出库单二维码",
    hint: "App 扫码查询 / 办理签收",
  },
);

const qrDataUrl = ref("");
const displaySub = computed(() => props.subtitle || props.customerName);

async function generate(value: string) {
  const clean = String(value || "").trim();
  if (!clean) {
    qrDataUrl.value = "";
    return;
  }
  try {
    qrDataUrl.value = await QRCode.toDataURL(clean, {
      errorCorrectionLevel: "Q",
      margin: 1,
      width: Math.max(220, props.size * 2),
      color: { dark: "#000000", light: "#FFFFFF" },
    });
  } catch {
    qrDataUrl.value = "";
  }
}

watch(
  () => [props.code, props.size] as const,
  ([val]) => {
    void generate(val);
  },
  { immediate: true },
);
</script>

<template>
  <div class="order-qr-card">
    <div
      class="order-qr-frame"
      :style="{ width: `${size}px`, height: `${size}px` }"
    >
      <img
        v-if="qrDataUrl"
        :src="qrDataUrl"
        :alt="`${altPrefix} ${code}`"
        class="order-qr-img"
      />
      <span v-else class="order-qr-empty">无单号</span>
    </div>
    <template v-if="showCaption">
      <div class="order-qr-code">{{ code }}</div>
      <div v-if="displaySub" class="order-qr-sub">{{ displaySub }}</div>
      <div v-if="hint" class="order-qr-hint">{{ hint }}</div>
    </template>
  </div>
</template>

<style scoped lang="scss">
.order-qr-card {
  display: inline-flex;
  flex-direction: column;
  align-items: center;
  text-align: center;
}

.order-qr-frame {
  background: #fff;
  border: 1px solid #e4e7ed;
  border-radius: 8px;
  padding: 6px;
  box-sizing: border-box;
  display: flex;
  align-items: center;
  justify-content: center;
}

.order-qr-img {
  width: 100%;
  height: 100%;
  display: block;
  image-rendering: pixelated;
}

.order-qr-empty {
  font-size: 12px;
  color: #909399;
}

.order-qr-code {
  margin-top: 6px;
  font-size: 13px;
  font-weight: 700;
  color: var(--el-text-color-primary, #303133);
  word-break: break-all;
}

.order-qr-sub {
  margin-top: 2px;
  font-size: 12px;
  color: var(--el-text-color-regular, #606266);
}

.order-qr-hint {
  margin-top: 3px;
  font-size: 11px;
  color: #67c23a;
  font-weight: 600;
}
</style>
