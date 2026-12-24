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
    <span class="brand-badge">
      <img :src="setting.logo" :alt="setting.title" class="brand-logo-img" />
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

.brand-badge {
  display: inline-flex;
  flex-shrink: 0;
  align-items: center;
  justify-content: center;
  width: 36px;
  height: 36px;
  background-color: rgb(255 255 255 / 92%);
  border: 1px solid rgb(255 255 255 / 26%);
  border-radius: 9px;
  box-shadow: 0 2px 6px rgb(0 0 0 / 18%);
}

.brand-logo-img {
  display: block;
  width: 28px;
  height: 28px;
  object-fit: contain;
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
