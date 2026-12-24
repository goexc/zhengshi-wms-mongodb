<script setup lang="ts">
import { computed, reactive, ref } from "vue";
import { ElMessage } from "element-plus";
import type { FormInstance, FormRules, UploadRequestOptions } from "element-plus";
import { reqSaveAppVersion, reqUploadAppApk } from "@/api/app_version";
import type {
  AppVersionItem,
  AppVersionSaveRequest,
} from "@/api/app_version/types.ts";
import {
  APP_VERSION_PLATFORM_OPTIONS,
  formatApkFileSize,
} from "@/enums/app_version.ts";

const props = defineProps<{
  item: AppVersionItem;
}>();

const emit = defineEmits<{
  (e: "success"): void;
  (e: "cancel"): void;
}>();

const isEdit = computed(() => props.item.id.trim().length > 0);
const isPublished = computed(() => props.item.status === "published");
const isWindows = computed(() => form.value.platform === "windows");
const acceptedExtensions = computed(() =>
  isWindows.value
    ? ".exe,.msi,.zip,application/octet-stream,application/zip"
    : ".apk,application/vnd.android.package-archive",
);
const packageLabel = computed(() =>
  isWindows.value ? "Windows 安装包" : "Android 安装包",
);
const handlePlatformChange = () => {
  form.value.file_name = "";
  form.value.original_file_name = "";
  apkMeta.value = { file_size: 0, sha256: "" };
  parsedApkMeta.value = null;
  uploadProgress.value = 0;
};

const formRef = ref<FormInstance>();
const submitting = ref(false);
const uploading = ref(false);
const uploadProgress = ref(0);

const form = ref<AppVersionSaveRequest>({
  id: props.item.id || "",
  platform: props.item.platform || "android",
  version_name: props.item.version_name || "",
  version_code: props.item.version_code || 0,
  min_supported_version_code: props.item.min_supported_version_code || 0,
  force_update: Boolean(props.item.force_update),
  title: props.item.title || "",
  release_notes: props.item.release_notes || "",
  file_name: props.item.file_pruned ? "" : props.item.file_name || "",
  original_file_name: props.item.file_pruned
    ? ""
    : props.item.original_file_name || "",
});

const apkMeta = ref({
  file_size: props.item.file_pruned ? 0 : props.item.file_size || 0,
  sha256: props.item.file_pruned ? "" : props.item.sha256 || "",
});

const parsedApkMeta = ref<{
  package_name: string;
  version_name: string;
  version_code: number;
} | null>(null);

const versionNamePattern = /^\d+\.\d+\.\d+(?:[-.][0-9A-Za-z.]+)?$/;

const rules = reactive<FormRules<AppVersionSaveRequest>>({
  version_name: [
    { required: true, message: "请输入展示版本号（如 2.0.4）", trigger: ["blur", "change"] },
    {
      validator: (_rule, value: string, callback) => {
        if (!versionNamePattern.test((value || "").trim())) {
          callback(new Error("格式需为 x.y.z（例如 2.0.4）"));
          return;
        }
        callback();
      },
      trigger: ["blur", "change"],
    },
  ],
  version_code: [
    { required: true, message: "请输入整型版本号", trigger: ["blur", "change"] },
    {
      validator: (_rule, value: number, callback) => {
        if (!Number.isInteger(value) || value < 1) {
          callback(new Error("必须为大于 0 的整数（对应 manifest.json 的 versionCode）"));
          return;
        }
        callback();
      },
      trigger: ["blur", "change"],
    },
  ],
  min_supported_version_code: [
    {
      validator: (_rule, value: number, callback) => {
        const minCode = Number(value || 0);
        if (!Number.isInteger(minCode) || minCode < 0) {
          callback(new Error("必须为大于等于 0 的整数"));
          return;
        }
        if (form.value.version_code > 0 && minCode > form.value.version_code) {
          callback(new Error("最低兼容版本号不能大于当前版本号"));
          return;
        }
        callback();
      },
      trigger: ["blur", "change"],
    },
  ],
  title: [
    { required: true, message: "请输入更新标题", trigger: ["blur", "change"] },
    { max: 100, message: "更新标题不能超过 100 字", trigger: ["blur", "change"] },
  ],
  release_notes: [
    { required: true, message: "请输入更新说明", trigger: ["blur", "change"] },
    { max: 4000, message: "更新说明不能超过 4000 字", trigger: ["blur", "change"] },
  ],
  file_name: [
    {
      validator: (_rule, value: string, callback) => {
        if (isPublished.value) {
          callback();
          return;
        }
        if (!(value || "").trim()) {
          callback(
            new Error(
              isWindows.value
                ? "请先上传 Windows 安装包（.exe / .msi / .zip）"
                : "请先上传 Android APK 安装包",
            ),
          );
          return;
        }
        callback();
      },
      trigger: ["change"],
    },
  ],
});

const syncTitleIfEmpty = () => {
  const ver = form.value.version_name.trim();
  if (ver && !form.value.title.trim()) {
    form.value.title = `发现新版本 v${ver}`;
  }
};

const handleApkUpload = async (options: UploadRequestOptions) => {
  const file = options.file as File;
  const lowerName = file.name.toLowerCase();
  if (isWindows.value) {
    if (
      !lowerName.endsWith(".exe") &&
      !lowerName.endsWith(".msi") &&
      !lowerName.endsWith(".zip")
    ) {
      ElMessage.error("仅支持上传 .exe、.msi 或 .zip 格式的 Windows 安装包");
      return;
    }
  } else if (!lowerName.endsWith(".apk")) {
    ElMessage.error("仅支持上传 .apk 格式的 Android 安装包");
    return;
  }
  uploading.value = true;
  uploadProgress.value = 1;
  try {
    const res = await reqUploadAppApk(
      file,
      (percent) => {
        uploadProgress.value = percent;
      },
      form.value.platform,
    );
    if (res.code === 200 && res.data) {
      uploadProgress.value = 100;
      const parsedCode = Number(res.data.parsed_version_code || 0);
      const parsedName = (res.data.parsed_version_name || "").trim();
      const parsedPkg = (res.data.parsed_package_name || "").trim();

      // 编辑模式下若上传的 APK versionCode 与当前记录不匹配，直接拦截而不覆写原有效包引用
      if (!isWindows.value && parsedCode > 0 && isEdit.value && form.value.version_code !== parsedCode) {
        ElMessage.error(
          `上传的 APK 实际 versionCode 为 ${parsedCode}，与当前编辑记录（${form.value.version_code}）不一致，已保留原安装包引用`,
        );
        return;
      }

      form.value.file_name = res.data.file_name;
      form.value.original_file_name = res.data.original_file_name;
      apkMeta.value = {
        file_size: res.data.file_size,
        sha256: res.data.sha256,
      };
      if (!isWindows.value && parsedCode > 0) {
        parsedApkMeta.value = {
          package_name: parsedPkg,
          version_name: parsedName,
          version_code: parsedCode,
        };
        if (!isEdit.value) {
          form.value.version_code = parsedCode;
          if (parsedName) {
            form.value.version_name = parsedName;
          }
          syncTitleIfEmpty();
          formRef.value?.validateField(["version_name", "version_code", "file_name"]).catch(() => {});
          ElMessage.success(
            `APK 上传完成，已自动解析并回填版本 v${parsedName || "-"} (${parsedCode})`,
          );
        } else {
          if (parsedName && form.value.version_name !== parsedName) {
            form.value.version_name = parsedName;
          }
          formRef.value?.validateField(["version_name", "file_name"]).catch(() => {});
          ElMessage.success(`APK 上传并校验清单（v${parsedName || "-"} / ${parsedCode}）完成`);
        }
      } else {
        parsedApkMeta.value = null;
        formRef.value?.validateField("file_name").catch(() => {});
        ElMessage.success("安装包上传并计算 SHA-256 完成");
      }
    } else {
      ElMessage.error(res.msg || "安装包上传失败");
    }
  } catch {
    // Axios 响应拦截器已统一提示网络/HTTP/401 错误，避免重复弹窗
  } finally {
    uploading.value = false;
  }
};

const submit = async () => {
  if (submitting.value) {
    return;
  }
  if (uploading.value) {
    ElMessage.warning("安装包正在上传中，请稍候");
    return;
  }
  const valid = await formRef.value?.validate().catch(() => false);
  if (!valid) return;

  submitting.value = true;
  try {
    const payload: AppVersionSaveRequest = {
      ...form.value,
      platform: form.value.platform || "android",
      version_name: form.value.version_name.trim(),
      title: form.value.title.trim(),
      release_notes: form.value.release_notes.trim(),
      min_supported_version_code: Number(form.value.min_supported_version_code || 0),
    };
    const res = await reqSaveAppVersion(payload);
    if (res.code === 200) {
      ElMessage.success(res.msg || "保存成功");
      emit("success");
    } else {
      ElMessage.error(res.msg || "保存失败");
    }
  } finally {
    submitting.value = false;
  }
};
</script>

<template>
  <el-form
    ref="formRef"
    :model="form"
    :rules="rules"
    label-width="128px"
    label-position="right"
  >
    <el-form-item label="目标平台">
      <el-radio-group
        v-model="form.platform"
        :disabled="isEdit || uploading"
        @change="handlePlatformChange"
      >
        <el-radio-button
          v-for="opt in APP_VERSION_PLATFORM_OPTIONS"
          :key="opt.value"
          :value="opt.value"
        >
          {{ opt.label }}
        </el-radio-button>
      </el-radio-group>
    </el-form-item>

    <el-form-item label="展示版本号" prop="version_name">
      <el-input
        v-model.trim="form.version_name"
        placeholder="如 2.0.4（对应 manifest.json 的 versionName）"
        maxlength="32"
        @blur="syncTitleIfEmpty"
      />
    </el-form-item>

    <el-form-item label="整型版本号" prop="version_code">
      <el-input-number
        v-model="form.version_code"
        :min="1"
        :step="1"
        :precision="0"
        :disabled="isEdit"
        controls-position="right"
        style="width: 220px"
      />
      <span class="field-hint">
        对应 manifest.json 的 versionCode，单调递增且创建后不可更改
      </span>
    </el-form-item>

    <el-form-item label="强制更新" prop="force_update">
      <el-switch
        v-model="form.force_update"
        active-text="强制升级"
        inactive-text="可选升级"
      />
      <span class="field-hint">
        开启后，低于本版本的设备必须完成升级才能继续使用
      </span>
    </el-form-item>

    <el-form-item label="最低兼容版本号" prop="min_supported_version_code">
      <el-input-number
        v-model="form.min_supported_version_code"
        :min="0"
        :step="1"
        :precision="0"
        controls-position="right"
        style="width: 220px"
      />
      <span class="field-hint">
        填 0 表示不额外限制；低于此版本号的旧客户端将强制更新
      </span>
    </el-form-item>

    <el-form-item label="更新标题" prop="title">
      <el-input
        v-model.trim="form.title"
        placeholder="如 发现新版本 v2.0.4"
        maxlength="100"
        show-word-limit
      />
    </el-form-item>

    <el-form-item label="更新说明" prop="release_notes">
      <el-input
        v-model="form.release_notes"
        type="textarea"
        :rows="5"
        placeholder="每行一条更新要点，将在移动端升级弹窗中展示"
        maxlength="4000"
        show-word-limit
      />
    </el-form-item>

    <el-form-item :label="packageLabel" prop="file_name">
      <div class="apk-upload-box">
        <el-upload
          v-if="!isPublished"
          :accept="acceptedExtensions"
          :show-file-list="false"
          :disabled="uploading"
          :http-request="handleApkUpload"
        >
          <el-button type="primary" plain :loading="uploading">
            {{ form.file_name ? "重新上传安装包" : "选择并上传安装包" }}
          </el-button>
          <template #tip>
            <div class="el-upload__tip">
              直传至生产服务器本地目录，服务端自动校验格式、解析 Android 清单版本号（自动回填表单）并计算 SHA-256；各平台分别保留最近 3 个版本的安装包文件。
            </div>
          </template>
        </el-upload>
        <el-alert
          v-else
          type="info"
          :closable="false"
          show-icon
          title="已发布版本不允许替换安装包；如需换包请先下架或新建更高版本。"
        />

        <el-progress
          v-if="uploading || uploadProgress > 0"
          :percentage="uploadProgress"
          :status="uploadProgress === 100 ? 'success' : undefined"
          style="margin-top: 10px"
        />

        <div v-if="form.file_name" class="apk-meta-card">
          <div><strong>服务端文件：</strong>{{ form.file_name }}</div>
          <div v-if="form.original_file_name">
            <strong>原始文件名：</strong>{{ form.original_file_name }}
          </div>
          <div v-if="parsedApkMeta">
            <strong>APK 清单校验：</strong>{{ parsedApkMeta.package_name }} · v{{
              parsedApkMeta.version_name || "-"
            }}
            (code: {{ parsedApkMeta.version_code }})
          </div>
          <div><strong>文件大小：</strong>{{ formatApkFileSize(apkMeta.file_size) }}</div>
          <div class="sha-line"><strong>SHA-256：</strong>{{ apkMeta.sha256 || "-" }}</div>
        </div>
        <el-alert
          v-else-if="props.item.file_pruned"
          type="warning"
          :closable="false"
          show-icon
          style="margin-top: 8px"
          :title="`该历史版本的安装包已按 3 版本保留策略自动清理，如需重新发布请先重新上传${packageLabel}。`"
        />
      </div>
    </el-form-item>

    <div class="dialog-footer">
      <el-button @click="emit('cancel')">取消</el-button>
      <el-button
        type="primary"
        :loading="submitting"
        :disabled="uploading"
        @click="submit"
      >
        {{ isEdit ? "保存修改" : "保存为草稿" }}
      </el-button>
    </div>
  </el-form>
</template>

<style scoped lang="scss">
.field-hint {
  margin-left: 12px;
  font-size: 12px;
  color: var(--zs-ink-muted);
}

.apk-upload-box {
  width: 100%;
}

.apk-meta-card {
  padding: 10px 12px;
  margin-top: 10px;
  font-size: 12px;
  line-height: 1.8;
  color: var(--zs-ink);
  background-color: var(--zs-surface-subtle);
  border: 1px solid var(--zs-border);
  border-radius: var(--zs-radius-sm);
}

.sha-line {
  font-family: var(--zs-font-num);
  word-break: break-all;
}

.dialog-footer {
  display: flex;
  gap: 10px;
  justify-content: flex-end;
  margin-top: 16px;
}
</style>
