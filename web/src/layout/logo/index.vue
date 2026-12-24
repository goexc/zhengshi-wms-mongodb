<script setup lang="ts">
import { computed } from "vue";
import { useRouter } from "vue-router";
import setting from "@/setting";
import useLayoutSettingStore from "@/store/modules/layout";
import { HOME_URL } from "@/config";

defineOptions({
  name: "LayoutLogo",
});

const router = useRouter();
const layoutSettingStore = useLayoutSettingStore();
const collapsed = computed(() => Boolean(layoutSettingStore.collapse));

const goHome = () => {
  void router.push(HOME_URL);
};
</script>

<template>
  <button
    v-if="setting.logoHidden"
    type="button"
    class="brand-logo"
    :class="{ collapsed }"
    :title="setting.title"
    @click="goHome"
  >
    <span class="brand-seal" aria-hidden="true">
      <svg viewBox="0 0 36 36" fill="none" class="seal-svg">
        <rect x="1.5" y="1.5" width="33" height="33" rx="7" fill="currentColor" fill-opacity="0.14" stroke="currentColor" stroke-width="1.75" />
        <rect x="4.5" y="4.5" width="27" height="27" rx="4.5" stroke="currentColor" stroke-opacity="0.4" stroke-width="0.9" stroke-dasharray="2.5 2" />
        <path d="M10.5 11.5H25.5M18 11.5V25.5M18 18.2H24.2M12.3 16.5V25.5M9.5 25.5H26.5" stroke="currentColor" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round" />
      </svg>
    </span>
    <span v-if="!collapsed" class="brand-copy">
      <span class="brand-title">{{ setting.title }}</span>
      <span class="brand-sub">凭证账簿工作台</span>
    </span>
  </button>
</template>

<style scoped lang="scss">
.brand-logo {
  display: flex;
  gap: 10px;
  align-items: center;
  width: 100%;
  height: $base-menu-logo-height;
  padding: 0 14px;
  text-align: left;
  cursor: pointer;
  background: transparent;
  border: none;
  border-bottom: 1px solid var(--zs-rail-divider);
  transition: background-color 0.16s ease;

  &:hover {
    background-color: rgb(255 255 255 / 4%);
  }

  &.collapsed {
    justify-content: center;
    padding: 0;
  }
}

.brand-seal {
  display: inline-flex;
  flex-shrink: 0;
  align-items: center;
  justify-content: center;
  width: 34px;
  height: 34px;
  color: var(--zs-rail-accent);
}

.seal-svg {
  width: 34px;
  height: 34px;
}

.brand-copy {
  display: flex;
  flex-direction: column;
  min-width: 0;
  line-height: 1.2;
}

.brand-title {
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: $base-logo-title-fontsize;
  font-weight: 700;
  color: var(--zs-rail-text-active);
  letter-spacing: 0.04em;
  white-space: nowrap;
}

.brand-sub {
  margin-top: 2px;
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: 11px;
  color: var(--zs-rail-muted);
  letter-spacing: 0.06em;
  white-space: nowrap;
}
</style>
