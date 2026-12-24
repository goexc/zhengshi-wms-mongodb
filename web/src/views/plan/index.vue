<script setup lang="ts">
import { onMounted, ref } from "vue";
import { ElMessage } from "element-plus";
import {
  reqChangePlanStatus,
  reqPlans,
  reqRemovePlan,
} from "@/api/plan";
import type { Plan, PlansRequest, PlanStatus } from "@/api/plan/types.ts";
import { PLAN_STATUS_OPTIONS, getPlanStatusTagType } from "@/enums/plan.ts";
import { Sizes, Types } from "@/utils/enum.ts";
import { DateFormat } from "@/utils/time.ts";
import Item from "./components/Item.vue";

const initQuery = (): PlansRequest => ({
  page: 1,
  size: 10,
  status: "",
});

const initPlan = (): Plan => ({
  id: "",
  type: "采购计划",
  status: "执行中",
  customer_id: "",
  customer_name: "",
  supplier_id: "",
  supplier_name: "",
  material_id: "",
  material_name: "",
  material_model: "",
  material_image: "",
  material_unit: "",
  material_quantity: 1,
  deadline: Math.floor(Date.now() / 1000),
});

const loading = ref(false);
const query = ref<PlansRequest>(initQuery());
const list = ref<Plan[]>([]);
const total = ref(0);

const visible = ref(false);
const dialogTitle = ref("");
const currentPlan = ref<Plan>(initPlan());

const getList = async () => {
  loading.value = true;
  try {
    const res = await reqPlans(query.value);
    if (res.code === 200) {
      list.value = res.data.list ?? [];
      total.value = res.data.total ?? 0;
    } else {
      list.value = [];
      total.value = 0;
      if (res.code !== 401) ElMessage.error(res.msg || "查询计划列表失败");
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
  currentPlan.value = initPlan();
  dialogTitle.value = "新增计划";
  visible.value = true;
};

const openEdit = (row: Plan) => {
  currentPlan.value = JSON.parse(JSON.stringify(row));
  dialogTitle.value = "编辑计划";
  visible.value = true;
};

const handleSaved = async () => {
  visible.value = false;
  await getList();
};

const changeStatus = async (row: Plan, target: PlanStatus) => {
  const res = await reqChangePlanStatus({ id: row.id, status: target });
  if (res.code === 200) {
    ElMessage.success(res.msg || "状态变更成功");
    await getList();
  } else {
    ElMessage.error(res.msg || "状态变更失败");
  }
};

const removeRow = async (id: string) => {
  const res = await reqRemovePlan(id);
  if (res.code === 200) {
    ElMessage.success(res.msg || "删除成功");
    await getList();
  } else {
    ElMessage.error(res.msg || "删除失败");
  }
};

onMounted(getList);
</script>

<template>
  <div class="plan-page">
    <ListPage>
      <template #filter>
        <el-form v-auth="'plan:list'" :model="query" inline @submit.prevent="search">
          <el-form-item label="计划状态">
            <el-select
              v-model="query.status"
              placeholder="全部状态"
              clearable
              style="width: 150px"
            >
              <el-option
                v-for="opt in PLAN_STATUS_OPTIONS"
                :key="opt.value"
                :label="opt.label"
                :value="opt.value"
              />
            </el-select>
          </el-form-item>
          <el-form-item>
            <perms-button
              perms="plan:list"
              :type="Types.primary"
              :size="Sizes.default"
              text="查询"
              @click="search"
            />
            <perms-button
              perms="plan:list"
              :type="Types.empty"
              :size="Sizes.default"
              icon="Refresh"
              text="重置"
              @click="reset"
            />
          </el-form-item>
        </el-form>
      </template>

      <template #toolbar>
        <perms-button
          perms="plan:add"
          :type="Types.primary"
          :size="Sizes.default"
          icon="CirclePlus"
          text="新增计划"
          @click="openAdd"
        />
      </template>

      <el-table v-loading="loading" :data="list" border stripe style="width: 100%">
        <template #empty>
          <el-empty description="暂无业务计划记录" :image-size="68" />
        </template>

        <el-table-column label="计划类型" width="110" align="center">
          <template #default="{ row }">
            <el-tag :type="row.type === '采购计划' ? 'primary' : 'info'" size="small" effect="light">
              {{ row.type }}
            </el-tag>
          </template>
        </el-table-column>

        <el-table-column label="状态" width="96" align="center">
          <template #default="{ row }">
            <el-tag :type="getPlanStatusTagType(row.status)" size="small">
              {{ row.status }}
            </el-tag>
          </template>
        </el-table-column>

        <el-table-column label="型号 / 物料名称" min-width="210" show-overflow-tooltip>
          <template #default="{ row }">
            <div class="plan-mat-cell">
              <span class="plan-model zs-num">{{ row.material_model || "—" }}</span>
              <span class="plan-name">{{ row.material_name || "—" }}</span>
            </div>
          </template>
        </el-table-column>

        <el-table-column label="计划数量" width="135" align="right">
          <template #default="{ row }">
            <b class="zs-num">{{ row.material_quantity }}</b>
            <span class="plan-unit">{{ row.material_unit }}</span>
          </template>
        </el-table-column>

        <el-table-column label="关联伙伴" min-width="180" show-overflow-tooltip>
          <template #default="{ row }">
            <span v-if="row.supplier_name">供应商：{{ row.supplier_name }}</span>
            <span v-else-if="row.customer_name">客户：{{ row.customer_name }}</span>
            <span v-else class="text-gray-500">—</span>
          </template>
        </el-table-column>

        <el-table-column label="截止日期" width="120" align="center">
          <template #default="{ row }">
            <span class="zs-num">{{ DateFormat(row.deadline) }}</span>
          </template>
        </el-table-column>

        <el-table-column label="操作" width="190" fixed="right">
          <template #default="{ row }">
            <div class="ops-links">
              <perms-button
                v-if="row.status !== '已完成'"
                perms="plan:edit"
                :type="Types.warning"
                :size="Sizes.small"
                link
                text="编辑"
                @click="openEdit(row)"
              />
              <perms-button
                v-if="row.status !== '已完成'"
                perms="plan:status"
                :type="Types.success"
                :size="Sizes.small"
                link
                text="标记完成"
                @click="changeStatus(row, '已完成')"
              />
              <perms-button
                v-else
                perms="plan:status"
                :type="Types.primary"
                :size="Sizes.small"
                link
                text="恢复执行"
                @click="changeStatus(row, '执行中')"
              />
              <el-popconfirm
                v-if="row.status !== '已完成'"
                title="确定删除该计划吗？"
                icon="InfoFilled"
                icon-color="#C62828"
                confirm-button-text="确认删除"
                cancel-button-text="取消"
                confirm-button-type="danger"
                @confirm="removeRow(row.id)"
              >
                <template #reference>
                  <perms-button
                    perms="plan:delete"
                    :type="Types.danger"
                    :size="Sizes.small"
                    link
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
          :page-sizes="[10, 20, 50]"
          :total="total"
          :disabled="loading"
          @change="getList"
        />
      </template>
    </ListPage>

    <el-dialog
      v-model="visible"
      :title="dialogTitle"
      width="620px"
      draggable
      :close-on-click-modal="false"
      destroy-on-close
    >
      <Item
        v-if="visible"
        :plan="currentPlan"
        @success="handleSaved"
        @cancel="visible = false"
      />
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.plan-mat-cell {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.plan-model {
  font-weight: 700;
  color: var(--zs-ink);
}

.plan-name {
  font-size: 12.5px;
  color: var(--zs-ink-secondary);
}

.plan-unit {
  margin-left: 4px;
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
