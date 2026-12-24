<script setup lang="ts">
import {nextTick, ref, onMounted, reactive} from "vue";
import {Sizes, Types} from "@/utils/enum.ts";
import {TimeFormat} from "@/utils/time.ts";
import {Api, ApiListResponse} from "@/api/acl/api/types.ts";
import {reqApiList, reqDeleteApi} from "@/api/acl/api";
import {ElMessage, FormInstance} from "element-plus";
import {reqAddOrUpdateApi} from "@/api/acl/api";
import {rules} from "@/views/acl/api/rules.ts";
import {Methods} from "@/enums/http.ts";
import {sortTree} from "@/utils/sortTree.ts";

//表格展开属性
const expand = ref<boolean>(true)
const tableVisible = ref<boolean>(true)
//Api展开
const switchExpand = (val: boolean) => {
  tableVisible.value = false
  expand.value = val

  nextTick(() => {
    tableVisible.value = true
  })
}

const apis = ref<Api[]>([])
const getApis = async () => {
  const res: ApiListResponse = await reqApiList()
  if (res.code === 200) {
    apis.value = sortTree(res.data)
  }
}

onMounted(() => {
  getApis()
})

const initApiForm = () => {
  return <Api>({
    id: '',
    parent_id: '',
    type: 1,//类型：1.模块，2.API
    sort_id: 1,
    required: false,
    uri: '',
    name: '',
    method: Methods.EMPTY,
    remark: '',
  })
}

//dialog可见
const visible = ref<boolean>(false)
const title = ref<string>('')
const action = ref<string>('') //表单动作：addApi，新增子Api； editApi，修改Api
const apiForm = reactive<Api>(initApiForm())

//表单校验
const formRef = ref<FormInstance>()

//添加子Api
const addApi = (parent: Api) => {
  title.value = '新增Api'
  action.value = 'addApi'
  visible.value = true
  Object.assign(apiForm, initApiForm())
  apiForm.parent_id = parent.id
}

//修改Api
const editApi = (api: Api) => {
  title.value = '修改Api'
  action.value = 'editApi'
  visible.value = true
  Object.assign(apiForm, api)
}

//删除Api
const deleteApi = async (id: string) => {

  const res = await reqDeleteApi({id:id})
  if (res.code === 200) {
    ElMessage.success(res.msg)
    await getApis()
  } else {
    ElMessage.error(res.msg)
  }
}

//提交表单
const handleSubmit = async () => {
  //表单校验
  const valid = await formRef.value?.validate((isValid) => {
    if (!isValid) { return; }
    return
  })

  if (!valid) {
    return
  }
  console.log('表单校验:', valid)

  const res = await reqAddOrUpdateApi(apiForm)
  if (res.code === 200) {
    ElMessage.success(res.msg)
    handleClose()
    await getApis()
  } else {
    ElMessage.error(res.msg)
  }
}

//关闭表单
const handleClose = () => {
  visible.value = false
  Object.assign(apiForm, initApiForm())
  nextTick(() => {
    formRef.value?.clearValidate()
  })
}
</script>

<script lang="ts">

</script>

<template>
  <div class="acl-api-page">
    <ListPage>
      <template #toolbar>
        <perms-button
          perms="privilege:api:add"
          :type="Types.primary"
          :size="Sizes.default"
          text="新增模块"
          @action="addApi(initApiForm())"
        />
        <el-button plain icon="ArrowDown" @click="switchExpand(true)">展开全部</el-button>
        <el-button plain icon="ArrowUp" @click="switchExpand(false)">折叠全部</el-button>
      </template>

      <el-table
        v-if="tableVisible"
        stripe
        border
        :show-overflow-tooltip="true"
        tooltip-effect="dark"
        :data="apis"
        row-key="id"
        :default-expand-all="expand"
        :tree-props="{ children: 'children', hasChildren: '!!children' }"
      >
        <template #empty>
          <el-empty description="暂无接口配置" :image-size="68" />
        </template>
        <el-table-column prop="name" label="名称" min-width="210" fixed>
          <template #default="{ row }">
            <span class="font-bold">{{ row.name }}</span>
          </template>
        </el-table-column>
        <el-table-column label="类型" prop="type" width="84" align="center">
          <template #default="{ row }">
            <el-tag size="small" :type="row.type === 1 ? 'success' : 'warning'">
              {{ row.type === 1 ? "模块" : "API" }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="排序" prop="sort_id" width="72" align="center">
          <template #default="{ row }">
            <span class="zs-num">{{ row.sort_id }}</span>
          </template>
        </el-table-column>
        <el-table-column label="方法" prop="method" align="center" width="88">
          <template #default="{ row }">
            <el-tag v-if="row.method" size="small" type="info" effect="plain" class="zs-num">
              {{ row.method }}
            </el-tag>
            <span v-else class="text-gray-500">—</span>
          </template>
        </el-table-column>
        <el-table-column label="URI" prop="uri" min-width="220">
          <template #default="{ row }">
            <span class="zs-num">{{ row.uri || "—" }}</span>
          </template>
        </el-table-column>
        <el-table-column label="必选" prop="required" width="72" align="center">
          <template #default="{ row }">
            <el-tag size="small" :type="row.required ? 'primary' : 'info'" effect="plain">
              {{ row.required ? "是" : "否" }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="备注" prop="remark" min-width="140">
          <template #default="{ row }">{{ row.remark || "—" }}</template>
        </el-table-column>
        <el-table-column label="更新时间" prop="updated_at" width="165">
          <template #default="{ row }">
            <span class="zs-num">{{ TimeFormat(row.updated_at || row.created_at) }}</span>
          </template>
        </el-table-column>
        <el-table-column label="操作" width="190" fixed="right">
          <template #default="{ row }">
            <div class="ops-links">
              <perms-button
                v-if="row.type === 1"
                perms="privilege:api:add"
                :type="Types.primary"
                :size="Sizes.small"
                link
                text="子接口"
                @action="addApi(row)"
              />
              <perms-button
                perms="privilege:api:edit"
                :type="Types.warning"
                :size="Sizes.small"
                link
                @action="editApi(row)"
              />
              <el-popconfirm
                :title="`确定删除Api[${row.name}]吗?`"
                icon="InfoFilled"
                icon-color="#C62828"
                cancel-button-text="取消"
                confirm-button-text="确认删除"
                cancel-button-type="info"
                confirm-button-type="danger"
                width="280"
                @confirm="deleteApi(row.id)"
              >
                <template #reference>
                  <perms-button
                    perms="privilege:api:delete"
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
      width="760px"
      :close-on-click-modal="false"
      @close="handleClose"
    >
      <el-form ref="formRef" :model="apiForm" :rules="rules" label-width="96px">
        <el-row :gutter="20">
          <el-col :xs="24" :md="12">
            <el-form-item label="Api 类型" prop="type">
              <el-radio-group v-model.number="apiForm.type" :disabled="action === 'editApi'">
                <el-radio :label="1">模块</el-radio>
                <el-radio :label="2">API</el-radio>
              </el-radio-group>
            </el-form-item>
            <el-form-item label="必选" prop="required">
              <el-radio-group v-model="apiForm.required">
                <el-radio :label="true">是</el-radio>
                <el-radio :label="false">否</el-radio>
              </el-radio-group>
            </el-form-item>
          </el-col>
          <el-col :xs="24" :md="12">
            <el-form-item label="Api 名称" prop="name">
              <el-input v-model.trim="apiForm.name" placeholder="例如：权限管理" />
            </el-form-item>
            <el-form-item label="Api 排序" prop="sort_id">
              <el-input v-model.number="apiForm.sort_id" />
            </el-form-item>
          </el-col>
        </el-row>
        <el-divider v-if="apiForm.type !== 1" />
        <el-row v-if="apiForm.type !== 1" :gutter="20">
          <el-col :xs="24" :md="12">
            <el-form-item label="方法" prop="method">
              <el-select v-model="apiForm.method" filterable style="width: 100%">
                <el-option v-for="($item, $index) in Methods" :key="$index" :label="$item" :value="$item" />
              </el-select>
            </el-form-item>
          </el-col>
          <el-col :xs="24" :md="12">
            <el-form-item label="URI" prop="uri">
              <el-input v-model.trim="apiForm.uri" />
            </el-form-item>
          </el-col>
        </el-row>
        <el-form-item label="备注">
          <el-input v-model.trim="apiForm.remark" type="textarea" :rows="3" placeholder="请输入备注" />
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="handleClose">取消</el-button>
        <el-button type="primary" @click="handleSubmit">提交</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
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