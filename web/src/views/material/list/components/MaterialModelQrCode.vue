<script setup lang="ts">
import { computed, ref, watch } from "vue";
import {
  canGenerateMaterialModelQrCode,
  normalizeMaterialModelForQr,
} from "@/utils/materialQr.ts";

defineOptions({ name: "MaterialModelQrCode" });

const props = withDefaults(
  defineProps<{
    model?: string;
    size?: number;
    margin?: number;
  }>(),
  {
    model: "",
    size: 44,
    margin: 1,
  },
);

const emit = defineEmits<{
  (e: "generated", dataUrl: string): void;
}>();

const qrDataUrl = ref<string>("");
let renderSeq = 0;

const cleanModel = computed(() => normalizeMaterialModelForQr(props.model));
const eligible = computed(() => canGenerateMaterialModelQrCode(props.model));

watch(
  () => [cleanModel.value, eligible.value, props.size, props.margin] as const,
  async ([text, canGenerate, size, margin]) => {
    const seq = ++renderSeq;
    if (!canGenerate || !text) {
      qrDataUrl.value = "";
      emit("generated", "");
      return;
    }

    const renderWidth = Math.max(160, size * 2);
    const cacheKey = `${text}|${renderWidth}|${margin}`;
    const cached = qrDataUrlCache.get(cacheKey);
    if (cached) {
      qrDataUrl.value = cached;
      emit("generated", cached);
      return;
    }

    try {
      const mod = await loadQrCodeModule();
      const qrApi = typeof mod.toDataURL === "function" ? mod : mod.default;
      if (!qrApi || typeof qrApi.toDataURL !== "function") {
        throw new Error("qrcode module unavailable");
      }
      const dataUrl = await qrApi.toDataURL(text, {
        errorCorrectionLevel: "M",
        margin,
        width: renderWidth,
        color: {
          dark: "#000000",
          light: "#FFFFFF",
        },
      });
      if (seq !== renderSeq) {
        return;
      }
      setQrCache(cacheKey, dataUrl);
      qrDataUrl.value = dataUrl;
      emit("generated", dataUrl);
    } catch {
      if (seq !== renderSeq) {
        return;
      }
      qrDataUrl.value = "";
      emit("generated", "");
    }
  },
  { immediate: true },
);
</script>

<script lang="ts">
type QrCodeModule = typeof import("qrcode") & {
  default?: typeof import("qrcode");
};

const MAX_QR_CACHE_SIZE = 300;
const qrDataUrlCache = new Map<string, string>();
let qrModulePromise: Promise<QrCodeModule> | null = null;

function loadQrCodeModule(): Promise<QrCodeModule> {
  if (!qrModulePromise) {
    qrModulePromise = (import("qrcode") as Promise<QrCodeModule>).catch((err) => {
      qrModulePromise = null;
      throw err;
    });
  }
  return qrModulePromise;
}

function setQrCache(key: string, value: string): void {
  if (qrDataUrlCache.size >= MAX_QR_CACHE_SIZE) {
    const oldestKey = qrDataUrlCache.keys().next().value;
    if (oldestKey !== undefined) {
      qrDataUrlCache.delete(oldestKey);
    }
  }
  qrDataUrlCache.set(key, value);
}
</script>

<template>
  <span
    v-if="eligible"
    class="material-qr-box"
    :style="{ width: `${size}px`, height: `${size}px` }"
  >
    <img
      v-if="qrDataUrl"
      :src="qrDataUrl"
      :alt="`型号二维码 ${cleanModel}`"
      class="material-qr-img"
    />
  </span>
</template>

<style scoped lang="scss">
.material-qr-box {
  box-sizing: border-box;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  overflow: hidden;
  background-color: #fff;
  border-radius: 3px;
}

.material-qr-img {
  display: block;
  width: 100%;
  height: 100%;
}
</style>
