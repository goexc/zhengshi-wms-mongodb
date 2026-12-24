<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { ElMessage } from "element-plus";
import type { AppVersionItem } from "@/api/app_version/types.ts";
import {
  formatApkFileSize,
  formatShortSha256,
  getAppVersionPlatformLabel,
} from "@/enums/app_version.ts";

const props = defineProps<{
  modelValue: boolean;
  item: AppVersionItem | null;
}>();

const emit = defineEmits<{
  (e: "update:modelValue", value: boolean): void;
}>();

const qrLoading = ref(false);
const qrDataUrl = ref("");
const qrError = ref("");
let qrSeq = 0;

const dialogVisible = computed({
  get: () => props.modelValue,
  set: (value: boolean) => emit("update:modelValue", value),
});

const resolveAbsoluteDownloadUrl = (rawUrl: string): string => {
  const trimmed = (rawUrl || "").trim();
  if (!trimmed) return "";
  if (/^https?:\/\//i.test(trimmed)) return trimmed;
  if (trimmed.startsWith("/") && !trimmed.startsWith("//")) {
    const serverBase = String(import.meta.env.VITE_SERVER || "")
      .trim()
      .replace(/\/+$/, "");
    if (/^https?:\/\//i.test(serverBase)) {
      return `${serverBase}${trimmed}`;
    }
    if (typeof window !== "undefined" && /^https?:$/i.test(window.location.protocol)) {
      return `${window.location.origin}${trimmed}`;
    }
  }
  return "";
};

const absoluteDownloadUrl = computed(() =>
  props.item ? resolveAbsoluteDownloadUrl(props.item.download_url) : "",
);

const dialogTitle = computed(() => {
  if (!props.item) return "扫码下载安装包";
  return `扫码下载 ${getAppVersionPlatformLabel(props.item.platform)} v${props.item.version_name} (${props.item.version_code})`;
});

const generateQr = async () => {
  const seq = ++qrSeq;
  qrDataUrl.value = "";
  qrError.value = "";
  const url = absoluteDownloadUrl.value;
  if (!url) {
    qrLoading.value = false;
    qrError.value = "下载地址无效或缺少域名配置，请检查后端 PublicBaseUrl 配置。";
    return;
  }
  qrLoading.value = true;
  try {
    const QRCode = (await import("qrcode")).default;
    const dataUrl = await QRCode.toDataURL(url, {
      width: 240,
      margin: 2,
      errorCorrectionLevel: "M",
      color: {
        dark: "#17212b",
        light: "#ffffff",
      },
    });
    if (seq !== qrSeq) return;
    qrDataUrl.value = dataUrl;
  } catch {
    if (seq !== qrSeq) return;
    qrError.value = "生成二维码失败，请直接复制下方下载链接使用。";
  } finally {
    if (seq === qrSeq) {
      qrLoading.value = false;
    }
  }
};

watch(
  () => [props.modelValue, props.item?.id, props.item?.download_url] as const,
  ([visible]) => {
    if (visible && props.item) {
      void generateQr();
    } else {
      ++qrSeq;
      qrLoading.value = false;
      qrDataUrl.value = "";
      qrError.value = "";
    }
  },
  { immediate: true },
);

const copyText = async (value: string, label: string) => {
  if (!value) return;
  try {
    await navigator.clipboard.writeText(value);
    ElMessage.success(`${label}已复制`);
  } catch {
    ElMessage.info(`${label}：${value}`);
  }
};

const openDirectDownload = () => {
  const url = absoluteDownloadUrl.value;
  if (!url) {
    ElMessage.error("下载地址协议不合法，已拦截打开");
    return;
  }
  window.open(url, "_blank", "noopener,noreferrer");
};

const saveQrImage = () => {
  if (!qrDataUrl.value || !props.item) return;
  const link = document.createElement("a");
  link.href = qrDataUrl.value;
  link.download = `ShuangxiWMS-v${props.item.version_name}-${props.item.version_code}-qrcode.png`;
  document.body.appendChild(link);
  link.click();
  document.body.removeChild(link);
};
</script>

<template>
  <el-dialog
    v-model="dialogVisible"
    :title="dialogTitle"
    width="460px"
    draggable
    destroy-on-close
  >
    <div v-if="item" class="qr-dialog-body">
      <div class="qr-box" v-loading="qrLoading">
        <img
          v-if="qrDataUrl"
          :src="qrDataUrl"
          alt="安装包下载二维码"
          class="qr-image"
        />
        <el-empty v-else-if="!qrLoading" :description="qrError || '暂无二维码'" :image-size="64" />
      </div>

      <el-alert
        type="info"
        :closable="false"
        show-icon
        class="qr-tip"
        title="适用于新手机首次装机：手机扫码下载并安装 APK；若通过微信扫码被拦截，请点击右上角「…」，选择「在默认浏览器中打开」。"
      />

      <div class="qr-meta">
        <div class="qr-meta-row">
          <span class="qr-meta-label">版本信息</span>
          <span>v{{ item.version_name }} (code: {{ item.version_code }}) · {{ formatApkFileSize(item.file_size) }}</span>
        </div>
        <div class="qr-meta-row">
          <span class="qr-meta-label">累计下载</span>
          <span>{{ item.download_count ?? 0 }} 次</span>
        </div>
        <div v-if="item.sha256" class="qr-meta-row">
          <span class="qr-meta-label">SHA-256</span>
          <span class="mono-text">{{ formatShortSha256(item.sha256) }}</span>
          <el-button link type="primary" size="small" @click="copyText(item.sha256, 'SHA-256')">
            复制
          </el-button>
        </div>
        <div v-if="absoluteDownloadUrl" class="qr-meta-row url-row">
          <span class="qr-meta-label">下载链接</span>
          <span class="url-text">{{ absoluteDownloadUrl }}</span>
          <el-button link type="primary" size="small" @click="copyText(absoluteDownloadUrl, '下载链接')">
            复制
          </el-button>
        </div>
      </div>

      <div class="qr-actions">
        <el-button :disabled="!qrDataUrl" @click="saveQrImage">保存二维码图片</el-button>
        <el-button type="primary" :disabled="!absoluteDownloadUrl" @click="openDirectDownload">
          浏览器直接下载
        </el-button>
      </div>
    </div>
  </el-dialog>
</template>

<style scoped lang="scss">
.qr-dialog-body {
  display: flex;
  flex-direction: column;
  gap: 14px;
  align-items: center;
}

.qr-box {
  display: flex;
  align-items: center;
  justify-content: center;
  width: 256px;
  height: 256px;
  background-color: #fff;
  border: 1px solid var(--zs-border);
  border-radius: var(--zs-radius-md);
}

.qr-image {
  display: block;
  width: 240px;
  height: 240px;
}

.qr-tip {
  width: 100%;
}

.qr-meta {
  display: flex;
  flex-direction: column;
  gap: 6px;
  width: 100%;
  padding: 10px 12px;
  font-size: 12px;
  color: var(--zs-ink);
  background-color: var(--zs-surface-subtle);
  border: 1px solid var(--zs-border);
  border-radius: var(--zs-radius-sm);
}

.qr-meta-row {
  display: flex;
  gap: 8px;
  align-items: center;
}

.url-row {
  align-items: flex-start;
}

.qr-meta-label {
  flex-shrink: 0;
  width: 58px;
  color: var(--zs-ink-muted);
}

.mono-text {
  font-family: var(--zs-font-num);
  color: var(--zs-ink-secondary);
}

.url-text {
  flex: 1;
  font-family: var(--zs-font-num);
  color: var(--zs-ink-secondary);
  word-break: break-all;
}

.qr-actions {
  display: flex;
  gap: 10px;
  justify-content: flex-end;
  width: 100%;
}
</style>
