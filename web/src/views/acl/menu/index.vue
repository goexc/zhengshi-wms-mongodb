<script setup lang="ts">

import {reqMenuList} from "@/api/acl/menu";
import {Menu, MenuListResponse, MenuRemoveRequest} from "@/api/acl/menu/types";
import {nextTick, onMounted, reactive, ref} from "vue";
import {TimeFormat} from "@/utils/time.ts";
import {Sizes, Types} from "@/utils/enum.ts";
import * as ElementPlusIconsVue from '@element-plus/icons-vue'
import {reqAddOrUpdateMenu, reqRemoveMenu} from "@/api/acl/menu";
import {ElMessage, FormInstance} from "element-plus";
import {rules} from "./rules";
import {getNavigationTitle} from "@/utils/menu";

//表格展开属性
const expand = ref<boolean>(true)
const tableVisible = ref<boolean>(true)
//菜单展开
const switchExpand = (val: boolean) => {
  tableVisible.value = false
  expand.value = val

  nextTick(() => {
    tableVisible.value = true
  })
}

const menus = ref<Menu[]>([])
const getMenus = async () => {
  const res: MenuListResponse = await reqMenuList()
  if (res.code === 200) {
    menus.value = res.data
  }
}

onMounted(() => {
  getMenus()
  loadIcons()
})

const initMenuForm = () => {
  return <Menu>({
    id: '',
    parent_id: '',
    type: 1,
    sort_id: 0,
    path: '',
    name: '',
    component: '',
    meta: {
      title: '',
      icon: 'search',
      hidden: false,
      fixed: true,
      is_full: false,
      perms: '',
      transition: '',
    },
    remark: '',
  })
}

//dialog可见
const visible = ref<boolean>(false)
const title = ref<string>('')
const action = ref<string>('') //表单动作：addMenu，新增菜单； editMenu，修改菜单
const menuForm = reactive<Menu>(initMenuForm())

//图标列表
const iconList = ref<Array<string>>([])
const icon = ref<string>('search')
//表单校验
const formRef = ref<FormInstance>()

//图标列表
const loadIcons = () => {
  iconList.value = []
  for (const [key] of Object.entries(ElementPlusIconsVue)) {
    iconList.value.push(key)
  }
}

//选择图标
const selectIcon = (name: string) => {
  icon.value = name
  menuForm.meta.icon = name
}

//添加子菜单
const addMenu = (parent: Menu) => {
  title.value = '新增菜单'
  action.value = 'addMenu'
  visible.value = true
  Object.assign(menuForm, initMenuForm())
  menuForm.parent_id = parent.id
}

//修改菜单
const editMenu = (menu: Menu) => {
  title.value = '修改菜单'
  action.value = 'editMenu'
  visible.value = true
  Object.assign(menuForm, initMenuForm(), menu, {
    meta: {...initMenuForm().meta, ...menu.meta, title: getNavigationTitle(menu)},
  })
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

  const res = await reqAddOrUpdateMenu(menuForm)
  if (res.code === 200) {
    ElMessage.success(res.msg)
    handleClose()
    await getMenus()
  } else {
    ElMessage.error(res.msg)
  }
}

//删除菜单
const deleteMenu = async (id: string) => {
  const req = <MenuRemoveRequest>({id: id})
  const res = await reqRemoveMenu(req)
  if (res.code === 200) {
    ElMessage.success(res.msg)
    await getMenus()
  } else {
    ElMessage.error(res.msg)
  }
}

//关闭表单
const handleClose = () => {
  visible.value = false
  formRef.value?.clearValidate()
  Object.assign(menuForm, initMenuForm())
}

</script>

<script lang="ts">
//菜单类型
const menuText = (t: number) => {
  switch (t) {
    case 1:
      return '菜单'
    case 2:
      return '按钮'
    default:
      return '未知'
  }
}

//菜单样式
const menuType = (t: number) => {
  switch (t) {
    case 1:
      return ''
    case 2:
      return 'warning'
    default:
      return 'danger'
  }
}

//隐藏类型
const hiddenText = (t: boolean) => {
  let text = ''
  switch (t) {
    case true:
      text = '是'
      break
    case false:
      text = '否'
      break
  }
  return text
}

//隐藏样式
const hiddenType = (t: boolean) => {
  let text = ''
  switch (t) {
    case true:
      text = 'warning'
      break
    case false:
      text = ''
      break
  }
  return text
}

//固定类型
const fixedText = (t: boolean) => {
  let text = ''
  switch (t) {
    case true:
      text = '是'
      break
    case false:
      text = '否'
      break
  }
  return text
}

//固定样式
const fixedType = (t: boolean) => {
  let text = ''
  switch (t) {
    case true:
      text = ''
      break
    case false:
      text = 'warning'
      break
  }
  return text
}

//全屏类型
const screenText = (t: boolean) => {
  let text = ''
  switch (t) {
    case true:
      text = '是'
      break
    case false:
      text = '否'
      break
  }
  return text
}

//全屏样式
const screenType = (t: boolean) => {
  let text = ''
  switch (t) {
    case true:
      text = ''
      break
    case false:
      text = 'warning'
      break
  }
  return text
}

</script>

<template>
  <div v-auth="'privilege:menu:list'" class="acl-menu-page">
    <ListPage>
      <template #toolbar>
        <perms-button
          perms="privilege:menu:add"
          :type="Types.primary"
          :size="Sizes.default"
          text="新增菜单"
          @action="addMenu(initMenuForm())"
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
        :data="menus"
        row-key="id"
        :default-expand-all="expand"
        :tree-props="{ children: 'children', hasChildren: '!!children' }"
      >
        <template #empty>
          <el-empty description="暂无菜单配置" :image-size="68" />
        </template>
        <el-table-column prop="meta.title" label="显示标题" min-width="200" fixed>
          <template #default="{ row }">
            <span class="font-bold">{{ getNavigationTitle(row) }}</span>
          </template>
        </el-table-column>
        <el-table-column prop="name" label="路由 / 按钮名称" min-width="165" />
        <el-table-column label="图标" width="66" align="center">
          <template #default="{ row }">
            <el-icon v-if="row.meta.icon">
              <component :is="row.meta.icon" />
            </el-icon>
            <span v-else class="text-gray-500">—</span>
          </template>
        </el-table-column>
        <el-table-column label="排序" prop="sort_id" width="72" align="center">
          <template #default="{ row }">
            <span class="zs-num">{{ row.sort_id }}</span>
          </template>
        </el-table-column>
        <el-table-column label="路由" prop="path" min-width="180">
          <template #default="{ row }">
            <span class="zs-num">{{ row.path || "—" }}</span>
          </template>
        </el-table-column>
        <el-table-column label="组件路径" prop="component" min-width="190">
          <template #default="{ row }">
            <span class="zs-num">{{ row.component || "—" }}</span>
          </template>
        </el-table-column>
        <el-table-column label="权限标识" prop="meta.perms" min-width="190">
          <template #default="{ row }">
            <span class="zs-num">{{ row.meta?.perms || "—" }}</span>
          </template>
        </el-table-column>
        <el-table-column label="类型" prop="type" align="center" width="76">
          <template #default="{ row }">
            <el-tag size="small" :type="menuType(row.type) || 'primary'">{{ menuText(row.type) }}</el-tag>
          </template>
        </el-table-column>
        <el-table-column label="隐藏" prop="hidden" width="72" align="center">
          <template #default="{ row }">
            <el-tag size="small" :type="hiddenType(row.meta.hidden) || 'info'">{{ hiddenText(row.meta.hidden) }}</el-tag>
          </template>
        </el-table-column>
        <el-table-column label="固定" prop="fixed" width="72" align="center">
          <template #default="{ row }">
            <el-tag size="small" :type="fixedType(row.meta.fixed) || 'info'">{{ fixedText(row.meta.fixed) }}</el-tag>
          </template>
        </el-table-column>
        <el-table-column label="全屏" prop="is_full" width="72" align="center">
          <template #default="{ row }">
            <el-tag size="small" :type="screenType(row.meta.is_full) || 'info'">{{ screenText(row.meta.is_full) }}</el-tag>
          </template>
        </el-table-column>
        <el-table-column label="更新时间" prop="updated_at" width="165">
          <template #default="{ row }">
            <span class="zs-num">{{ TimeFormat(row.updated_at || row.created_at) }}</span>
          </template>
        </el-table-column>
        <el-table-column label="操作" width="195" fixed="right">
          <template #default="{ row }">
            <div class="ops-links">
              <perms-button
                v-if="row.type === 1"
                perms="privilege:menu:add"
                :type="Types.primary"
                :size="Sizes.small"
                link
                text="子项"
                @action="addMenu(row)"
              />
              <perms-button
                perms="privilege:menu:edit"
                :type="Types.warning"
                :size="Sizes.small"
                link
                @action="editMenu(row)"
              />
              <el-popconfirm
                :title="`确定删除菜单[${row.name}]吗?`"
                icon="InfoFilled"
                icon-color="#C62828"
                cancel-button-text="取消"
                confirm-button-text="确认删除"
                cancel-button-type="info"
                confirm-button-type="danger"
                width="280"
                @confirm="deleteMenu(row.id)"
              >
                <template #reference>
                  <perms-button
                    perms="privilege:menu:delete"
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
      width="820px"
      :close-on-click-modal="false"
      @close="handleClose"
    >
      <el-form ref="formRef" :model="menuForm" :rules="rules" label-width="100px">
        <el-row :gutter="20">
          <el-col :xs="24" :md="12">
            <el-form-item label="菜单类型" prop="type">
              <el-radio-group v-model.number="menuForm.type" :disabled="action === 'editMenu'">
                <el-radio :label="1">菜单</el-radio>
                <el-radio :label="2">按钮</el-radio>
              </el-radio-group>
            </el-form-item>
            <el-form-item :label="menuForm.type === 1 ? '路由名称' : '按钮名称'" prop="name">
              <el-input
                v-model.trim="menuForm.name"
                :placeholder="menuForm.type === 1 ? '例如：Finance（路由标识）' : '例如：新增客户'"
              />
            </el-form-item>
          </el-col>
          <el-col :xs="24" :md="12">
            <el-form-item v-if="menuForm.type === 1" label="显示标题" prop="meta.title">
              <el-input v-model.trim="menuForm.meta.title" maxlength="100" placeholder="例如：客户财务" />
            </el-form-item>
            <el-form-item label="菜单排序" prop="sort_id">
              <el-input v-model.number="menuForm.sort_id" />
            </el-form-item>
          </el-col>
        </el-row>
        <el-divider />
        <el-row :gutter="20">
          <el-col :xs="24" :md="12">
            <el-form-item label="菜单图标" prop="meta.icon">
              <el-popover
                ref="popover"
                placement="right"
                :width="680"
                popper-class="icon-popper"
                trigger="click"
              >
                <template #reference>
                  <el-button :icon="menuForm.meta.icon">
                    {{ menuForm.meta.icon || "选择图标" }}
                  </el-button>
                </template>
                <div class="icon-content">
                  <div class="icon-grid">
                    <button
                      v-for="(name, idx) in iconList"
                      :key="idx"
                      type="button"
                      class="icon-cell"
                      @click="selectIcon(name)"
                    >
                      <component :is="name" class="icon-glyph" />
                      <span class="icon-name">{{ name }}</span>
                    </button>
                  </div>
                </div>
              </el-popover>
            </el-form-item>
            <el-form-item label="菜单路径" prop="path">
              <el-input v-model.trim="menuForm.path" :disabled="menuForm.type !== 1" />
            </el-form-item>
            <el-form-item label="组件路径" prop="component">
              <el-input v-model.trim="menuForm.component" :disabled="menuForm.type !== 1" />
            </el-form-item>
            <el-form-item label="权限标识" prop="meta.perms">
              <el-input v-model.trim="menuForm.meta.perms" :disabled="menuForm.type === 1" />
            </el-form-item>
          </el-col>
          <el-col :xs="24" :md="12">
            <el-form-item label="是否固定" prop="meta.fixed">
              <el-radio-group v-model="menuForm.meta.fixed" :disabled="menuForm.type !== 1">
                <el-radio :label="false">不固定</el-radio>
                <el-radio :label="true">固定</el-radio>
              </el-radio-group>
            </el-form-item>
            <el-form-item label="是否隐藏" prop="meta.hidden">
              <el-radio-group v-model="menuForm.meta.hidden">
                <el-radio :label="false">显示</el-radio>
                <el-radio :label="true">隐藏</el-radio>
              </el-radio-group>
            </el-form-item>
            <el-form-item label="是否全屏" prop="meta.is_full">
              <el-radio-group v-model="menuForm.meta.is_full">
                <el-radio :label="true">是</el-radio>
                <el-radio :label="false">否</el-radio>
              </el-radio-group>
            </el-form-item>
          </el-col>
        </el-row>
        <el-form-item label="备注">
          <el-input v-model.trim="menuForm.remark" type="textarea" :rows="3" placeholder="请输入备注" />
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

.icon-content {
  width: 100%;
  max-height: 420px;
  overflow: auto;
}

.icon-grid {
  display: grid;
  grid-template-columns: repeat(5, minmax(0, 1fr));
  gap: 6px;
}

.icon-cell {
  display: flex;
  flex-direction: column;
  gap: 4px;
  align-items: center;
  padding: 8px 4px;
  color: var(--zs-ink-secondary);
  cursor: pointer;
  background-color: var(--zs-surface);
  border: 1px solid var(--zs-border);
  border-radius: var(--zs-radius-sm);
  transition: border-color 0.14s ease, color 0.14s ease;

  &:hover {
    color: var(--zs-brand);
    border-color: var(--zs-brand);
  }
}

.icon-glyph {
  width: 20px;
  height: 20px;
}

.icon-name {
  max-width: 100%;
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: 11px;
  white-space: nowrap;
}
</style>
