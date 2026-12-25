<script setup lang="ts">
import { computed, onMounted, ref } from "vue";
import { ElMessage, ElMessageBox } from "element-plus";
import {
  type Material,
  type MaterialIdRequest,
  type MaterialsRequest,
} from "@/api/material/types.ts";
import {
  reqMaterials,
  reqRemoveMaterial,
  reqRemoveMaterialPrice,
} from "@/api/material";
import { Sizes, Types } from "@/utils/enum.ts";
import { DateFormat, TimeFormat } from "@/utils/time.ts";
import { formatQuantity } from "@/utils/number.ts";
import { nameEncrypt } from "@/utils/name_encrypt.ts";
import {
  buildMaterialQrFilename,
  canGenerateMaterialModelQrCode,
  normalizeMaterialModelForQr,
} from "@/utils/materialQr.ts";
import Item from "./components/Item.vue";
import MaterialModelQrCode from "./components/MaterialModelQrCode.vue";

const oss_domain = ref<string>(import.meta.env.VITE_OSS_DOMAIN as string);

const initMaterialsForm = () => {
  return <MaterialsRequest>{
    page: 1,
    size: 10,
    name: "",
    image: "",
    model: "",
    material: "",
    specification: "",
    surface_treatment: "",
    strength_grade: "",
  };
};

const form = ref<MaterialsRequest>(initMaterialsForm());
const materials = ref<Material[]>([]);
const total = ref<number>(0);
const loading = ref<boolean>(false);
const showMoreFilters = ref<boolean>(false);

const moreFilterCount = computed(() => {
  let count = 0;
  if (form.value.material) count += 1;
  if (form.value.surface_treatment) count += 1;
  if (form.value.strength_grade) count += 1;
  return count;
});

const getMaterials = async () => {
  loading.value = true;
  try {
    const res = await reqMaterials(form.value);
    if (res.code === 200) {
      materials.value = res.data.list ?? [];
      total.value = res.data.total;
    } else {
      if (res.code !== 401) ElMessage.error(res.msg);
      materials.value = [];
      total.value = 0;
    }
  } finally {
    loading.value = false;
  }
};

const handleSearch = async () => {
  form.value.page = 1;
  await getMaterials();
};

const reset = async () => {
  form.value = initMaterialsForm();
  await getMaterials();
};

const title = ref<string>("");
const visible = ref<boolean>(false);
const action = ref<string>("");
const qrVisible = ref<boolean>(false);
const activeQrMaterial = ref<Material | null>(null);
const activeQrDataUrl = ref<string>("");

const initMaterial = () => {
  return <Material>{
    id: "",
    name: "",
    image: "",
    model: "",
    material: "",
    specification: "",
    surface_treatment: "",
    strength_grade: "",
    quantity: 0,
    unit: "",
    remark: "",
    prices: [],
    creator: "",
    creator_name: "",
    created_at: 0,
    updated_at: 0,
  };
};

const material = ref<Material>(initMaterial());

const add = () => {
  action.value = "add";
  material.value = initMaterial();
  title.value = "添加物料";
  visible.value = true;
};

const edit = (item: Material) => {
  action.value = "edit";
  material.value = item;
  title.value = `修改物料[${item.name}]`;
  visible.value = true;
};

const remove = async (id: string) => {
  const req = <MaterialIdRequest>{ id };
  const res = await reqRemoveMaterial(req);
  if (res.code === 200) {
    ElMessage.success(res.msg);
    await getMaterials();
  } else {
    ElMessage.error(res.msg);
  }
};

const sortedPrices = (row: Material) => {
  const list = Array.isArray(row.prices) ? [...row.prices] : [];
  return list.sort((a, b) => (b.since || 0) - (a.since || 0));
};

const formatPriceCustomer = (customerName?: string) => {
  const raw = String(customerName ?? "").trim();
  if (!raw) return "";
  return nameEncrypt(raw) || raw;
};

const removeMaterialPrice = async (
  item: Material,
  customer_id: string,
  price: number,
  customer_name?: string,
) => {
  const customerLabel = formatPriceCustomer(customer_name);
  const confirmTarget = customerLabel
    ? `[${item.model}] ${customerLabel}`
    : `[${item.model}]`;
  const result = await ElMessageBox.confirm(
    `确认删除 ${confirmTarget} 单价：¥ ${price}？`,
    "删除客户单价",
    {
      confirmButtonText: "确认删除",
      cancelButtonText: "取消",
      type: "warning",
    },
  ).catch((reason) => reason);

  if (result !== "confirm") {
    return;
  }

  const res = await reqRemoveMaterialPrice(item.id, customer_id, price);
  if (res.code === 200) {
    ElMessage.success(res.msg);
    item.prices = (item.prices ?? []).filter(
      (p) => !(p.customer_id === customer_id && p.price === price),
    );
  } else {
    ElMessage.error(res.msg);
  }
};

const handleSuccess = () => {
  void getMaterials();
  visible.value = false;
};

const openQrCode = (item: Material) => {
  if (!canGenerateMaterialModelQrCode(item.model)) {
    return;
  }
  activeQrMaterial.value = item;
  activeQrDataUrl.value = "";
  qrVisible.value = true;
};

const copyModelCode = async (model?: string) => {
  const clean = normalizeMaterialModelForQr(model);
  if (!clean) return;
  try {
    if (navigator.clipboard?.writeText) {
      await navigator.clipboard.writeText(clean);
      ElMessage.success(`已复制型号 ${clean}`);
      return;
    }
  } catch {
    // fallback below
  }
  const textarea = document.createElement("textarea");
  textarea.value = clean;
  textarea.style.position = "fixed";
  textarea.style.opacity = "0";
  document.body.appendChild(textarea);
  textarea.select();
  try {
    document.execCommand("copy");
    ElMessage.success(`已复制型号 ${clean}`);
  } catch {
    ElMessage.info(`型号：${clean}`);
  } finally {
    document.body.removeChild(textarea);
  }
};

const saveQrImage = () => {
  if (!activeQrDataUrl.value || !activeQrMaterial.value) return;
  const link = document.createElement("a");
  link.href = activeQrDataUrl.value;
  link.download = buildMaterialQrFilename(activeQrMaterial.value.model);
  document.body.appendChild(link);
  link.click();
  document.body.removeChild(link);
};

onMounted(() => {
  void getMaterials();
});
</script>

<template>
  <div class="material-list-page">
    <ListPage>
      <template #filter>
        <el-form inline :model="form" @submit.prevent="handleSearch">
          <el-form-item label="名称" prop="name">
            <el-input v-model.trim="form.name" clearable placeholder="输入物料名称" style="width: 170px" />
          </el-form-item>
          <el-form-item label="型号" prop="model">
            <el-input v-model.trim="form.model" clearable placeholder="输入型号" style="width: 165px" />
          </el-form-item>
          <el-form-item label="规格" prop="specification">
            <el-input v-model.trim="form.specification" clearable placeholder="输入规格" style="width: 165px" />
          </el-form-item>
          <el-form-item>
            <el-button type="primary" native-type="submit" icon="Search">查询</el-button>
            <el-button icon="RefreshRight" @click="reset">重置</el-button>
            <el-button link type="primary" @click="showMoreFilters = !showMoreFilters">
              {{ showMoreFilters ? "收起筛选" : "更多筛选" }}
              <span v-if="!showMoreFilters && moreFilterCount > 0" class="filter-count-dot">
                {{ moreFilterCount }}
              </span>
            </el-button>
          </el-form-item>

          <div v-show="showMoreFilters" class="more-filters-row">
            <el-form-item label="材质" prop="material">
              <el-input v-model.trim="form.material" clearable placeholder="如 304 / 碳钢" style="width: 155px" />
            </el-form-item>
            <el-form-item label="表面处理" prop="surface_treatment">
              <el-input v-model.trim="form.surface_treatment" clearable placeholder="如 热镀锌" style="width: 155px" />
            </el-form-item>
            <el-form-item label="强度等级" prop="strength_grade">
              <el-input v-model.trim="form.strength_grade" clearable placeholder="如 8.8 / Q235" style="width: 155px" />
            </el-form-item>
          </div>
        </el-form>
      </template>

      <template #toolbar>
        <el-button type="primary" icon="CirclePlus" @click="add">添加物料</el-button>
      </template>

      <el-table v-loading="loading" border stripe :data="materials" row-key="id">
        <template #empty>
          <el-empty description="暂无符合条件的物料" :image-size="68" />
        </template>

        <el-table-column label="型号 / 物料名称" min-width="220" fixed>
          <template #default="{ row }">
            <div class="mat-main-cell">
              <div class="mat-model zs-num" :title="row.model">{{ row.model || "—" }}</div>
              <div class="mat-name" :title="row.name">{{ row.name || "—" }}</div>
            </div>
          </template>
        </el-table-column>

        <el-table-column label="图片" width="76" align="center">
          <template #default="{ row }">
            <el-image
              v-if="row.image"
              class="row-thumb"
              fit="contain"
              :src="row.image.endsWith('.svg') ? `${oss_domain}${row.image}` : `${oss_domain}${row.image}_148x148`"
              :preview-src-list="[`${oss_domain}${row.image}`]"
              hide-on-click-modal
              preview-teleported
            />
            <span v-else class="text-gray-500">—</span>
          </template>
        </el-table-column>

        <el-table-column label="二维码" width="84" align="center">
          <template #default="{ row }">
            <button
              v-if="canGenerateMaterialModelQrCode(row.model)"
              type="button"
              class="row-qr-btn"
              :title="`点击放大查看型号二维码：${normalizeMaterialModelForQr(row.model)}`"
              @click="openQrCode(row)"
            >
              <MaterialModelQrCode :model="row.model" :size="44" :margin="1" />
            </button>
            <span v-else class="text-gray-500">—</span>
          </template>
        </el-table-column>

        <el-table-column label="规格" prop="specification" min-width="190" show-overflow-tooltip>
          <template #default="{ row }">{{ row.specification || "—" }}</template>
        </el-table-column>

        <el-table-column label="单位" prop="unit" width="72" align="center">
          <template #default="{ row }">{{ row.unit || "—" }}</template>
        </el-table-column>

        <el-table-column label="客户定价" min-width="320">
          <template #default="{ row }">
            <div v-if="Array.isArray(row.prices) && row.prices.length > 0" class="price-list">
              <div
                v-for="(one, idx) in sortedPrices(row)"
                :key="`${one.customer_id}-${one.price}-${one.since}-${idx}`"
                class="price-list-item"
              >
                <div class="price-item-info">
                  <MoneyText :value="one.price" :precision="3" tone="primary" bold />
                  <span
                    v-if="formatPriceCustomer(one.customer_name)"
                    class="price-item-customer"
                    :title="one.customer_name"
                  >
                    {{ formatPriceCustomer(one.customer_name) }}
                  </span>
                  <span v-if="one.since > 0" class="price-item-date zs-num">
                    {{ DateFormat(one.since) }}
                  </span>
                </div>
                <el-button
                  link
                  type="danger"
                  size="small"
                  class="price-item-del"
                  @click="removeMaterialPrice(row, one.customer_id, one.price, one.customer_name)"
                >
                  删除
                </el-button>
              </div>
            </div>
            <span v-else class="text-gray-500">暂无定价</span>
          </template>
        </el-table-column>

        <el-table-column label="材质" prop="material" min-width="110" show-overflow-tooltip>
          <template #default="{ row }">{{ row.material || "—" }}</template>
        </el-table-column>

        <el-table-column label="表面处理" prop="surface_treatment" min-width="110" show-overflow-tooltip>
          <template #default="{ row }">{{ row.surface_treatment || "—" }}</template>
        </el-table-column>

        <el-table-column label="强度等级" prop="strength_grade" min-width="100" show-overflow-tooltip>
          <template #default="{ row }">{{ row.strength_grade || "—" }}</template>
        </el-table-column>

        <el-table-column label="安全库存" prop="quantity" width="100" align="right">
          <template #default="{ row }">
            <span class="zs-num">{{ formatQuantity(row.quantity ?? 0) }}</span>
          </template>
        </el-table-column>

        <el-table-column label="备注" prop="remark" min-width="130" show-overflow-tooltip>
          <template #default="{ row }">{{ row.remark || "—" }}</template>
        </el-table-column>

        <el-table-column label="创建人" prop="creator_name" width="100" show-overflow-tooltip>
          <template #default="{ row }">{{ row.creator_name || "—" }}</template>
        </el-table-column>

        <el-table-column label="创建时间" prop="created_at" width="165" align="center">
          <template #default="{ row }">
            <span class="zs-num">{{ TimeFormat(row.created_at) }}</span>
          </template>
        </el-table-column>

        <el-table-column label="修改时间" prop="updated_at" width="165" align="center">
          <template #default="{ row }">
            <span class="zs-num">{{ TimeFormat(row.updated_at) }}</span>
          </template>
        </el-table-column>

        <el-table-column label="操作" fixed="right" width="130">
          <template #default="{ row }">
            <div class="ops-links">
              <perms-button
                perms="material:material:edit"
                :type="Types.warning"
                :size="Sizes.small"
                link
                @click="edit(row)"
              />
              <el-popconfirm
                :title="`确定删除物料[${row.name}]吗?`"
                icon="InfoFilled"
                icon-color="#C62828"
                cancel-button-text="取消"
                confirm-button-text="确认删除"
                cancel-button-type="info"
                confirm-button-type="danger"
                width="280"
                @confirm="remove(row.id)"
              >
                <template #reference>
                  <perms-button
                    perms="material:material:delete"
                    :type="Types.danger"
                    :size="Sizes.small"
                    link
                  />
                </template>
              </el-popconfirm>
            </div>
          </template>
        </el-table-column>
      </el-table>

      <template #pagination>
        <Pagination
          v-model:page="form.page"
          v-model:size="form.size"
          :total="total"
          :page-sizes="[10, 20, 30, 50]"
          :disabled="loading"
          @change="getMaterials"
        />
      </template>
    </ListPage>

    <el-dialog
      v-model="visible"
      :title="title"
      draggable
      destroy-on-close
      width="800px"
      :close-on-click-modal="false"
    >
      <Item
        v-if="visible"
        :material="material"
        @success="handleSuccess"
        @cancel="visible = false"
      />
    </el-dialog>

    <el-dialog
      v-model="qrVisible"
      title="型号二维码"
      draggable
      destroy-on-close
      width="380px"
      :close-on-click-modal="false"
    >
      <div v-if="qrVisible && activeQrMaterial" class="qr-dialog-body">
        <div class="qr-dialog-frame">
          <MaterialModelQrCode
            :model="activeQrMaterial.model"
            :size="220"
            :margin="2"
            @generated="activeQrDataUrl = $event"
          />
        </div>
        <div class="qr-dialog-model zs-num">
          {{ normalizeMaterialModelForQr(activeQrMaterial.model) }}
        </div>
        <div v-if="activeQrMaterial.name" class="qr-dialog-meta">
          {{ activeQrMaterial.name }}
          <span v-if="activeQrMaterial.specification">
            · {{ activeQrMaterial.specification }}
          </span>
        </div>
        <div class="qr-dialog-actions">
          <el-button @click="copyModelCode(activeQrMaterial.model)">复制型号</el-button>
          <el-button
            type="primary"
            :disabled="!activeQrDataUrl"
            @click="saveQrImage"
          >
            保存二维码
          </el-button>
          <el-button @click="qrVisible = false">关闭</el-button>
        </div>
      </div>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.more-filters-row {
  display: flex;
  flex-basis: 100%;
  flex-wrap: wrap;
  align-items: center;
  padding-top: 8px;
  margin-top: 2px;
  border-top: 1px dashed var(--zs-border);
}

.filter-count-dot {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-width: 18px;
  height: 18px;
  padding: 0 5px;
  margin-left: 4px;
  font-family: var(--zs-font-num);
  font-size: 11px;
  font-weight: 700;
  color: #fff;
  background-color: var(--zs-brand);
  border-radius: 999px;
}

.row-thumb {
  display: block;
  width: 44px;
  height: 44px;
  margin: 0 auto;
  background-color: var(--zs-surface-subtle);
  border: 1px solid var(--zs-border);
  border-radius: 4px;
}

.row-qr-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  padding: 2px;
  margin: 0 auto;
  vertical-align: middle;
  cursor: pointer;
  background-color: #fff;
  border: 1px solid var(--zs-border);
  border-radius: 4px;
  transition: border-color 0.14s ease, box-shadow 0.14s ease;

  &:hover {
    border-color: var(--zs-brand);
    box-shadow: 0 0 0 2px var(--zs-brand-soft);
  }
}

.qr-dialog-body {
  display: flex;
  flex-direction: column;
  gap: 10px;
  align-items: center;
  text-align: center;
}

.qr-dialog-frame {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  padding: 8px;
  background-color: #fff;
  border: 1px solid var(--zs-border);
  border-radius: var(--zs-radius-md);
}

.qr-dialog-model {
  font-size: 16px;
  font-weight: 700;
  color: var(--zs-ink);
  word-break: break-all;
}

.qr-dialog-meta {
  font-size: 12.5px;
  color: var(--zs-ink-secondary);
  word-break: break-all;
}

.qr-dialog-actions {
  display: flex;
  gap: 8px;
  justify-content: center;
  width: 100%;
  margin-top: 6px;
}

.mat-main-cell {
  display: flex;
  flex-direction: column;
  gap: 2px;
  min-width: 0;
}

.mat-model {
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: 14px;
  font-weight: 700;
  color: var(--zs-ink);
  white-space: nowrap;
}

.mat-name {
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: 12.5px;
  color: var(--zs-brand-deep);
  white-space: nowrap;
}

.price-list {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.price-list-item {
  display: flex;
  gap: 8px;
  align-items: center;
  justify-content: space-between;
  padding: 3px 8px;
  background-color: var(--zs-surface-subtle);
  border: 1px solid var(--zs-border);
  border-radius: var(--zs-radius-sm);
}

.price-item-info {
  display: flex;
  flex: 1;
  flex-wrap: wrap;
  gap: 2px 8px;
  align-items: baseline;
  min-width: 0;
  font-size: 12.5px;
  line-height: 1.45;
}

.price-item-customer {
  color: var(--zs-ink);
  word-break: break-all;
}

.price-item-date {
  font-size: 11.5px;
  color: var(--zs-ink-muted);
  white-space: nowrap;
}

.price-item-del {
  flex-shrink: 0;
  height: auto;
  padding: 0 2px;
  font-size: 12px;
}

.ops-links {
  display: flex;
  flex-wrap: wrap;
  gap: 2px 6px;
  align-items: center;

  :deep(.el-button + .el-button) {
    margin-left: 0;
  }
}
</style>
