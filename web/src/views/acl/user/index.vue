<script setup lang="ts">
import {nextTick, onMounted, ref} from "vue";
import {reqUsers} from "@/api/acl/user";
import {userRules} from "./rules";
import {CascaderValue, ElMessage, FormInstance} from "element-plus";
import {reqAddOrUpdateUser} from "@/api/acl/user";
import {TimeFormat} from "@/utils/time";
import {reqRoleList} from "@/api/acl/role";
import {reqChangeUserRoles} from "@/api/acl/user";
import {baseResponse} from "@/api/types";
import {reqChangeUserStatus} from "@/api/acl/user";
import {
  User,
  UserRequest,
  UserRolesRequest,
  UsersRequest,
  UsersResponse,
  UserStatusRequest
} from "@/api/acl/user/types.ts";
import {Role, RoleListRequest} from "@/api/acl/role/types.ts";
import {Department, DepartmentListResponse} from "@/api/acl/department/types.ts";
import {reqDepartmentList} from "@/api/acl/department";

const page = ref<number>(1)
const size = ref<number>(10)
const total = ref<number>(0)
const users = ref<User[]>([])

const initUser = () => {
  return {
    id: '',
    name: '',
    password: '',
    sex: '',
    department_id: '',
    roles_id: [],
    mobile: '',
    email: '',
    status: '',
    remark: '',
    created_at: 0,
    updated_at: 0,
  }
}

//查询表单
const searchForm = ref<UserRequest>(initUser())

//添加、修改用户信息
const userForm = ref<UserRequest>(initUser())
const userRef = ref<FormInstance>()
const departmentPath = ref<string[]>([])

// 分配角色专用状态（与新增/编辑表单隔离，避免状态残留导致误覆盖他人账号）
const initRoleTarget = () => ({
  id: '',
  name: '',
  roles_id: [] as string[],
})
const roleTarget = ref(initRoleTarget())
const roleCheckAll = ref<boolean>(false)
const roleIndeterminate = ref<boolean>(false)

const findDepartmentPath = (nodes: Department[], targetId: string, trail: string[] = []): string[] => {
  if (!targetId) return []
  for (const node of nodes || []) {
    const nextTrail = [...trail, node.id]
    if (node.id === targetId) return nextTrail
    if (node.children && node.children.length > 0) {
      const found = findDepartmentPath(node.children, targetId, nextTrail)
      if (found.length > 0) return found
    }
  }
  return []
}

const syncUserRoleCheckState = () => {
  const checkedCount = userForm.value.roles_id?.length || 0
  const totalCount = roles.value.length
  checkAllRoles.value = totalCount > 0 && checkedCount === totalCount
  isIndeterminate.value = checkedCount > 0 && checkedCount < totalCount
}

const syncAssignRoleCheckState = () => {
  const checkedCount = roleTarget.value.roles_id?.length || 0
  const totalCount = roles.value.length
  roleCheckAll.value = totalCount > 0 && checkedCount === totalCount
  roleIndeterminate.value = checkedCount > 0 && checkedCount < totalCount
}

const getUsers = async () => {
  const req = <UsersRequest>({
    page: page.value,
    size: size.value,
    name: searchForm.value.name,
    mobile: searchForm.value.mobile
  })
  const res: UsersResponse = await reqUsers(req)
  if (res.code === 200) {
    total.value = res.data.total
    users.value = res.data.list
  } else if (res.code !== 401) {
    ElMessage.error(res.msg || '查询用户失败')
  }
}

const searchUsers = () => {
  page.value = 1
  getUsers()
}

//重置用户分页
const resetUsers = () => {
  page.value = 1
  size.value = 10
  searchForm.value.name = ''
  searchForm.value.mobile = ''
  getUsers()
}

onMounted(() => {
  getUsers()
  getDepartments()
})

const handleSizeChange = () => {
  getUsers()
}
const handleCurrentChange = () => {
  getUsers()
}

//抽屉
const visible = ref<boolean>(false)
const title = ref<string>('')

//添加用户
const addUser = () => {
  title.value = '添加用户'
  userForm.value = initUser()
  departmentPath.value = []
  checkAllRoles.value = false
  isIndeterminate.value = false
  visible.value = true
  nextTick(() => {
    userRef.value?.clearValidate()
  })
}
//修改用户信息
const editUser = (row: User) => {
  title.value = '修改用户'
  userForm.value = {
    ...initUser(),
    ...JSON.parse(JSON.stringify(row)),
    roles_id: Array.isArray(row.roles_id) ? [...row.roles_id] : [],
    password: '',
  }
  departmentPath.value = findDepartmentPath(departments.value, userForm.value.department_id)
  syncUserRoleCheckState()
  visible.value = true
  nextTick(() => {
    userRef.value?.clearValidate()
  })
}

//关闭抽屉回调函数
const close = () => {
  visible.value = false
  userForm.value = initUser()
  departmentPath.value = []
  checkAllRoles.value = false
  isIndeterminate.value = false
}

//提交
const confirm = async () => {
  //1.表单校验
  const valid = await userRef.value?.validate((valid, fields) => {
    if (!valid) {
      console.log('fields:', fields)
    }
    return
  })

  if (!valid) {
    return
  }

  const res = await reqAddOrUpdateUser(userForm.value)
  if (res.code === 200) {
    ElMessage({
      type: "success",
      message: "成功"
    })
    //清理表单
    close()
    //刷新分页
    await getUsers()
  } else {
    ElMessage({
      type: "error",
      message: res.msg
    })
  }
}

//部门树
const departments = ref<Department[]>([])
const props = ref({label: 'name', value: 'id', checkStrictly: true})

const changeDepartment = (value: CascaderValue) => {
  if (Array.isArray(value) && value.length > 0) {
    const ids = value.map(String)
    departmentPath.value = ids
    userForm.value.department_id = ids[ids.length - 1] || ''
  } else {
    departmentPath.value = []
    userForm.value.department_id = ''
  }
}

const getDepartments = async () => {
  const res: DepartmentListResponse = await reqDepartmentList()
  if (res.code === 200) {
    // departments.value = res.data?.sort((a, b) => a.sort_id - b.sort_id)
    departments.value = res.data
  }
}

//角色列表
const roles = ref<Role[]>([])

//查询角色列表
const getRoles = async () => {
  const req = <RoleListRequest>({name: ''})
  const res = await reqRoleList(req)
  if (res.code === 200) {
    roles.value = res.data.list
    syncUserRoleCheckState()
    syncAssignRoleCheckState()
  }
}

//半选样式
const isIndeterminate = ref<boolean>(false)
const rolesVisible = ref<boolean>(false)
const checkAllRoles = ref<boolean>(false)

const setRoles = (row: User) => {
  roleTarget.value = {
    id: row.id,
    name: row.name,
    roles_id: Array.isArray(row.roles_id) ? [...row.roles_id] : [],
  }
  syncAssignRoleCheckState()
  rolesVisible.value = true
}
const rolesClose = () => {
  rolesVisible.value = false
  roleTarget.value = initRoleTarget()
  roleCheckAll.value = false
  roleIndeterminate.value = false
}

//角色全选（新增/编辑抽屉）
const handleCheckAllChange = (val: boolean) => {
  userForm.value.roles_id = val ? roles.value.map((one) => one.id) : []
  isIndeterminate.value = false
}

//选择角色（新增/编辑抽屉）
const handleCheckedRolesChange = (val: string[]) => {
  const checkedCount = val.length
  checkAllRoles.value = roles.value.length > 0 && checkedCount === roles.value.length
  isIndeterminate.value = checkedCount > 0 && checkedCount < roles.value.length
}

//角色全选（分配角色抽屉）
const handleAssignCheckAllChange = (val: boolean) => {
  roleTarget.value.roles_id = val ? roles.value.map((one) => one.id) : []
  roleIndeterminate.value = false
}

//选择角色（分配角色抽屉）
const handleAssignCheckedRolesChange = (val: string[]) => {
  const checkedCount = val.length
  roleCheckAll.value = roles.value.length > 0 && checkedCount === roles.value.length
  roleIndeterminate.value = checkedCount > 0 && checkedCount < roles.value.length
}

//保存用户角色
const rolesConfirm = async () => {
  if (!roleTarget.value.roles_id || roleTarget.value.roles_id.length === 0) {
    ElMessage({
      type: "warning",
      message: '请选择至少 1 个角色'
    })
    return
  }
  const req = <UserRolesRequest>({id: roleTarget.value.id, roles_id: roleTarget.value.roles_id})
  const res: baseResponse = await reqChangeUserRoles(req)
  if (res.code === 200) {
    await getUsers()
    rolesClose()
    ElMessage({
      type: "success",
      message: res.msg
    })
  } else {
    ElMessage({
      type: "error",
      message: res.msg
    })
  }
}

//删除用户
const removeUser = async (row: User) => {
  const req = <UserStatusRequest>({id: [row.id], status: '删除'})
  const res = await reqChangeUserStatus(req)
  if (res.code === 200) {
    ElMessage({
      type: "success",
      message: res.msg
    })
    await getUsers()
  } else {
    ElMessage({
      type: "error",
      message: res.msg
    })
  }
}

//批量选择用户
const selectUsers = ref<string[]>([])
const handleSelectUser = (val: User[]) => {
  selectUsers.value = val.map(one => one.id)
}

//批量删除用户
const batchRemoveUser = async () => {
  if (selectUsers.value.length === 0) {
    ElMessage({
      type: "warning",
      message: "请选择要删除的用户"
    })
    return
  }

  const req = <UserStatusRequest>({id: selectUsers.value, status: '删除'})
  const res = await reqChangeUserStatus(req)
  if (res.code === 200) {
    ElMessage({
      type: "success",
      message: res.msg
    })
    await getUsers()
  } else {
    ElMessage({
      type: "error",
      message: res.msg
    })
  }
}

//用户状态样式
const statusType = (status: string) => {
  let t: string
  switch (status) {
    case '启用':
      t = 'success'
      break
    case '禁用':
      t = 'warning'
      break
    case '删除':
      t = 'danger'
      break
    default:
      t = ''
  }
  return t
}
</script>

<template>
  <div class="acl-user-page">
    <ListPage>
      <template #filter>
        <el-form inline @submit.prevent="searchUsers">
          <el-form-item label="用户名称">
            <el-input v-model.trim="searchForm.name" clearable placeholder="输入用户名称" style="width: 180px" />
          </el-form-item>
          <el-form-item label="手机号码">
            <el-input v-model.trim="searchForm.mobile" clearable placeholder="输入手机号码" style="width: 180px" />
          </el-form-item>
          <el-form-item>
            <el-button type="primary" icon="Search" native-type="submit">查询</el-button>
            <el-button icon="RefreshRight" @click="resetUsers">重置</el-button>
          </el-form-item>
        </el-form>
      </template>

      <template #toolbar>
        <el-button type="primary" icon="CirclePlus" @click="addUser">添加用户</el-button>
        <el-popconfirm
          title="确认批量删除这些用户吗？"
          confirm-button-type="danger"
          width="280"
          @confirm="batchRemoveUser"
        >
          <template #reference>
            <el-button type="danger" plain icon="Delete">批量删除</el-button>
          </template>
        </el-popconfirm>
      </template>

      <el-table
        stripe
        border
        :show-overflow-tooltip="true"
        tooltip-effect="dark"
        :data="users"
        @selection-change="handleSelectUser"
      >
        <template #empty>
          <el-empty description="暂无用户数据" :image-size="68" />
        </template>
        <el-table-column type="selection" align="center" width="48" fixed />
        <el-table-column type="index" label="#" align="center" width="56" fixed />
        <el-table-column label="用户名称" prop="name" min-width="120" fixed>
          <template #default="{ row }">
            <span class="font-bold">{{ row.name }}</span>
          </template>
        </el-table-column>
        <el-table-column label="手机号码" prop="mobile" width="135">
          <template #default="{ row }">
            <span class="zs-num">{{ row.mobile }}</span>
          </template>
        </el-table-column>
        <el-table-column label="Email" prop="email" min-width="180" />
        <el-table-column label="状态" prop="status" width="84" align="center">
          <template #default="{ row }">
            <el-tag size="small" :type="statusType(row.status) || 'info'">{{ row.status }}</el-tag>
          </template>
        </el-table-column>
        <el-table-column label="部门" prop="department_name" width="120" />
        <el-table-column label="用户角色" prop="roles" min-width="150">
          <template #default="{ row }">
            {{ (row as User).roles_name?.join("、") || "—" }}
          </template>
        </el-table-column>
        <el-table-column label="备注" prop="remark" min-width="120">
          <template #default="{ row }">{{ row.remark || "—" }}</template>
        </el-table-column>
        <el-table-column label="创建时间" prop="created_at" width="168">
          <template #default="{ row }">
            <span class="zs-num">{{ TimeFormat(row.created_at) }}</span>
          </template>
        </el-table-column>
        <el-table-column label="修改时间" prop="updated_at" width="168">
          <template #default="{ row }">
            <span class="zs-num">{{ TimeFormat(row.updated_at) }}</span>
          </template>
        </el-table-column>
        <el-table-column label="操作" width="195" fixed="right">
          <template #default="{ row }">
            <div v-if="row.status !== '删除'" class="ops-links">
              <el-button type="primary" link size="small" @click="setRoles(row)">分配角色</el-button>
              <el-button type="warning" link size="small" @click="editUser(row)">编辑</el-button>
              <el-popconfirm
                :title="`确认删除用户 [${row.name}] 吗？`"
                confirm-button-type="danger"
                width="280"
                @confirm="removeUser(row)"
              >
                <template #reference>
                  <el-button type="danger" link size="small">删除</el-button>
                </template>
              </el-popconfirm>
            </div>
          </template>
        </el-table-column>
      </el-table>

      <template #pagination>
        <Pagination
          v-model:page="page"
          v-model:size="size"
          :page-sizes="[10, 20, 30, 50]"
          :total="total"
          @size-change="handleSizeChange"
          @current-change="handleCurrentChange"
        />
      </template>
    </ListPage>

    <!-- 添加、修改用户信息 -->
    <el-drawer
      v-model="visible"
      direction="rtl"
      size="460px"
      :title="title"
      :before-close="close"
      @open="getRoles"
    >
      <template #default>
        <el-form ref="userRef" label-width="84px" :model="userForm" :rules="userRules">
          <el-form-item label="账号名称" prop="name">
            <el-input
              v-model.trim="userForm.name"
              minlength="2"
              maxlength="21"
              :show-word-limit="true"
              placeholder="请输入员工姓名"
            />
          </el-form-item>
          <el-form-item v-if="userForm.id.trim().length === 0" label="账号密码" prop="password">
            <el-input
              v-model.trim="userForm.password"
              :show-password="true"
              minlength="6"
              :show-word-limit="true"
              placeholder="请输入 6 ~ 16 位初始密码"
            />
          </el-form-item>
          <el-form-item label="手机号码" prop="mobile">
            <el-input v-model.trim="userForm.mobile" maxlength="11" placeholder="请输入 11 位手机号码" />
          </el-form-item>
          <el-form-item label="Email" prop="email">
            <el-input v-model.trim="userForm.email" placeholder="请输入电子邮箱（选填）" />
          </el-form-item>
          <el-form-item label="角色列表" prop="roles_id">
            <el-checkbox
              v-model="checkAllRoles"
              :indeterminate="isIndeterminate"
              @change="handleCheckAllChange"
            >
              全选
            </el-checkbox>
          </el-form-item>
          <el-form-item label="">
            <el-checkbox-group
              v-model="userForm.roles_id"
              class="role-grid"
              @change="handleCheckedRolesChange"
            >
              <el-checkbox
                v-for="(role, index) in roles"
                :key="index"
                :label="role.id"
                :disabled="role.status !== '启用'"
                class="role-item"
              >
                {{ role.name }}
              </el-checkbox>
            </el-checkbox-group>
          </el-form-item>
          <el-form-item label="性别" prop="sex">
            <el-select v-model="userForm.sex" filterable clearable placeholder="请选择性别" style="width: 100%">
              <el-option label="男" value="男" />
              <el-option label="女" value="女" />
            </el-select>
          </el-form-item>
          <el-form-item label="部门" prop="department_id">
            <el-cascader
              v-model="departmentPath"
              :options="departments"
              :props="props"
              clearable
              style="width: 100%"
              @change="changeDepartment"
            />
          </el-form-item>
          <el-form-item label="状态" prop="status">
            <el-select v-model="userForm.status" filterable clearable placeholder="请选择状态" style="width: 100%">
              <el-option label="启用" value="启用" />
              <el-option label="禁用" value="禁用" />
            </el-select>
          </el-form-item>
          <el-form-item label="备注" prop="remark">
            <el-input
              v-model.trim="userForm.remark"
              type="textarea"
              :rows="3"
              maxlength="125"
              :show-word-limit="true"
              placeholder="请填写备注"
            />
          </el-form-item>
        </el-form>
      </template>
      <template #footer>
        <div class="drawer-footer">
          <el-button @click="close">取消</el-button>
          <el-button type="primary" @click="confirm">保存</el-button>
        </div>
      </template>
    </el-drawer>

    <!-- 分配角色 -->
    <el-drawer
      v-model="rolesVisible"
      direction="rtl"
      size="440px"
      title="分配角色"
      :before-close="rolesClose"
      @open="getRoles"
    >
      <template #default>
        <el-form label-width="84px">
          <el-form-item label="用户账号">
            <el-input :model-value="roleTarget.name" disabled />
          </el-form-item>
          <el-form-item label="角色列表">
            <el-checkbox
              v-model="roleCheckAll"
              :indeterminate="roleIndeterminate"
              @change="handleAssignCheckAllChange"
            >
              全选
            </el-checkbox>
          </el-form-item>
          <el-form-item>
            <el-checkbox-group
              v-model="roleTarget.roles_id"
              class="role-grid"
              @change="handleAssignCheckedRolesChange"
            >
              <el-checkbox
                v-for="(role, index) in roles"
                :key="index"
                :label="role.id"
                :disabled="role.status !== '启用'"
                class="role-item"
              >
                {{ role.name }}
              </el-checkbox>
            </el-checkbox-group>
          </el-form-item>
        </el-form>
      </template>
      <template #footer>
        <div class="drawer-footer">
          <el-button @click="rolesClose">取消</el-button>
          <el-button type="primary" @click="rolesConfirm">保存</el-button>
        </div>
      </template>
    </el-drawer>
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

.role-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 6px 12px;
  width: 100%;
}

.role-item {
  margin-right: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.drawer-footer {
  display: flex;
  gap: 8px;
  justify-content: flex-end;
}
</style>
