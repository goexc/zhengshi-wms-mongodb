<script setup lang="ts">
import { nextTick, onMounted, ref } from "vue";
import { ElMessage } from "element-plus";
import { Sizes, Types } from "@/utils/enum.ts";
import {
  reqMaterialCategoryList,
  reqRemoveMaterialCategory,
} from "@/api/material";
import {
  type MaterialCategory,
  type MaterialCategoryIdRequest,
  type MaterialCategorysResponse,
} from "@/api/material/types.ts";
import { TimeFormat } from "@/utils/time.ts";
import Item from "./components/Item.vue";

const expand = ref<boolean>(true);
const tableVisible = ref<boolean>(true);
const loading = ref<boolean>(false);

const switchExpand = (val: boolean) => {
  tableVisible.value = false;
  expand.value = val;

  nextTick(() => {
    tableVisible.value = true;
  });
};

const categorys = ref<MaterialCategory[]>([]);
const getMaterialCategorys = async () => {
  loading.value = true;
  try {
    const res: MaterialCategorysResponse = await reqMaterialCategoryList();
    if (res.code === 200) {
      categorys.value = res.data ?? [];
    } else {
      if (res.code !== 401) ElMessage.error(res.msg);
    }
  } finally {
    loading.value = false;
  }
};

const StatusType = (status: string): "success" | "danger" | "info" => {
  switch (status) {
    case "启用":
      return "success";
    case "停用":
      return "danger";
    default:
      return "info";
  }
};

onMounted(() => {
  void getMaterialCategorys();
});

const visible = ref<boolean>(false);
const title = ref<string>("");

const handleSuccess = () => {
  void getMaterialCategorys();
  visible.value = false;
};

const initMaterialCategory = () => {
  return <MaterialCategory>{
    id: "",
    parent_id: "",
    sort_id: 1,
    name: "",
    image: "",
    status: "",
    remark: "",
  };
};

const category = ref<MaterialCategory>(initMaterialCategory());

const add = (parent: MaterialCategory) => {
  category.value = initMaterialCategory();
  category.value.parent_id = parent.id;
  title.value = parent.id ? `新增子分类（${parent.name}）` : "添加物料分类";
  visible.value = true;
};

const edit = (item: MaterialCategory) => {
  category.value = item;
  title.value = `修改物料分类[${item.name}]`;
  visible.value = true;
};

const remove = async (id: string) => {
  const req = <MaterialCategoryIdRequest>{ id };
  const res = await reqRemoveMaterialCategory(req);
  if (res.code === 200) {
    ElMessage.success(res.msg);
    await getMaterialCategorys();
  } else {
    ElMessage.error(res.msg);
  }
};
</script>

<template>
  <div v-auth="'material:category:list'" class="material-category-page">
    <ListPage>
      <template #toolbar>
        <perms-button
          perms="material:category:add"
          :type="Types.primary"
          :size="Sizes.default"
          text="添加分类"
          @action="add(initMaterialCategory())"
        />
        <el-button plain icon="ArrowDown" @click="switchExpand(true)">展开全部</el-button>
        <el-button plain icon="ArrowUp" @click="switchExpand(false)">折叠全部</el-button>
      </template>

      <el-table
        v-if="tableVisible"
        v-loading="loading"
        stripe
        border
        :show-overflow-tooltip="true"
        tooltip-effect="dark"
        :data="categorys"
        row-key="id"
        :default-expand-all="expand"
        :tree-props="{ children: 'children', hasChildren: '!!children' }"
      >
        <template #empty>
          <el-empty description="暂无物料分类" :image-size="68" />
        </template>
        <el-table-column prop="name" label="分类名称" min-width="220" fixed>
          <template #default="{ row }">
            <span class="cat-name">{{ row.name }}</span>
          </template>
        </el-table-column>
        <el-table-column label="排序" prop="sort_id" width="80" align="center">
          <template #default="{ row }">
            <span class="zs-num">{{ row.sort_id }}</span>
          </template>
        </el-table-column>
        <el-table-column label="状态" prop="status" width="100" align="center">
          <template #default="{ row }">
            <el-tag :type="StatusType(row.status)" size="small">{{ row.status }}</el-tag>
          </template>
        </el-table-column>
        <el-table-column label="创建人" prop="creator_name" width="120" />
        <el-table-column label="备注" prop="remark" min-width="150">
          <template #default="{ row }">{{ row.remark || "—" }}</template>
        </el-table-column>
        <el-table-column label="创建时间" prop="created_at" width="170">
          <template #default="{ row }">
            <span class="zs-num">{{ TimeFormat(row.created_at) }}</span>
          </template>
        </el-table-column>
        <el-table-column label="修改时间" prop="updated_at" width="170">
          <template #default="{ row }">
            <span class="zs-num">{{ TimeFormat(row.updated_at) }}</span>
          </template>
        </el-table-column>
        <el-table-column label="操作" width="190" fixed="right">
          <template #default="{ row }">
            <div class="ops-links">
              <perms-button
                perms="material:category:add"
                :type="Types.primary"
                :size="Sizes.small"
                link
                text="子分类"
                @action="add(row)"
              />
              <perms-button
                perms="material:category:edit"
                :type="Types.warning"
                :size="Sizes.small"
                link
                @action="edit(row)"
              />
              <el-popconfirm
                :title="`确定删除物料分类[${row.name}]吗?`"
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
                    perms="material:category:delete"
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
    </ListPage>

    <el-dialog
      v-model="visible"
      :title="title"
      draggable
      destroy-on-close
      width="720px"
      :close-on-click-modal="false"
    >
      <Item
        v-if="visible"
        :category="category"
        @success="handleSuccess"
        @cancel="visible = false"
      />
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.cat-name {
  font-weight: 600;
  color: var(--zs-ink);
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
