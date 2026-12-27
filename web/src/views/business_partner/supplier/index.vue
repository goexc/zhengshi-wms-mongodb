<script setup lang="ts">
import { computed, onMounted, ref } from "vue";
import { ElMessage } from "element-plus";
import {
  type Supplier,
  type SuppliersRequest,
  type SupplierStatusRequest,
} from "@/api/supplier/types.ts";
import { reqChangeSupplierStatus, reqSetSupplierDefaultTaxMode, reqSuppliers } from "@/api/supplier";
import {
  PARTNER_TAX_MODE_OPTIONS,
  type PartnerDefaultTaxMode,
  normalizePartnerTaxMode,
  partnerTaxModeShortLabel,
  partnerTaxModeTagType,
} from "@/enums/tax.ts";
import { Sizes, Types } from "@/utils/enum.ts";
import { TimeFormat } from "@/utils/time.ts";
import { useAuthStore } from "@/store/modules/auth.ts";
import Status from "./components/Status.vue";
import Item from "./components/Item.vue";
import PartnerTransaction from "../components/PartnerTransaction.vue";
import { SupplierLevels } from "@/enums/supplier.ts";

const initSuppliersForm = () => {
  return <SuppliersRequest>{
    page: 1,
    size: 10,
    name: "",
    code: "",
    manager: "",
    contact: "",
    email: "",
    level: 0,
    default_tax_mode: "",
    operating_entity_id: "",
  };
};

const levelText = (level: number) => {
  switch (level) {
    case 1:
      return "一级";
    case 2:
      return "二级";
    case 3:
      return "三级";
    default:
      return "未知";
  }
};

const levelType = (level: number): "success" | "warning" | "danger" | "info" => {
  switch (level) {
    case 1:
      return "success";
    case 2:
      return "warning";
    case 3:
      return "danger";
    default:
      return "info";
  }
};

const statusType = (status: string): "primary" | "success" | "info" | "warning" | "danger" => {
  switch (status) {
    case "审核中":
      return "primary";
    case "审核不通过":
    case "黑名单":
      return "danger";
    case "活动":
      return "success";
    case "停用":
      return "info";
    case "合同到期":
      return "warning";
    default:
      return "info";
  }
};

const oss_domain = ref<string>(import.meta.env.VITE_OSS_DOMAIN);

const loading = ref<boolean>(false);
const showMoreFilters = ref<boolean>(false);
const suppliersForm = ref<SuppliersRequest>(initSuppliersForm());
const suppliers = ref<Supplier[]>([]);
const total = ref<number>(0);

const moreFilterCount = computed(() => {
  let count = 0;
  if (suppliersForm.value.manager) count += 1;
  if (suppliersForm.value.contact) count += 1;
  if (suppliersForm.value.email) count += 1;
  return count;
});

const getSuppliers = async () => {
  loading.value = true;
  try {
    const res = await reqSuppliers(suppliersForm.value);
    if (res.code === 200) {
      suppliers.value = res.data.list ?? [];
      total.value = res.data.total;
    } else {
      suppliers.value = [];
      total.value = 0;
      if (res.code !== 401) ElMessage.error(res.msg || "查询供应商失败");
    }
  } finally {
    loading.value = false;
  }
};

const handleSearch = async () => {
  suppliersForm.value.page = 1;
  await getSuppliers();
};

const reset = async () => {
  suppliersForm.value = initSuppliersForm();
  await getSuppliers();
};

const remove = async (id: string) => {
  const req = <SupplierStatusRequest>{ id, status: "删除" };
  const res = await reqChangeSupplierStatus(req);
  if (res.code === 200) {
    ElMessage.success(res.msg);
    await getSuppliers();
  } else {
    ElMessage.error(res.msg);
  }
};

const authStore = useAuthStore();
const canManageTransaction = computed(() =>
  authStore.authButtonListGet.some((item) => item.perms === "business_partner:supplier:transaction"),
);
const canEditSupplier = computed(() =>
  authStore.authButtonListGet.some((item) => item.perms === "business_partner:supplier:edit"),
);
const quickUpdatingTaxId = ref<string>("");

const handleQuickSetTaxMode = async (row: Supplier, mode: PartnerDefaultTaxMode) => {
  if (!row.id || normalizePartnerTaxMode(row.default_tax_mode) === mode) return;
  quickUpdatingTaxId.value = row.id;
  try {
    const res = await reqSetSupplierDefaultTaxMode({ id: row.id, default_tax_mode: mode });
    if (res.code === 200) {
      row.default_tax_mode = mode;
      ElMessage.success(`已更新[${row.name}]默认计税方式为「${partnerTaxModeShortLabel(mode)}」`);
      if (suppliersForm.value.default_tax_mode) {
        await getSuppliers();
      }
    } else {
      ElMessage.error(res.msg || "更新默认计税方式失败");
    }
  } finally {
    quickUpdatingTaxId.value = "";
  }
};
const title = ref<string>("");
const visible = ref<boolean>(false);
const action = ref<string>("");
const dialogWidth = ref<number>(800);
const txPreset = ref<"increase" | "payment" | "">("");

const initSupplier = () => {
  return <Supplier>{
    id: "",
    type: "企业",
    name: "",
    level: 1,
    code: "",
    image: "",
    legal_representative: "",
    unified_social_credit_identifier: "",
    address: "",
    manager: "",
    contact: "",
    status: "",
    remark: "",
    default_tax_mode: "tax_unset",
    operating_entity_id: "",
    operating_entity_name: "",
    operating_entity_short_name: "",
  };
};

const supplier = ref<Supplier>(initSupplier());

const add = async () => {
  action.value = "add";
  dialogWidth.value = 800;
  supplier.value = initSupplier();
  title.value = "添加供应商";
  visible.value = true;
};

const edit = (item: Supplier) => {
  action.value = "edit";
  dialogWidth.value = 800;
  supplier.value = item;
  title.value = `修改供应商[${item.name}]`;
  visible.value = true;
};

const changeStatus = (item: Supplier) => {
  action.value = "status";
  dialogWidth.value = 600;
  supplier.value = item;
  title.value = `修改供应商[${item.name}]状态`;
  visible.value = true;
};

const openTransactions = (item: Supplier, preset: "increase" | "payment" | "" = "") => {
  action.value = "transaction";
  dialogWidth.value = 1120;
  txPreset.value = preset;
  supplier.value = item;
  title.value = `供应商[${item.name}]财务流水`;
  visible.value = true;
};

const handleSuccess = () => {
  void getSuppliers();
  visible.value = false;
};

onMounted(() => {
  void getSuppliers();
});
</script>

<template>
  <div class="partner-page">
    <ListPage>
      <template #filter>
        <el-form
          v-auth="'business_partner:supplier:list'"
          inline
          :model="suppliersForm"
          @submit.prevent="handleSearch"
        >
          <el-form-item prop="name" label="供应商名称">
            <el-input v-model.trim="suppliersForm.name" placeholder="输入供应商名称" clearable style="width: 190px" />
          </el-form-item>
          <el-form-item prop="code" label="编号">
            <el-input v-model.trim="suppliersForm.code" placeholder="输入编号" clearable style="width: 145px" />
          </el-form-item>
          <el-form-item prop="level" label="等级">
            <el-select v-model="suppliersForm.level" filterable placeholder="全部等级" clearable style="width: 130px">
              <el-option v-for="(one, idx) in SupplierLevels" :key="idx" :label="one.label" :value="one.value" />
            </el-select>
          </el-form-item>
          <el-form-item prop="operating_entity_id" label="我方主体">
            <OperatingEntitySelect v-model="suppliersForm.operating_entity_id" status="all" placeholder="全部经营主体" width="180px" />
          </el-form-item>
          <el-form-item prop="default_tax_mode" label="默认计税">
            <el-select
              v-model="suppliersForm.default_tax_mode"
              placeholder="全部计税方式"
              clearable
              style="width: 155px"
              @change="handleSearch"
            >
              <el-option
                v-for="opt in PARTNER_TAX_MODE_OPTIONS"
                :key="opt.value"
                :label="opt.shortLabel"
                :value="opt.value"
              />
            </el-select>
          </el-form-item>
          <el-form-item>
            <perms-button
              perms="business_partner:supplier:list"
              :type="Types.primary"
              :size="Sizes.default"
              native-type="submit"
            />
            <perms-button
              perms="business_partner:supplier:list"
              :type="Types.empty"
              :size="Sizes.default"
              icon="Refresh"
              text="重置"
              @click="reset"
            />
            <el-button link type="primary" @click="showMoreFilters = !showMoreFilters">
              {{ showMoreFilters ? "收起筛选" : "更多筛选" }}
              <span v-if="!showMoreFilters && moreFilterCount > 0" class="filter-count-dot">
                {{ moreFilterCount }}
              </span>
            </el-button>
          </el-form-item>

          <div v-show="showMoreFilters" class="more-filters-row">
            <el-form-item prop="manager" label="负责人">
              <el-input v-model.trim="suppliersForm.manager" placeholder="输入负责人" clearable style="width: 160px" />
            </el-form-item>
            <el-form-item prop="contact" label="联系方式">
              <el-input v-model.trim="suppliersForm.contact" placeholder="输入联系方式" clearable style="width: 170px" />
            </el-form-item>
            <el-form-item prop="email" label="Email">
              <el-input v-model.trim="suppliersForm.email" placeholder="输入 Email" clearable style="width: 190px" />
            </el-form-item>
          </div>
        </el-form>
      </template>

      <template #toolbar>
        <el-button type="primary" icon="CirclePlus" @click="add">添加供应商</el-button>
        <el-button
          :type="suppliersForm.default_tax_mode === 'tax_unset' ? 'warning' : 'default'"
          plain
          @click="
            suppliersForm.default_tax_mode = suppliersForm.default_tax_mode === 'tax_unset' ? '' : 'tax_unset';
            handleSearch();
          "
        >
          {{ suppliersForm.default_tax_mode === "tax_unset" ? "查看全部供应商" : "仅看未设含税" }}
        </el-button>
      </template>

      <template #toolbar-right>
        <span class="toolbar-meta">展开行可查看工商档案、LOGO 及修改记录</span>
      </template>

      <el-table v-loading="loading" border stripe :data="suppliers" row-key="id">
        <template #empty>
          <el-empty description="暂无符合条件的供应商" :image-size="68" />
        </template>

        <el-table-column type="expand" width="44">
          <template #default="{ row }">
            <div class="partner-expand">
              <div v-if="row.image" class="expand-logo">
                <el-image
                  class="expand-img"
                  fit="contain"
                  :src="row.image.endsWith('.svg') ? `${oss_domain}${row.image}` : `${oss_domain}${row.image}_148x148`"
                  :preview-src-list="[`${oss_domain}${row.image}`]"
                  hide-on-click-modal
                  preview-teleported
                />
              </div>
              <el-descriptions :column="3" size="small" border class="expand-desc">
                <el-descriptions-item label="供应商类型">{{ row.type || "—" }}</el-descriptions-item>
                <el-descriptions-item label="法定代表人">{{ row.legal_representative || "—" }}</el-descriptions-item>
                <el-descriptions-item label="信用代码">
                  <span class="zs-num">{{ row.unified_social_credit_identifier || "—" }}</span>
                </el-descriptions-item>
                <el-descriptions-item label="Email">{{ row.email || "—" }}</el-descriptions-item>
                <el-descriptions-item label="地址" :span="2">{{ row.address || "—" }}</el-descriptions-item>
                <el-descriptions-item label="创建人">{{ row.create_by || "—" }}</el-descriptions-item>
                <el-descriptions-item label="创建时间">
                  <span class="zs-num">{{ TimeFormat(row.created_at) }}</span>
                </el-descriptions-item>
                <el-descriptions-item label="修改时间">
                  <span class="zs-num">{{ TimeFormat(row.updated_at) }}</span>
                </el-descriptions-item>
              </el-descriptions>
            </div>
          </template>
        </el-table-column>

        <el-table-column label="供应商信息" min-width="230" fixed>
          <template #default="{ row }">
            <div class="partner-main-cell">
              <div class="partner-name" :title="row.name">{{ row.name }}</div>
              <div class="partner-sub">
                <span v-if="row.code" class="partner-code zs-num">{{ row.code }}</span>
                <el-tag :type="levelType(row.level)" size="small" effect="plain">
                  {{ levelText(row.level) }}
                </el-tag>
              </div>
            </div>
          </template>
        </el-table-column>

        <el-table-column label="我方交易主体" min-width="150" show-overflow-tooltip>
          <template #default="{ row }">
            <el-tooltip
              v-if="row.operating_entity_name || row.operating_entity_short_name"
              :content="row.operating_entity_name || row.operating_entity_short_name"
              placement="top"
            >
              <el-tag type="info" effect="plain" size="small">
                {{ row.operating_entity_short_name || row.operating_entity_name }}
              </el-tag>
            </el-tooltip>
            <span v-else class="text-gray-500">—</span>
          </template>
        </el-table-column>

        <el-table-column label="应付账款" width="235" align="right">
          <template #default="{ row }">
            <div class="account-cell">
              <div class="account-primary">
                <MoneyText :value="row.payable_balance" :precision="4" tone="danger" bold />
              </div>
              <div v-if="Number(row.prepaid_balance ?? 0) > 0" class="account-credit">
                <span class="account-credit-label">预付</span>
                <MoneyText :value="row.prepaid_balance" :precision="4" tone="success" />
              </div>
              <div v-if="canManageTransaction" class="account-links">
                <el-button link type="danger" size="small" @click="openTransactions(row, 'increase')">+应付</el-button>
                <el-button link type="success" size="small" @click="openTransactions(row, 'payment')">-结款</el-button>
                <el-button link type="primary" size="small" @click="openTransactions(row)">流水</el-button>
              </div>
            </div>
          </template>
        </el-table-column>

        <el-table-column label="默认计税" width="120" align="center">
          <template #default="{ row }">
            <el-dropdown
              v-if="canEditSupplier"
              trigger="click"
              @command="(cmd: PartnerDefaultTaxMode) => handleQuickSetTaxMode(row, cmd)"
            >
              <el-tag
                :type="partnerTaxModeTagType(row.default_tax_mode)"
                :effect="normalizePartnerTaxMode(row.default_tax_mode) === 'tax_unset' ? 'dark' : 'light'"
                size="small"
                style="cursor: pointer"
                title="点击快速切换默认计税方式"
              >
                {{ quickUpdatingTaxId === row.id ? "保存中..." : partnerTaxModeShortLabel(row.default_tax_mode) }}
              </el-tag>
              <template #dropdown>
                <el-dropdown-menu>
                  <el-dropdown-item
                    v-for="opt in PARTNER_TAX_MODE_OPTIONS"
                    :key="opt.value"
                    :command="opt.value"
                    :disabled="normalizePartnerTaxMode(row.default_tax_mode) === opt.value"
                  >
                    {{ opt.label }}
                  </el-dropdown-item>
                </el-dropdown-menu>
              </template>
            </el-dropdown>
            <el-tag
              v-else
              :type="partnerTaxModeTagType(row.default_tax_mode)"
              :effect="normalizePartnerTaxMode(row.default_tax_mode) === 'tax_unset' ? 'dark' : 'light'"
              size="small"
            >
              {{ partnerTaxModeShortLabel(row.default_tax_mode) }}
            </el-tag>
          </template>
        </el-table-column>

        <el-table-column label="状态" prop="status" width="96" align="center">
          <template #default="{ row }">
            <el-tag :type="statusType(row.status)" size="small">{{ row.status }}</el-tag>
          </template>
        </el-table-column>

        <el-table-column label="负责人 / 联系" min-width="170" show-overflow-tooltip>
          <template #default="{ row }">
            <div v-if="row.manager || row.contact" class="contact-cell">
              <span class="contact-name">{{ row.manager || "—" }}</span>
              <span v-if="row.contact" class="contact-phone zs-num">{{ row.contact }}</span>
            </div>
            <span v-else class="text-gray-500">—</span>
          </template>
        </el-table-column>

        <el-table-column label="备注" prop="remark" min-width="140" show-overflow-tooltip>
          <template #default="{ row }">
            <span>{{ row.remark || "—" }}</span>
          </template>
        </el-table-column>

        <el-table-column label="操作" fixed="right" width="215">
          <template #default="{ row }">
            <div class="ops-links">
              <perms-button
                perms="business_partner:supplier:transaction"
                :type="Types.success"
                :size="Sizes.small"
                link
                text="流水"
                @click="openTransactions(row)"
              />
              <perms-button
                perms="business_partner:supplier:status"
                :type="Types.primary"
                :size="Sizes.small"
                link
                @click="changeStatus(row)"
              />
              <perms-button
                perms="business_partner:supplier:edit"
                :type="Types.warning"
                :size="Sizes.small"
                link
                @click="edit(row)"
              />
              <el-popconfirm
                :title="`确定删除供应商[${row.name}]吗?`"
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
                    perms="business_partner:supplier:delete"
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
          v-model:page="suppliersForm.page"
          v-model:size="suppliersForm.size"
          :total="total"
          :page-sizes="[10, 20, 30, 50]"
          :disabled="loading"
          @change="getSuppliers"
        />
      </template>
    </ListPage>

    <el-dialog
      v-model="visible"
      :title="title"
      draggable
      destroy-on-close
      :width="dialogWidth"
      :close-on-click-modal="false"
    >
      <Item
        v-if="visible && ['add', 'edit'].includes(action)"
        :supplier="supplier"
        @success="handleSuccess"
        @cancel="visible = false"
      />
      <Status
        v-if="visible && action === 'status'"
        :supplier="supplier"
        @success="handleSuccess"
        @cancel="visible = false"
      />
      <PartnerTransaction
        v-if="visible && action === 'transaction'"
        partner-kind="supplier"
        :partner-id="supplier.id"
        :partner-name="supplier.name"
        :initial-payable="supplier.payable_balance"
        :initial-prepaid="supplier.prepaid_balance"
        :initial-preset="txPreset"
        @changed="getSuppliers"
      />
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

.toolbar-meta {
  font-size: 12px;
  color: var(--zs-ink-muted);
}

.partner-expand {
  display: flex;
  gap: 16px;
  align-items: flex-start;
  padding: 12px 16px;
  background-color: var(--zs-surface-subtle);
}

.expand-logo {
  flex-shrink: 0;
  padding: 6px;
  background-color: var(--zs-surface);
  border: 1px solid var(--zs-border);
  border-radius: var(--zs-radius-sm);
}

.expand-img {
  display: block;
  width: 72px;
  height: 72px;
}

.expand-desc {
  flex: 1;
  min-width: 0;
}

.partner-main-cell {
  display: flex;
  flex-direction: column;
  gap: 3px;
  min-width: 0;
}

.partner-name {
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: 14px;
  font-weight: 700;
  color: var(--zs-brand-deep);
  white-space: nowrap;
}

.partner-sub {
  display: flex;
  gap: 6px;
  align-items: center;
  font-size: 12px;
  color: var(--zs-ink-muted);
}

.partner-code {
  padding: 0 5px;
  background-color: var(--zs-surface-subtle);
  border: 1px solid var(--zs-border);
  border-radius: 3px;
}

.account-cell {
  display: flex;
  flex-direction: column;
  gap: 3px;
  align-items: flex-end;
}

.account-primary {
  font-size: 14.5px;
  line-height: 1.25;
}

.account-credit {
  display: inline-flex;
  gap: 4px;
  align-items: baseline;
  font-size: 12px;
}

.account-credit-label {
  color: var(--zs-ink-muted);
}

.account-links {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
  justify-content: flex-end;
  margin-top: 2px;

  :deep(.el-button + .el-button) {
    margin-left: 4px;
  }
}

.contact-cell {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.contact-name {
  font-weight: 500;
  color: var(--zs-ink);
}

.contact-phone {
  font-size: 12px;
  color: var(--zs-ink-muted);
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
