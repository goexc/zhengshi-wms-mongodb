<script setup lang="ts">
import { onMounted, ref } from "vue";
import { ElMessage, ElMessageBox } from "element-plus";
import {
  reqAppVersions,
  reqChangeAppVersionStatus,
  reqRemoveAppVersion,
} from "@/api/app_version";
import type {
  AppVersionItem,
  AppVersionPageRequest,
  AppVersionStatus,
} from "@/api/app_version/types.ts";
import {
  APP_VERSION_PLATFORM_OPTIONS,
  APP_VERSION_STATUS_OPTIONS,
  formatApkFileSize,
  formatShortSha256,
  getAppVersionPlatformLabel,
  getAppVersionPlatformTagType,
  getAppVersionStatusTagType,
} from "@/enums/app_version.ts";
import { Sizes, Types } from "@/utils/enum.ts";
import { TimeFormat } from "@/utils/time.ts";
import Item from "./components/Item.vue";
import QrDownloadDialog from "./components/QrDownloadDialog.vue";

const initQuery = (): AppVersionPageRequest => ({
  page: 1,
  size: 10,
  platform: "",
  status: "",
  keyword: "",
});

const initEmptyItem = (): AppVersionItem => ({
  id: "",
  app_id: "__UNI__F188260",
  platform: "android",
  version_name: "",
  version_code: 0,
  min_supported_version_code: 0,
  force_update: false,
  title: "",
  release_notes: "",
  file_name: "",
  original_file_name: "",
  download_url: "",
  file_size: 0,
  sha256: "",
  file_pruned: false,
  file_pruned_at: 0,
  download_count: 0,
  status: "draft",
  status_label: "草稿",
  published_at: 0,
  creator_name: "",
  updater_name: "",
  created_at: 0,
  updated_at: 0,
});

const loading = ref(false);
const busyRowIds = ref<Record<string, boolean>>({});
const query = ref<AppVersionPageRequest>(initQuery());
const list = ref<AppVersionItem[]>([]);
const total = ref(0);
const keepLatestFiles = ref(3);

const visible = ref(false);
const dialogTitle = ref("");
const currentItem = ref<AppVersionItem>(initEmptyItem());

const qrVisible = ref(false);
const qrItem = ref<AppVersionItem | null>(null);

const getList = async () => {
  loading.value = true;
  try {
    const res = await reqAppVersions(query.value);
    if (res.code === 200) {
      list.value = res.data.list ?? [];
      total.value = res.data.total ?? 0;
      if (res.data.keep_latest_files > 0) {
        keepLatestFiles.value = res.data.keep_latest_files;
      }
    } else {
      list.value = [];
      total.value = 0;
      ElMessage.error(res.msg || "查询版本列表失败");
    }
  } finally {
    loading.value = false;
  }
};

const search = async () => {
  query.value.page = 1;
  await getList();
};

const reset = async () => {
  query.value = initQuery();
  await getList();
};

const openAdd = () => {
  const initialPlatform = query.value.platform || "android";
  currentItem.value = {
    ...initEmptyItem(),
    platform: initialPlatform,
    app_id:
      initialPlatform === "windows" ? "zhengshi-wms-windows" : "__UNI__F188260",
  };
  dialogTitle.value = `新增 ${getAppVersionPlatformLabel(initialPlatform)} 版本`;
  visible.value = true;
};

const openEdit = (row: AppVersionItem) => {
  currentItem.value = JSON.parse(JSON.stringify(row));
  dialogTitle.value = `编辑版本 v${row.version_name} (${row.version_code})`;
  visible.value = true;
};

const handleSaved = async () => {
  visible.value = false;
  await getList();
};

const copyText = async (value: string, label: string) => {
  if (!value) return;
  try {
    await navigator.clipboard.writeText(value);
    ElMessage.success(`${label}已复制`);
  } catch {
    ElMessage.info(`${label}：${value}`);
  }
};

const openQrDownload = (row: AppVersionItem) => {
  if (!row.download_url || row.file_pruned || row.status !== "published") return;
  qrItem.value = row;
  qrVisible.value = true;
};

const openDownload = (row: AppVersionItem) => {
  if (!row.download_url || row.file_pruned) return;
  const raw = row.download_url.trim();
  let url = raw;
  if (raw.startsWith("/") && !raw.startsWith("//")) {
    const serverBase = String(import.meta.env.VITE_SERVER || "")
      .trim()
      .replace(/\/+$/, "");
    if (/^https?:\/\//i.test(serverBase)) {
      url = `${serverBase}${raw}`;
    }
  }
  const isSafeUrl =
    /^https?:\/\//i.test(url) || (url.startsWith("/") && !url.startsWith("//"));
  if (!isSafeUrl) {
    ElMessage.error("下载地址协议不合法，已拦截打开");
    return;
  }
  window.open(url, "_blank", "noopener,noreferrer");
};

const changeStatus = async (row: AppVersionItem, target: AppVersionStatus) => {
  if (busyRowIds.value[row.id]) return;
  if (target === "published") {
    const summary = [
      `版本：v${row.version_name} (versionCode: ${row.version_code})`,
      `升级策略：${row.force_update ? "强制更新" : "可选更新"}${
        row.min_supported_version_code > 0
          ? `（低于 ${row.min_supported_version_code} 强制更新）`
          : ""
      }`,
      `包大小：${formatApkFileSize(row.file_size)}`,
      `SHA-256：${formatShortSha256(row.sha256)}`,
    ].join("\n");
    try {
      await ElMessageBox.confirm(
        summary,
        `确认发布此版本到所有 ${getAppVersionPlatformLabel(row.platform)} 客户端？`,
        {
        confirmButtonText: "确认发布",
        cancelButtonText: "取消",
        type: row.force_update ? "warning" : "info",
      });
    } catch {
      return;
    }
  } else if (target === "disabled") {
    try {
      await ElMessageBox.confirm(
        `下架后，${getAppVersionPlatformLabel(row.platform)} 客户端将不再检测或下载 v${row.version_name} (${row.version_code})。`,
        "确认紧急下架此版本？",
        {
          confirmButtonText: "确认下架",
          cancelButtonText: "取消",
          type: "warning",
        },
      );
    } catch {
      return;
    }
  }

  busyRowIds.value[row.id] = true;
  try {
    const res = await reqChangeAppVersionStatus({ id: row.id, status: target });
    if (res.code === 200) {
      ElMessage.success(res.msg || "状态变更成功");
      await getList();
    } else {
      ElMessage.error(res.msg || "状态变更失败");
    }
  } finally {
    delete busyRowIds.value[row.id];
  }
};

const removeRow = async (row: AppVersionItem) => {
  if (busyRowIds.value[row.id]) return;
  busyRowIds.value[row.id] = true;
  try {
    const res = await reqRemoveAppVersion(row.id);
    if (res.code === 200) {
      ElMessage.success(res.msg || "删除成功");
      await getList();
    } else {
      ElMessage.error(res.msg || "删除失败");
    }
  } finally {
    delete busyRowIds.value[row.id];
  }
};

const handleSizeChange = () => {
  query.value.page = 1;
  return getList();
};

onMounted(getList);
</script>

<template>
  <div class="app-version-page">
    <el-card v-auth="'acl:app_version:list'">
      <el-form
        :model="query"
        inline
        label-width="72px"
        @submit.prevent="search"
      >
        <el-form-item label="平台">
          <el-select
            v-model="query.platform"
            placeholder="全部平台"
            clearable
            style="width: 140px"
          >
            <el-option
              v-for="opt in APP_VERSION_PLATFORM_OPTIONS"
              :key="opt.value"
              :label="opt.label"
              :value="opt.value"
            />
          </el-select>
        </el-form-item>
        <el-form-item label="状态">
          <el-select
            v-model="query.status"
            placeholder="全部状态"
            clearable
            style="width: 150px"
          >
            <el-option
              v-for="opt in APP_VERSION_STATUS_OPTIONS"
              :key="opt.value"
              :label="opt.label"
              :value="opt.value"
            />
          </el-select>
        </el-form-item>
        <el-form-item label="关键词">
          <el-input
            v-model.trim="query.keyword"
            placeholder="版本号 / 标题 / 更新说明"
            clearable
            style="width: 240px"
          />
        </el-form-item>
        <el-form-item>
          <perms-button
            perms="acl:app_version:list"
            :type="Types.primary"
            :size="Sizes.default"
            :plain="true"
            text="查询"
            @click="search"
          />
          <perms-button
            perms="acl:app_version:list"
            :type="Types.empty"
            :size="Sizes.default"
            :plain="true"
            icon="Refresh"
            text="重置"
            @click="reset"
          />
        </el-form-item>
      </el-form>
    </el-card>

    <el-card class="data-card">
      <div class="toolbar">
        <perms-button
          perms="acl:app_version:add"
          :type="Types.primary"
          :size="Sizes.default"
          :plain="true"
          text="新增版本"
          @click="openAdd"
        />
        <el-alert
          type="info"
          :closable="false"
          show-icon
          class="retention-tip"
          :title="`生产服务器按平台分别保留最近 ${keepLatestFiles} 个版本的安装包（自动保护当前线上最高已发布版本），更早版本的磁盘文件将自动清理并保留历史记录。`"
        />
      </div>

      <el-table
        v-loading="loading"
        :data="list"
        border
        stripe
        class="version-table"
      >
        <el-table-column label="平台" width="100" align="center" fixed>
          <template #default="{ row }">
            <el-tag :type="getAppVersionPlatformTagType(row.platform)" effect="light">
              {{ getAppVersionPlatformLabel(row.platform) }}
            </el-tag>
          </template>
        </el-table-column>

        <el-table-column label="版本" width="160" fixed>
          <template #default="{ row }">
            <div class="version-cell">
              <strong>v{{ row.version_name }}</strong>
              <el-tag size="small" effect="plain" type="info">
                code: {{ row.version_code }}
              </el-tag>
            </div>
          </template>
        </el-table-column>

        <el-table-column label="状态" width="105" align="center">
          <template #default="{ row }">
            <el-tag :type="getAppVersionStatusTagType(row.status)">
              {{ row.status_label }}
            </el-tag>
          </template>
        </el-table-column>

        <el-table-column label="升级策略" width="165" align="center">
          <template #default="{ row }">
            <div class="strategy-cell">
              <el-tag :type="row.force_update ? 'danger' : 'primary'" effect="light">
                {{ row.force_update ? "强制更新" : "可选更新" }}
              </el-tag>
              <span v-if="row.min_supported_version_code > 0" class="sub-text">
                最低兼容: {{ row.min_supported_version_code }}
              </span>
            </div>
          </template>
        </el-table-column>

        <el-table-column label="更新标题与说明" min-width="260">
          <template #default="{ row }">
            <div class="notes-title">{{ row.title }}</div>
            <div class="notes-body">{{ row.release_notes }}</div>
          </template>
        </el-table-column>

        <el-table-column label="安装包与校验" width="250">
          <template #default="{ row }">
            <div class="pkg-cell">
              <div class="pkg-row">
                <el-tag v-if="row.file_pruned" type="info" size="small">
                  安装包已清理
                </el-tag>
                <el-tag v-else type="success" size="small" effect="plain">
                  {{ formatApkFileSize(row.file_size) }}
                </el-tag>
                <el-button
                  v-if="!row.file_pruned && row.status === 'published' && row.download_url"
                  link
                  type="primary"
                  size="small"
                  @click="openDownload(row)"
                >
                  下载校验
                </el-button>
                <el-button
                  v-if="
                    row.platform === 'android' &&
                    !row.file_pruned &&
                    row.status === 'published' &&
                    row.download_url
                  "
                  link
                  type="success"
                  size="small"
                  @click="openQrDownload(row)"
                >
                  扫码下载
                </el-button>
              </div>
              <div v-if="row.sha256" class="sha-row">
                <span class="mono-text">{{ formatShortSha256(row.sha256) }}</span>
                <el-button
                  link
                  type="primary"
                  size="small"
                  @click="copyText(row.sha256, 'SHA-256')"
                >
                  复制
                </el-button>
              </div>
            </div>
          </template>
        </el-table-column>

        <el-table-column label="下载次数" width="95" align="center">
          <template #default="{ row }">
            <span class="download-count-text">{{ row.download_count ?? 0 }}</span>
          </template>
        </el-table-column>

        <el-table-column label="发布 / 更新时间" width="180">
          <template #default="{ row }">
            <div class="time-cell">
              <div>发布：{{ TimeFormat(row.published_at) }}</div>
              <div class="sub-text">更新：{{ TimeFormat(row.updated_at) }}</div>
            </div>
          </template>
        </el-table-column>

        <el-table-column label="操作人" width="110" prop="updater_name" />

        <el-table-column label="操作" width="260" fixed="right">
          <template #default="{ row }">
            <div class="ops-cell">
              <perms-button
                perms="acl:app_version:edit"
                :type="Types.primary"
                :size="Sizes.small"
                :plain="true"
                text="编辑"
                @click="openEdit(row)"
              />
              <perms-button
                v-if="row.status !== 'published'"
                perms="acl:app_version:status"
                :type="Types.success"
                :size="Sizes.small"
                :plain="true"
                :disabled="row.file_pruned || !!busyRowIds[row.id]"
                text="发布上线"
                @click="changeStatus(row, 'published')"
              />
              <perms-button
                v-if="row.status === 'published'"
                perms="acl:app_version:status"
                :type="Types.warning"
                :size="Sizes.small"
                :plain="true"
                :disabled="!!busyRowIds[row.id]"
                text="紧急下架"
                @click="changeStatus(row, 'disabled')"
              />
              <el-popconfirm
                v-if="row.status !== 'published'"
                title="确认删除该版本记录及其关联安装包？"
                confirm-button-text="确认删除"
                cancel-button-text="取消"
                @confirm="removeRow(row)"
              >
                <template #reference>
                  <span>
                    <perms-button
                      perms="acl:app_version:delete"
                      :type="Types.danger"
                      :size="Sizes.small"
                      :plain="true"
                      :disabled="!!busyRowIds[row.id]"
                      text="删除"
                    />
                  </span>
                </template>
              </el-popconfirm>
            </div>
          </template>
        </el-table-column>
      </el-table>

      <div class="pager-wrap">
        <el-pagination
          v-model:current-page="query.page"
          v-model:page-size="query.size"
          :page-sizes="[10, 20, 50, 100]"
          layout="total, sizes, prev, pager, next, jumper"
          :total="total"
          @size-change="handleSizeChange"
          @current-change="getList"
        />
      </div>
    </el-card>

    <el-dialog
      v-model="visible"
      :title="dialogTitle"
      width="680px"
      draggable
      :close-on-click-modal="false"
      destroy-on-close
    >
      <Item
        v-if="visible"
        :item="currentItem"
        @success="handleSaved"
        @cancel="visible = false"
      />
    </el-dialog>

    <QrDownloadDialog v-model="qrVisible" :item="qrItem" />
  </div>
</template>

<style scoped lang="scss">
.data-card {
  margin-top: 14px;
}

.toolbar {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 12px;
  margin-bottom: 14px;
}

.retention-tip {
  flex: 1;
  min-width: 280px;
}

.version-table {
  width: 100%;
}

.version-cell,
.strategy-cell,
.pkg-cell,
.time-cell {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.pkg-row,
.sha-row,
.ops-cell {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 6px;
}

.notes-title {
  font-weight: 600;
  color: #303133;
}

.notes-body {
  margin-top: 4px;
  font-size: 12px;
  color: #606266;
  white-space: pre-line;
  display: -webkit-box;
  -webkit-line-clamp: 3;
  -webkit-box-orient: vertical;
  overflow: hidden;
}

.sub-text {
  font-size: 12px;
  color: #909399;
}

.mono-text {
  font-size: 12px;
  font-family: Consolas, Menlo, monospace;
  color: #606266;
}

.download-count-text {
  font-weight: 600;
  font-variant-numeric: tabular-nums;
  color: #303133;
}

.pager-wrap {
  display: flex;
  justify-content: flex-end;
  margin-top: 16px;
}
</style>
