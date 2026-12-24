<script setup lang="ts">
import { onMounted, ref } from "vue";
import { ElMessage, ElMessageBox } from "element-plus";
import {
  reqChangeOperatingEntityStatus,
  reqOperatingEntities,
  reqRemoveOperatingEntity,
  reqSetDefaultOperatingEntity,
} from "@/api/operating_entity";
import type {
  OperatingEntity,
  OperatingEntityPageRequest,
} from "@/api/operating_entity/types.ts";
import {
  getOperatingEntityStatusTagType,
  OPERATING_ENTITY_STATUS_OPTIONS,
  OPERATING_ENTITY_TAXPAYER_OPTIONS,
} from "@/enums/operating_entity.ts";
import { Sizes, Types } from "@/utils/enum.ts";
import { TimeFormat } from "@/utils/time.ts";
import Item from "./components/Item.vue";

defineOptions({ name: "AclOperatingEntity" });

const initQuery = (): OperatingEntityPageRequest => ({
  page: 1,
  size: 10,
  keyword: "",
  status: "",
  taxpayer_type: "",
});

const initEmptyEntity = (): OperatingEntity => ({
  id: "",
  code: "",
  name: "",
  short_name: "",
  taxpayer_type: "general_taxpayer",
  taxpayer_type_label: "一般纳税人",
  unified_social_credit_identifier: "",
  legal_representative: "",
  address: "",
  contact: "",
  bank_name: "",
  bank_account: "",
  is_default: false,
  status: "active",
  status_label: "启用",
  sort_id: 0,
  remark: "",
});

const loading = ref(false);
const busyRowIds = ref<Record<string, boolean>>({});
const query = ref<OperatingEntityPageRequest>(initQuery());
const list = ref<OperatingEntity[]>([]);
const total = ref(0);

const visible = ref(false);
const dialogTitle = ref("");
const currentEntity = ref<OperatingEntity>(initEmptyEntity());

const getList = async () => {
  loading.value = true;
  try {
    const res = await reqOperatingEntities(query.value);
    if (res.code === 200) {
      list.value = res.data.list ?? [];
      total.value = res.data.total ?? 0;
    } else {
      list.value = [];
      total.value = 0;
      if (res.code !== 401) {
        ElMessage.error(res.msg || "查询经营主体失败");
      }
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
  currentEntity.value = initEmptyEntity();
  dialogTitle.value = "新增经营主体";
  visible.value = true;
};

const openEdit = (row: OperatingEntity) => {
  currentEntity.value = JSON.parse(JSON.stringify(row));
  dialogTitle.value = `编辑经营主体 [${row.short_name || row.name}]`;
  visible.value = true;
};

const handleSuccess = async () => {
  visible.value = false;
  await getList();
};

const handleToggleStatus = async (row: OperatingEntity) => {
  const nextStatus = row.status === "active" ? "disabled" : "active";
  const actionLabel = nextStatus === "active" ? "启用" : "停用";
  try {
    await ElMessageBox.confirm(
      nextStatus === "disabled"
        ? `确定停用经营主体「${row.name}」吗？停用后历史单据保留不受影响，但新建往来或单据将不可再选。`
        : `确定重新启用经营主体「${row.name}」吗？`,
      `${actionLabel}确认`,
      {
        type: nextStatus === "disabled" ? "warning" : "info",
        confirmButtonText: `确认${actionLabel}`,
        cancelButtonText: "取消",
      },
    );
  } catch {
    return;
  }

  busyRowIds.value[row.id] = true;
  try {
    const res = await reqChangeOperatingEntityStatus({
      id: row.id,
      status: nextStatus,
    });
    if (res.code === 200) {
      ElMessage.success(res.msg || `${actionLabel}成功`);
      await getList();
    } else {
      ElMessage.error(res.msg || `${actionLabel}失败`);
    }
  } finally {
    busyRowIds.value[row.id] = false;
  }
};

const handleSetDefault = async (row: OperatingEntity) => {
  busyRowIds.value[row.id] = true;
  try {
    const res = await reqSetDefaultOperatingEntity({ id: row.id });
    if (res.code === 200) {
      ElMessage.success(res.msg || "已设为默认经营主体");
      await getList();
    } else {
      ElMessage.error(res.msg || "设置默认主体失败");
    }
  } finally {
    busyRowIds.value[row.id] = false;
  }
};

const handleRemove = async (row: OperatingEntity) => {
  busyRowIds.value[row.id] = true;
  try {
    const res = await reqRemoveOperatingEntity({ id: row.id });
    if (res.code === 200) {
      ElMessage.success(res.msg || "删除成功");
      await getList();
    } else {
      ElMessage.error(res.msg || "删除经营主体失败");
    }
  } finally {
    busyRowIds.value[row.id] = false;
  }
};

onMounted(getList);
</script>

<template>
  <ListPage>
    <template #filter>
      <el-form
        v-auth="'acl:operating_entity:list'"
        :model="query"
        inline
        label-width="88px"
        @submit.prevent="search"
      >
        <el-form-item label="关键词" prop="keyword">
          <el-input
            v-model.trim="query.keyword"
            placeholder="主体全称 / 简称 / 编码 / 税号"
            clearable
            style="width: 240px"
          />
        </el-form-item>
        <el-form-item label="纳税人类型" prop="taxpayer_type">
          <el-select
            v-model="query.taxpayer_type"
            placeholder="全部类型"
            clearable
            style="width: 150px"
          >
            <el-option
              v-for="item in OPERATING_ENTITY_TAXPAYER_OPTIONS"
              :key="item.value"
              :label="item.label"
              :value="item.value"
            />
          </el-select>
        </el-form-item>
        <el-form-item label="状态" prop="status">
          <el-select
            v-model="query.status"
            placeholder="全部状态"
            clearable
            style="width: 120px"
          >
            <el-option
              v-for="item in OPERATING_ENTITY_STATUS_OPTIONS"
              :key="item.value"
              :label="item.label"
              :value="item.value"
            />
          </el-select>
        </el-form-item>
        <el-form-item>
          <perms-button
            perms="acl:operating_entity:list"
            :type="Types.primary"
            :size="Sizes.default"
            :plain="false"
            native-type="submit"
          />
          <perms-button
            perms="acl:operating_entity:list"
            :type="Types.empty"
            :size="Sizes.default"
            :plain="true"
            icon="Refresh"
            text="重置"
            @click="reset"
          />
        </el-form-item>
      </el-form>
    </template>

    <template #toolbar>
      <perms-button
        perms="acl:operating_entity:add"
        :type="Types.primary"
        :size="Sizes.default"
        :plain="false"
        icon="Plus"
        text="新增经营主体"
        @click="openAdd"
      />
    </template>

    <template #toolbar-right>
      <span class="toolbar-tip">
        管理本企业旗下经营主体，供往来单位默认绑定、单据快照及打印抬头使用
      </span>
    </template>

    <el-table v-loading="loading" :data="list" border stripe>
      <el-table-column label="编码" prop="code" width="110">
        <template #default="{ row }">
          <span class="zs-num">{{ row.code || "-" }}</span>
        </template>
      </el-table-column>
      <el-table-column label="经营主体全称" prop="name" min-width="230" fixed>
        <template #default="{ row }">
          <div class="entity-name-cell">
            <span class="entity-name">{{ row.name }}</span>
            <el-tag v-if="row.is_default" type="warning" size="small" effect="dark">
              默认主体
            </el-tag>
          </div>
        </template>
      </el-table-column>
      <el-table-column label="主体简称" prop="short_name" width="140" />
      <el-table-column label="纳税人类型" prop="taxpayer_type_label" width="115" align="center">
        <template #default="{ row }">
          <el-tag v-if="row.taxpayer_type_label" size="small" effect="plain">
            {{ row.taxpayer_type_label }}
          </el-tag>
          <span v-else>-</span>
        </template>
      </el-table-column>
      <el-table-column label="统一社会信用代码/税号" prop="unified_social_credit_identifier" width="190">
        <template #default="{ row }">
          <span class="zs-num">{{ row.unified_social_credit_identifier || "-" }}</span>
        </template>
      </el-table-column>
      <el-table-column label="法定代表人" prop="legal_representative" width="105" />
      <el-table-column label="联系电话" prop="contact" width="135">
        <template #default="{ row }">
          <span class="zs-num">{{ row.contact || "-" }}</span>
        </template>
      </el-table-column>
      <el-table-column label="开户银行 / 账号" min-width="210">
        <template #default="{ row }">
          <div v-if="row.bank_name || row.bank_account" class="bank-cell">
            <div>{{ row.bank_name || "-" }}</div>
            <div class="bank-account zs-num">{{ row.bank_account || "" }}</div>
          </div>
          <span v-else>-</span>
        </template>
      </el-table-column>
      <el-table-column label="状态" prop="status" width="84" align="center">
        <template #default="{ row }">
          <el-tag :type="getOperatingEntityStatusTagType(row.status)" size="small">
            {{ row.status_label || (row.status === "disabled" ? "停用" : "启用") }}
          </el-tag>
        </template>
      </el-table-column>
      <el-table-column label="排序" prop="sort_id" width="72" align="center">
        <template #default="{ row }">
          <span class="zs-num">{{ row.sort_id }}</span>
        </template>
      </el-table-column>
      <el-table-column label="备注" prop="remark" min-width="140" show-overflow-tooltip />
      <el-table-column label="更新时间" width="166">
        <template #default="{ row }">
          <span class="zs-num">{{ TimeFormat(row.updated_at || row.created_at) }}</span>
        </template>
      </el-table-column>
      <el-table-column label="操作" fixed="right" width="215">
        <template #default="{ row }">
          <div class="table-ops">
            <perms-button
              v-if="!row.is_default && row.status === 'active'"
              perms="acl:operating_entity:default"
              :type="Types.success"
              :size="Sizes.small"
              :plain="false"
              link
              :loading="Boolean(busyRowIds[row.id])"
              text="设为默认"
              @click="handleSetDefault(row)"
            />
            <perms-button
              perms="acl:operating_entity:edit"
              :type="Types.primary"
              :size="Sizes.small"
              :plain="false"
              link
              text="编辑"
              @click="openEdit(row)"
            />
            <perms-button
              perms="acl:operating_entity:status"
              :type="row.status === 'active' ? Types.warning : Types.success"
              :size="Sizes.small"
              :plain="false"
              link
              :disabled="row.is_default && row.status === 'active'"
              :loading="Boolean(busyRowIds[row.id])"
              :text="row.status === 'active' ? '停用' : '启用'"
              @click="handleToggleStatus(row)"
            />
            <el-popconfirm
              :title="`确定删除经营主体「${row.short_name || row.name}」吗？`"
              confirm-button-text="确认删除"
              cancel-button-text="取消"
              confirm-button-type="danger"
              width="280"
              @confirm="handleRemove(row)"
            >
              <template #reference>
                <perms-button
                  perms="acl:operating_entity:delete"
                  :type="Types.danger"
                  :size="Sizes.small"
                  :plain="false"
                  link
                  :disabled="row.is_default"
                  :loading="Boolean(busyRowIds[row.id])"
                  text="删除"
                />
              </template>
            </el-popconfirm>
          </div>
        </template>
      </el-table-column>
    </el-table>

    <template #pagination>
      <Pagination
        v-model:page="query.page"
        v-model:size="query.size"
        :total="total"
        :disabled="loading"
        @change="getList"
      />
    </template>

    <el-dialog
      v-model="visible"
      :title="dialogTitle"
      width="740px"
      draggable
      :close-on-click-modal="false"
    >
      <Item
        v-if="visible"
        :entity="currentEntity"
        @success="handleSuccess"
        @cancel="visible = false"
      />
    </el-dialog>
  </ListPage>
</template>

<style scoped lang="scss">
.toolbar-tip {
  font-size: 13px;
  color: var(--zs-ink-muted);
}

.entity-name-cell {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  align-items: center;
}

.entity-name {
  font-weight: 600;
  color: var(--zs-brand);
}

.bank-cell {
  font-size: 12px;
  line-height: 1.45;
}

.bank-account {
  color: var(--zs-ink-muted);
}

.table-ops {
  display: flex;
  flex-wrap: wrap;
  gap: 4px 10px;
  align-items: center;
}
</style>
