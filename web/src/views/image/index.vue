<script setup lang="ts">
import { onMounted, ref } from "vue";
import { ElMessage } from "element-plus";
import { WarningFilled } from "@element-plus/icons-vue";
import useClipboard from "vue-clipboard3";
import { reqImages, reqRemoveImage } from "@/api/image";
import type { ImageItem, ImagesRequest } from "@/api/image/types.ts";

defineOptions({ name: "ImageLibrary" });

const { toClipboard } = useClipboard();

// 图片域名
const ossDomain = ref<string>(import.meta.env.VITE_OSS_DOMAIN);

const initForm = (): ImagesRequest => ({
  page: 1,
  size: 30,
  name: "",
});

const form = ref<ImagesRequest>(initForm());
const loading = ref<boolean>(false);
const images = ref<ImageItem[]>([]);
const total = ref<number>(0);

const getImages = async () => {
  loading.value = true;
  try {
    const res = await reqImages(form.value);
    if (res.code === 200) {
      images.value = res.data.list ?? [];
      total.value = res.data.total ?? 0;
    } else {
      if (res.code !== 401) ElMessage.error(res.msg);
      images.value = [];
      total.value = 0;
    }
  } finally {
    loading.value = false;
  }
};

const handleSearch = async () => {
  form.value.page = 1;
  await getImages();
};

const reset = async () => {
  form.value = initForm();
  await getImages();
};

const handleCopy = async (url: string) => {
  await toClipboard(ossDomain.value + url);
  ElMessage.success("已复制图片链接：" + url);
};

const handleRemove = async (url: string) => {
  const res = await reqRemoveImage(url);
  if (res.code === 200) {
    ElMessage.success("删除成功");
    await getImages();
  } else {
    ElMessage.error(res.msg);
  }
};

onMounted(async () => {
  await getImages();
});
</script>

<template>
  <ListPage>
    <template #filter>
      <el-form :model="form" inline label-width="64px" @submit.prevent="handleSearch">
        <el-form-item label="名称" prop="name">
          <el-input
            v-model.trim="form.name"
            clearable
            placeholder="请填写图片名称"
            style="width: 240px"
          />
        </el-form-item>
        <el-form-item>
          <el-button type="primary" native-type="submit" icon="Search">查询</el-button>
          <el-button plain icon="RefreshRight" @click="reset">重置</el-button>
        </el-form-item>
      </el-form>
    </template>

    <template #toolbar>
      <span class="gallery-count">
        素材总数 <strong class="zs-num">{{ total }}</strong> 项
      </span>
    </template>

    <template #toolbar-right>
      <span class="gallery-hint">点击缩略图可放大预览，悬停或点击下方操作复制链接</span>
    </template>

    <div v-loading="loading" class="gallery-body">
      <el-empty v-if="!loading && images.length === 0" description="暂无匹配的图片素材" />

      <div v-else class="image-grid">
        <div
          v-for="($image, $index) in images"
          :key="$image.url || $index"
          class="image-card"
        >
          <div class="image-stage">
            <el-image
              class="image-thumb"
              :src="`${ossDomain}${$image.url}_296x148`"
              :infinite="false"
              :hide-on-click-modal="true"
              :preview-teleported="true"
              :preview-src-list="[`${ossDomain}${$image.url}_1024x1024`]"
              fit="cover"
            />
          </div>

          <div class="image-footer">
            <span class="image-alt" :title="$image.alt || $image.url">
              {{ $image.alt || $image.url }}
            </span>
            <div class="image-actions">
              <el-button
                link
                type="primary"
                size="small"
                icon="Link"
                @click="handleCopy($image.url)"
              >
                复制
              </el-button>
              <el-popconfirm
                width="220"
                confirm-button-text="确定"
                cancel-button-text="取消"
                :icon="WarningFilled"
                icon-color="#c62828"
                title="确定删除该图片吗？"
                @confirm="handleRemove($image.url)"
              >
                <template #reference>
                  <el-button link type="danger" size="small" icon="Delete">
                    删除
                  </el-button>
                </template>
              </el-popconfirm>
            </div>
          </div>
        </div>
      </div>
    </div>

    <template #pagination>
      <Pagination
        v-model:page="form.page"
        v-model:size="form.size"
        :page-sizes="[20, 30, 40, 50, 100]"
        :total="total"
        :disabled="loading"
        @change="getImages"
      />
    </template>
  </ListPage>
</template>

<style scoped lang="scss">
.gallery-count {
  font-size: 13px;
  color: var(--zs-ink-secondary);

  strong {
    margin: 0 2px;
    font-size: 15px;
    color: var(--zs-ink);
  }
}

.gallery-hint {
  font-size: 12px;
  color: var(--zs-ink-muted);
}

.gallery-body {
  min-height: 240px;
}

.image-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(236px, 1fr));
  gap: 14px;
}

.image-card {
  display: flex;
  flex-direction: column;
  overflow: hidden;
  background-color: var(--zs-surface);
  border: 1px solid var(--zs-border);
  border-radius: var(--zs-radius-md);
  transition:
    border-color 0.16s ease,
    box-shadow 0.16s ease;

  &:hover {
    border-color: var(--zs-brand-border);
    box-shadow: var(--zs-shadow-card);
  }
}

.image-stage {
  position: relative;
  width: 100%;
  aspect-ratio: 2 / 1;
  overflow: hidden;
  background-color: var(--zs-surface-subtle);
  border-bottom: 1px solid var(--zs-border);
}

.image-thumb {
  display: block;
  width: 100%;
  height: 100%;
}

.image-footer {
  display: flex;
  gap: 8px;
  align-items: center;
  justify-content: space-between;
  padding: 8px 10px;
}

.image-alt {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: 12px;
  color: var(--zs-ink-secondary);
  white-space: nowrap;
}

.image-actions {
  display: flex;
  flex-shrink: 0;
  gap: 6px;
  align-items: center;
}
</style>