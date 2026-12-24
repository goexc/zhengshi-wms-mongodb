<script setup lang="ts">
import { onMounted, ref } from "vue";
import { Refresh } from "@element-plus/icons-vue";
import { reqOutboundRecentCustomers } from "@/api/outbound";
import type { OutboundRecentCustomerItem } from "@/api/outbound/types.ts";
import { TimeFormat, beijingStartOfDayUnix } from "@/utils/time.ts";

defineOptions({ name: "RecentFrequentCustomersCard" });

const props = withDefaults(
  defineProps<{
    selectedCustomerId?: string;
    disabled?: boolean;
    days?: number;
    limit?: number;
  }>(),
  {
    selectedCustomerId: "",
    disabled: false,
    days: 5,
    limit: 5,
  },
);

const emit = defineEmits<{
  select: [item: OutboundRecentCustomerItem];
}>();

const loading = ref(false);
const loadFailed = ref(false);
const list = ref<OutboundRecentCustomerItem[]>([]);

const formatRecentTime = (ts: number): string => {
  if (!Number.isFinite(ts) || ts <= 0) return "";
  const formatted = TimeFormat(ts);
  if (formatted === "-") return "";
  const hhmm = formatted.slice(11, 16);
  const todayStart = beijingStartOfDayUnix();
  if (ts >= todayStart) return `今天 ${hhmm}`;
  if (ts >= todayStart - 86400) return `昨天 ${hhmm}`;
  return formatted.slice(5, 16);
};

const entityHint = (item: OutboundRecentCustomerItem): string => {
  return (item.operating_entity_short_name || item.operating_entity_name || "").trim();
};

const load = async () => {
  if (loading.value) return;
  loading.value = true;
  loadFailed.value = false;
  try {
    const res = await reqOutboundRecentCustomers({
      days: props.days,
      limit: props.limit,
    });
    if (res.code === 200) {
      list.value = (res.data || []).slice(0, props.limit);
    } else {
      list.value = [];
      loadFailed.value = true;
    }
  } catch {
    list.value = [];
    loadFailed.value = true;
  } finally {
    loading.value = false;
  }
};

const handleSelect = (item: OutboundRecentCustomerItem) => {
  if (props.disabled) return;
  emit("select", item);
};

defineExpose({ refresh: load });

onMounted(() => {
  void load();
});
</script>

<template>
  <section class="recent-customers-card" aria-label="近5天高频录入客户">
    <div class="card-header">
      <div class="card-title-group">
        <div class="card-title">近 {{ days }} 天高频客户</div>
        <div class="card-subtitle">点一下直接选上，最多展示 {{ limit }} 位</div>
      </div>
      <el-button
        link
        type="primary"
        :icon="Refresh"
        :loading="loading"
        class="refresh-btn"
        @click="load"
      >
        刷新
      </el-button>
    </div>

    <div v-if="loading && list.length === 0" class="card-state">
      <div v-for="n in 3" :key="n" class="skeleton-row">
        <div class="skeleton-line skeleton-title" />
        <div class="skeleton-line skeleton-meta" />
      </div>
    </div>

    <div v-else-if="loadFailed" class="card-state card-empty">
      <div class="empty-text">高频客户加载失败，可直接在左侧搜索选择</div>
      <el-button size="default" plain type="primary" @click="load">重新加载</el-button>
    </div>

    <div v-else-if="list.length === 0" class="card-state card-empty">
      <div class="empty-text">近 {{ days }} 天暂无录入记录</div>
      <div class="empty-hint">请在左侧搜索并选择客户</div>
    </div>

    <div v-else class="customer-list">
      <button
        v-for="(item, idx) in list"
        :key="item.customer_id"
        type="button"
        class="customer-option"
        :class="{
          'is-selected': selectedCustomerId === item.customer_id,
          'is-disabled': disabled,
        }"
        :disabled="disabled"
        @click="handleSelect(item)"
      >
        <div class="option-top">
          <span class="rank-badge" :class="{ 'is-top': idx < 3 }">{{ idx + 1 }}</span>
          <span class="customer-name" :title="item.customer_name">{{ item.customer_name }}</span>
          <span v-if="selectedCustomerId === item.customer_id" class="picked-pill">✓ 已选</span>
          <span v-else class="count-pill">{{ item.order_count }} 单</span>
        </div>
        <div class="option-meta">
          <span v-if="selectedCustomerId === item.customer_id" class="meta-count">
            近 {{ days }} 天 {{ item.order_count }} 单
          </span>
          <span v-if="formatRecentTime(item.last_created_at)" class="meta-time">
            最近 {{ formatRecentTime(item.last_created_at) }}
          </span>
          <span v-if="entityHint(item)" class="meta-entity" :title="entityHint(item)">
            {{ entityHint(item) }}
          </span>
        </div>
      </button>
    </div>
  </section>
</template>

<style scoped lang="scss">
.recent-customers-card {
  padding: 18px 16px;
  background-color: var(--zs-surface-subtle);
  border: 1px solid var(--zs-border);
  border-radius: 12px;
  box-shadow: var(--zs-shadow-card);
}

.card-header {
  display: flex;
  gap: 8px;
  align-items: flex-start;
  justify-content: space-between;
  padding-bottom: 12px;
  margin-bottom: 12px;
  border-bottom: 1px solid var(--zs-border);
}

.card-title-group {
  min-width: 0;
}

.card-title {
  font-size: 17px;
  font-weight: 700;
  line-height: 1.3;
  color: var(--zs-ink);
}

.card-subtitle {
  margin-top: 3px;
  font-size: 13px;
  color: var(--zs-ink-muted);
}

.refresh-btn {
  flex-shrink: 0;
  font-size: 14px;
}

.card-state {
  padding: 14px 6px;
}

.skeleton-row {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 12px 14px;
  margin-bottom: 10px;
  background-color: var(--zs-surface);
  border: 1px solid var(--zs-border);
  border-radius: 10px;
}

.skeleton-line {
  height: 14px;
  background-color: var(--zs-surface-hover);
  border-radius: 6px;
  animation: zs-pulse 1.4s ease-in-out infinite;
}

.skeleton-title {
  width: 68%;
  height: 16px;
}

.skeleton-meta {
  width: 48%;
  height: 12px;
}

@keyframes zs-pulse {
  0%,
  100% {
    opacity: 0.45;
  }

  50% {
    opacity: 1;
  }
}

.card-empty {
  display: flex;
  flex-direction: column;
  gap: 8px;
  align-items: center;
  padding: 26px 10px;
  text-align: center;
}

.empty-text {
  font-size: 15px;
  font-weight: 600;
  color: var(--zs-ink-secondary);
}

.empty-hint {
  font-size: 13px;
  color: var(--zs-ink-muted);
}

.customer-list {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.customer-option {
  display: flex;
  flex-direction: column;
  gap: 6px;
  width: 100%;
  padding: 12px 14px;
  font-family: inherit;
  text-align: left;
  cursor: pointer;
  background-color: var(--zs-surface);
  border: 1.5px solid var(--zs-border);
  border-radius: 10px;
  transition: border-color 0.15s ease, background-color 0.15s ease, box-shadow 0.15s ease;

  &:hover:not(:disabled) {
    background-color: var(--zs-brand-soft);
    border-color: var(--zs-brand-border);
  }

  &:focus-visible {
    outline: 2px solid var(--zs-brand);
    outline-offset: 2px;
  }

  &.is-selected {
    background-color: var(--zs-success-soft);
    border-color: var(--zs-success);
    box-shadow: 0 0 0 1px var(--zs-success-border);
  }

  &.is-disabled,
  &:disabled {
    cursor: not-allowed;
    opacity: 0.6;
  }
}

.option-top {
  display: flex;
  gap: 8px;
  align-items: center;
  width: 100%;
}

.rank-badge {
  display: inline-flex;
  flex-shrink: 0;
  align-items: center;
  justify-content: center;
  width: 22px;
  height: 22px;
  font-family: var(--zs-font-num);
  font-size: 13px;
  font-weight: 700;
  color: var(--zs-ink-secondary);
  background-color: var(--zs-surface-subtle);
  border: 1px solid var(--zs-border);
  border-radius: 6px;

  &.is-top {
    color: var(--zs-brand);
    background-color: var(--zs-brand-soft);
    border-color: var(--zs-brand-border);
  }
}

.customer-name {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  font-size: 16px;
  font-weight: 700;
  color: var(--zs-ink);
  text-overflow: ellipsis;
  white-space: nowrap;
}

.count-pill {
  flex-shrink: 0;
  padding: 2px 9px;
  font-family: var(--zs-font-num);
  font-size: 13px;
  font-weight: 700;
  color: var(--zs-brand);
  background-color: var(--zs-brand-soft);
  border: 1px solid var(--zs-brand-border);
  border-radius: 999px;
}

.picked-pill {
  flex-shrink: 0;
  padding: 2px 9px;
  font-size: 13px;
  font-weight: 700;
  color: #fff;
  background-color: var(--zs-success);
  border-radius: 999px;
}

.option-meta {
  display: flex;
  flex-wrap: wrap;
  gap: 6px 10px;
  align-items: center;
  padding-left: 30px;
  font-size: 13px;
  color: var(--zs-ink-muted);
}

.meta-count {
  font-weight: 600;
  color: var(--zs-success);
}

.meta-entity {
  max-width: 140px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
</style>
