<script setup lang="ts">
import { computed, ref } from "vue";
import { useRoute, useRouter } from "vue-router";
import { ElMessage } from "element-plus";
import useLayoutSettingStore from "@/store/modules/layout";
import { useUserStore } from "@/store/modules/user.ts";
import useSettingStore from "@/store/modules/setting.ts";
import { reqLogout } from "@/api/user";
import { getNavigationTitle } from "@/utils/menu.ts";
import { clearLocalSession } from "@/utils/authSession.ts";
import ChangePasswordDialog from "./components/ChangePasswordDialog.vue";

defineOptions({
  name: "LayoutTabBar",
});

const userStore = useUserStore();
const layoutSettingStore = useLayoutSettingStore();
const settingStore = useSettingStore();

const route = useRoute();
const router = useRouter();

const isDark = computed(() => settingStore.theme === "dark");
const displayName = computed(() => userStore.account.name?.trim() || "同事");
const avatarMonogram = computed(() => {
  const name = userStore.account.name?.trim() || "";
  return name ? name.slice(0, 1).toUpperCase() : "仓";
});

const breadcrumbRoutes = computed(() =>
  route.matched.filter((r) => r.name !== "layout" && getNavigationTitle(r)),
);

const toggleCollapse = () => {
  layoutSettingStore.collapse = !layoutSettingStore.collapse;
};

const refresh = () => {
  layoutSettingStore.refresh = !layoutSettingStore.refresh;
};

const toggleFullscreen = () => {
  if (!document.fullscreenElement) {
    void document.documentElement.requestFullscreen();
  } else {
    void document.exitFullscreen();
  }
};

const toggleTheme = () => {
  settingStore.changeTheme(!isDark.value);
};

const loggingOut = ref(false);
const passwordDialogVisible = ref(false);
const avatarFailed = ref(false);

const openPasswordDialog = () => {
  passwordDialogVisible.value = true;
};

// 退出登录（无论接口成功、401 或网络失败，都确保清理本地会话并退出）
const logout = async () => {
  if (loggingOut.value) return;
  loggingOut.value = true;
  try {
    const res = await reqLogout();
    if (res.code !== 200 && res.code !== 401) {
      ElMessage.warning(res.msg || "退出请求未确认，已清理本地登录态");
    }
  } catch {
    // 令牌过期或断网时仍允许用户可靠退出
  } finally {
    loggingOut.value = false;
    clearLocalSession();
    await router.replace({ path: "/login" });
  }
};
</script>

<template>
  <div class="tabbar">
    <div class="tabbar_left">
      <el-tooltip
        :content="layoutSettingStore.collapse ? '展开导航栏' : '收起导航栏'"
        placement="bottom"
      >
        <button
          type="button"
          class="icon-btn"
          :aria-label="layoutSettingStore.collapse ? '展开导航栏' : '收起导航栏'"
          @click="toggleCollapse"
        >
          <el-icon size="18">
            <component :is="layoutSettingStore.collapse ? 'Expand' : 'Fold'" />
          </el-icon>
        </button>
      </el-tooltip>

      <el-breadcrumb class="tabbar_breadcrumb" separator-icon="ArrowRight">
        <el-breadcrumb-item
          v-for="(r, index) in breadcrumbRoutes"
          :key="r.path || index"
          :to="index < breadcrumbRoutes.length - 1 ? r.path : undefined"
        >
          <span :class="{ 'crumb-current': index === breadcrumbRoutes.length - 1 }">
            {{ getNavigationTitle(r) }}
          </span>
        </el-breadcrumb-item>
      </el-breadcrumb>
    </div>

    <div class="tabbar_right">
      <el-tooltip content="刷新当前页面" placement="bottom">
        <button type="button" class="icon-btn" aria-label="刷新当前页面" @click="refresh">
          <el-icon size="16"><Refresh /></el-icon>
        </button>
      </el-tooltip>

      <el-tooltip content="全屏切换" placement="bottom">
        <button type="button" class="icon-btn" aria-label="全屏切换" @click="toggleFullscreen">
          <el-icon size="16"><FullScreen /></el-icon>
        </button>
      </el-tooltip>

      <el-tooltip
        :content="isDark ? '切换为日间案台' : '切换为护眼夜间模式'"
        placement="bottom"
      >
        <button
          type="button"
          class="theme-pill"
          :aria-label="isDark ? '切换为日间案台' : '切换为护眼夜间模式'"
          @click="toggleTheme"
        >
          <el-icon size="15">
            <component :is="isDark ? 'MoonNight' : 'Sunny'" />
          </el-icon>
          <span class="theme-pill-label">{{ isDark ? "护眼夜间" : "日间案台" }}</span>
        </button>
      </el-tooltip>

      <span class="tabbar_divider" aria-hidden="true"></span>

      <el-dropdown trigger="click">
        <button type="button" class="user-trigger">
          <img
            v-if="userStore.account.avatar && !avatarFailed"
            :src="userStore.account.avatar"
            alt=""
            class="user-avatar"
            @error="avatarFailed = true"
          />
          <span v-else class="user-avatar-fallback">{{ avatarMonogram }}</span>
          <span class="user-name">{{ displayName }}</span>
          <el-icon class="user-caret" size="13"><ArrowDown /></el-icon>
        </button>
        <template #dropdown>
          <el-dropdown-menu>
            <el-dropdown-item @click="openPasswordDialog">修改密码</el-dropdown-item>
            <el-dropdown-item divided @click="logout">退出登录</el-dropdown-item>
          </el-dropdown-menu>
        </template>
      </el-dropdown>
    </div>

    <ChangePasswordDialog v-model="passwordDialogVisible" />
  </div>
</template>

<style scoped lang="scss">
.tabbar {
  display: flex;
  gap: 12px;
  align-items: center;
  justify-content: space-between;
  width: 100%;
  height: 100%;
  padding: 0 18px 0 12px;
  color: var(--zs-ink);
  background-color: var(--zs-surface);
  border-bottom: 1px solid var(--zs-border);
}

.tabbar_left {
  display: flex;
  gap: 8px;
  align-items: center;
  min-width: 0;
}

.tabbar_breadcrumb {
  overflow: hidden;
  font-size: 14px;
  white-space: nowrap;

  :deep(.el-breadcrumb__inner) {
    color: var(--zs-ink-secondary);
  }

  .crumb-current {
    font-weight: 600;
    color: var(--zs-ink);
  }
}

.tabbar_right {
  display: flex;
  flex-shrink: 0;
  gap: 6px;
  align-items: center;
}

.icon-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 34px;
  height: 34px;
  color: var(--zs-ink-secondary);
  cursor: pointer;
  background: transparent;
  border: 1px solid transparent;
  border-radius: 6px;
  transition: background-color 0.16s ease, color 0.16s ease, border-color 0.16s ease;

  &:hover {
    color: var(--zs-ink);
    background-color: var(--zs-surface-subtle);
    border-color: var(--zs-border);
  }
}

.theme-pill {
  display: inline-flex;
  gap: 6px;
  align-items: center;
  height: 32px;
  padding: 0 11px;
  font-size: 13px;
  font-weight: 500;
  color: var(--zs-ink-secondary);
  cursor: pointer;
  background-color: var(--zs-surface-subtle);
  border: 1px solid var(--zs-border);
  border-radius: 999px;
  transition: background-color 0.16s ease, color 0.16s ease, border-color 0.16s ease;

  &:hover {
    color: var(--zs-brand);
    border-color: var(--zs-brand-border);
  }
}

.theme-pill-label {
  white-space: nowrap;
}

.tabbar_divider {
  width: 1px;
  height: 18px;
  margin: 0 4px;
  background-color: var(--zs-border);
}

.user-trigger {
  display: inline-flex;
  gap: 8px;
  align-items: center;
  height: 36px;
  padding: 2px 10px 2px 4px;
  color: var(--zs-ink);
  cursor: pointer;
  background: transparent;
  border: 1px solid transparent;
  border-radius: 999px;
  transition: background-color 0.16s ease, border-color 0.16s ease;

  &:hover {
    background-color: var(--zs-surface-subtle);
    border-color: var(--zs-border);
  }
}

.user-avatar {
  width: 28px;
  height: 28px;
  object-fit: cover;
  border: 1px solid var(--zs-border);
  border-radius: 50%;
}

.user-avatar-fallback {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 28px;
  height: 28px;
  font-size: 13px;
  font-weight: 700;
  color: var(--zs-rail-accent);
  background-color: var(--zs-rail-bg);
  border-radius: 50%;
}

.user-name {
  max-width: 112px;
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: 13.5px;
  font-weight: 600;
  white-space: nowrap;
}

.user-caret {
  color: var(--zs-ink-muted);
}

@media (width <= 640px) {
  .theme-pill-label,
  .user-name {
    display: none;
  }
}
</style>
