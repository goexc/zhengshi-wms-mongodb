<script setup lang="ts">

import {onMounted, ref} from "vue";
import {useRouter} from 'vue-router';
import {useAuthStore} from '@/store/modules/auth';
import {ElMessage, ElMessageBox} from "element-plus";
import {Customer, CustomersRequest, CustomerStatusRequest} from "@/api/customer/types.ts";
import {reqChangeCustomerStatus, reqCustomers, reqRecountReceivableBalance} from "@/api/customer";
import {Sizes, Types} from "@/utils/enum.ts";
import {TimeFormat} from "@/utils/time.ts";
import Item from "./components/Item.vue";
import Status from "./components/Status.vue";
import Transaction from "@/views/business_partner/customer/components/Transaction.vue";

const router = useRouter();
const authStore = useAuthStore();
const canViewDocuments = (kind: 'acceptance' | 'invoice') => authStore.authButtonListGet.some(item => item.perms === `finance:${kind}:list`);
const openDocuments = (kind: 'acceptance' | 'invoice', item: Customer) => router.push({ path: `/finance/${kind}`, query: { customer_id: item.id, customer_name: item.name } });

const initCustomersForm = () => {
  return <CustomersRequest>{
    page: 1,
    size: 10,
    name: '',
    code: '',
    manager: '',
    contact: '',
    email: '',
    operating_entity_id: '',
  }
}

const statusType = (status: string) => {
  switch (status) {
    case '潜在':
      return ''
    case '活动':
      return 'success'
    case '停用':
      return 'danger'
    case '冻结':
      return 'info'
    case '黑名单':
      return 'danger'
    case '合同到期':
      return 'warning'
    default:
      return ''
  }
}

//图片域名
const oss_domain = ref<string>(import.meta.env.VITE_OSS_DOMAIN)

const loading = ref<boolean>(false)
const recounting = ref<boolean>(false)
const customersForm = ref<CustomersRequest>(initCustomersForm())
const customers = ref<Customer[]>([])
const total = ref<number>(0)

const getCustomers = async () => {
  loading.value = true
  try {
    const res = await reqCustomers(customersForm.value)
    if (res.code === 200) {
      customers.value = res.data.list
      total.value = res.data.total
    } else {
      customers.value = []
      total.value = 0
      if (res.code !== 401) ElMessage.error(res.msg || '查询客户失败')
    }
  } finally {
    loading.value = false
  }
}

const handleSearch = async () => {
  customersForm.value.page = 1
  await getCustomers()
}

const reset = async () => {
  customersForm.value = initCustomersForm()
  await getCustomers()
}

const handleSizeChange = () => {
  getCustomers()
}
const handleCurrentChange = () => {
  getCustomers()
}

const handleRecount = async () => {
  if (recounting.value) return
  try {
    await ElMessageBox.confirm(
      '全量重算将核对全部客户的出库应收与流水余额，耗时较长且开销较大，确认立即执行？',
      '重算应收确认',
      {
        type: 'warning',
        confirmButtonText: '确认重算',
        cancelButtonText: '取消',
      }
    )
  } catch {
    return
  }

  recounting.value = true
  try {
    const res = await reqRecountReceivableBalance()
    if (res.code === 200) {
      ElMessage.success(res.msg)
      await getCustomers()
    } else {
      ElMessage.error(res.msg)
    }
  } finally {
    recounting.value = false
  }
}

//删除客户
const remove = async (id: string) => {
  const req = <CustomerStatusRequest>{id: id, status: '删除'}
  const res = await reqChangeCustomerStatus(req)
  if (res.code === 200) {
    ElMessage.success(res.msg)
    await getCustomers()
  } else {
    ElMessage.error(res.msg)
  }
}

const title = ref<string>('')
const visible = ref<boolean>(false)
const action = ref<string>('')
const dialogWidth = ref<number>(800)

const initCustomer = () => {
  return <Customer>{
    id: '',
    type: '企业',
    name: '',
    code: '',
    image: '',
    legal_representative: '',
    unified_social_credit_identifier: '',
    address: '',
    manager: '',
    contact: '',
    status: '',
    remark: '',
    operating_entity_id: '',
    operating_entity_name: '',
    operating_entity_short_name: '',
    receivable_balance: 0,
    credit_balance: 0,
  }
}

const customer = ref<Customer>(initCustomer())

//添加客户
const add = async () => {
  action.value = 'add'
  dialogWidth.value = 800
  customer.value = initCustomer()
  title.value = '添加客户'
  visible.value = true
}

//修改客户
const edit = (item: Customer) => {
  action.value = 'edit'
  dialogWidth.value = 800
  customer.value = item
  title.value = `修改客户[${item.name}]`
  visible.value = true
}

//修改状态
const changeStatus = (item: Customer) => {
  action.value = 'status'
  dialogWidth.value = 800
  customer.value = item
  title.value = `修改客户[${item.name}]状态`
  visible.value = true
}

//表单提交成功
const handleSuccess = () => {
  getCustomers()
  visible.value = false
}

//查看客户交易流水
const handleTransaction = async (item: Customer) => {
  action.value = 'transaction'
  customer.value = item
  title.value = `客户[${item.name}]交易流水`
  dialogWidth.value = 1600
  visible.value = true
}

onMounted(() => {
  getCustomers()
})
</script>

<template>
  <div>
    <el-card
    v-auth="'business_partner:customer:list'"
    >
      <el-form
          @submit.prevent="handleSearch"
          inline
          :model="customersForm"
          label-width="80px"
          style="display: flex; flex-wrap: wrap;"
      >
        <el-form-item prop="name" label="名称">
          <el-input v-model.trim="customersForm.name" placeholder="请填写客户名称" clearable/>
        </el-form-item>
        <el-form-item prop="code" label="编号">
          <el-input v-model.trim="customersForm.code" placeholder="请填写客户编号" clearable/>
        </el-form-item>
        <el-form-item prop="manager" label="负责人">
          <el-input v-model.trim="customersForm.manager" placeholder="请填写负责人" clearable/>
        </el-form-item>
        <el-form-item prop="contact" label="联系方式">
          <el-input v-model.trim="customersForm.contact" placeholder="请填写联系方式" clearable/>
        </el-form-item>
        <el-form-item prop="email" label="Email">
          <el-input v-model.trim="customersForm.email" placeholder="请填写Email" clearable/>
        </el-form-item>
        <el-form-item prop="operating_entity_id" label="我方主体">
          <OperatingEntitySelect v-model="customersForm.operating_entity_id" status="all" placeholder="全部经营主体" width="200px" />
        </el-form-item>
        <el-form-item label=" ">
          <perms-button
              perms="business_partner:customer:list"
              :type="Types.primary"
              :size="Sizes.large"
              :plain="true"
              native-type="submit"
          />
          <perms-button
              perms="business_partner:customer:list"
              :type="Types.empty"
              :size="Sizes.large"
              :plain="true"
              icon="Refresh"
              text="重置"
              @click="reset"
          />
        </el-form-item>
      </el-form>
    </el-card>
    <!--  客户分页  -->
    <el-card
        class="data"
    >
      <el-button type="success" plain icon="CirclePlus" @click="add">添加客户</el-button>
      <el-button type="warning" plain icon="Refresh" :loading="recounting" @click="handleRecount">重算应收</el-button>
      <!--   分页   -->
      <el-pagination
          class="m-t-2"
          v-model:current-page="customersForm.page"
          v-model:page-size="customersForm.size"
          @size-change="handleSizeChange"
          @current-change="handleCurrentChange"
          :page-sizes="[10, 20, 30, 40]"
          background
          layout="total, sizes, prev, pager, next, ->,jumper"
          :pager-count="9"
          :disabled="loading"
          :hide-on-single-page="false"
          :total="total"
      ></el-pagination>
      <el-table
          class="table"
          border
          stripe
          :data="customers"
      >
        <el-table-column label="客户名称" prop="name" fixed width="250px">
          <template #default="{row}">
            <el-text type="primary" size="default" tag="b" truncated>{{ row.name }}</el-text>
          </template>
        </el-table-column>
        <el-table-column label="我方交易主体" width="170px">
          <template #default="{row}">
            <el-tooltip v-if="row.operating_entity_name || row.operating_entity_short_name" :content="row.operating_entity_name || row.operating_entity_short_name" placement="top">
              <el-tag type="info" effect="plain" size="small">
                {{ row.operating_entity_short_name || row.operating_entity_name }}
              </el-tag>
            </el-tooltip>
            <span v-else>-</span>
          </template>
        </el-table-column>
        <el-table-column label="客户类型" prop="type" width="120px"></el-table-column>
        <el-table-column label="客户图片" width="150px" align="center">
          <template #default="{row}">
            <el-image
                v-if="row.image && row.image.endsWith('.svg')"
                class="image"
                fit="contain"
                :src="`${oss_domain}${row.image}`"
                :preview-src-list="[`${oss_domain}${row.image}`]"
                hide-on-click-modal
                preview-teleported
            />
            <el-image
                v-else-if="row.image"
                class="image"
                fit="contain"
                :src="`${oss_domain}${row.image}_148x148`"
                :preview-src-list="[`${oss_domain}${row.image}`]"
                hide-on-click-modal
                preview-teleported
            />
          </template>
        </el-table-column>
        <el-table-column label="编号" prop="code" width="150px"/>
        <el-table-column label="应收账款" width="250px" align="center">
          <template #default="{row}">
<!--          <template>-->
            <el-text class="money" type="danger" size="default">{{ Number(row.receivable_balance ?? 0).toFixed(4) }}</el-text>
            <el-text v-if="Number(row.credit_balance ?? 0) > 0" class="money" type="success" size="default">{{ Number(row.credit_balance ?? 0).toFixed(4) }}</el-text>
            <el-row>
              <el-text class="money" type="primary" size="small">+应收</el-text>
              <el-text class="money" type="primary" size="small">-结款</el-text>
              <el-text v-if="row.credit_balance > 0" class="money" type="success" size="small">贷项</el-text>
              <el-text class="money" type="primary" size="small" @click="handleTransaction(row)">查看流水</el-text>
            </el-row>
            <el-row>
              <el-button v-if="canViewDocuments('acceptance')" link type="primary" size="small" @click="openDocuments('acceptance', row)">承兑记录</el-button>
              <el-button v-if="canViewDocuments('invoice')" link type="primary" size="small" @click="openDocuments('invoice', row)">开票记录</el-button>
            </el-row>
          </template>
        </el-table-column>
        <el-table-column label="客户状态" prop="status" width="120px" align="center">
          <template #default="{row}">
            <el-tag :type="statusType(row.status)" size="small">{{ row.status }}</el-tag>
          </template>
        </el-table-column>
        <el-table-column label="法定代表人" prop="legal_representative" width="150px"/>
        <el-table-column label="统一社会信用代码" prop="unified_social_credit_identifier" width="150px"/>
        <el-table-column label="负责人" prop="" width="190px">
          <template #default="{row}">
            {{ row.manager }} {{ row.contact }}
          </template>
        </el-table-column>
        <el-table-column label="Email" prop="email" min-width="150px"></el-table-column>
        <el-table-column label="地址" prop="address" min-width="120px"></el-table-column>
        <el-table-column label="备注" prop="remark"></el-table-column>
        <el-table-column label="创建人" prop="created_at" width="100px">
          <template #default="{row}">
            {{ row.create_by }}
          </template>
        </el-table-column>
        <el-table-column label="创建时间" prop="created_at" width="180px">
          <template #default="{row}">
            {{ TimeFormat(row.created_at) }}
          </template>
        </el-table-column>
        <el-table-column label="修改时间" prop="updated_at" width="180px">
          <template #default="{row}">
            {{ TimeFormat(row.updated_at) }}
          </template>
        </el-table-column>
        <el-table-column label="操作" fixed="right" width="300px">
          <template #default="{row}">
            <perms-button
                perms="business_partner:customer:status"
                :type="Types.primary"
                :size="Sizes.small"
                :plain="true"
                @click="changeStatus(row)"
            />
            <perms-button
                perms="business_partner:customer:edit"
                :type="Types.warning"
                :size="Sizes.small"
                :plain="true"
                @click="edit(row)"
            />
            <el-popconfirm
                :title="`确定删除客户[${row.name}]吗?`"
                icon="InfoFilled"
                icon-color="#F56C6C"
                cancel-button-text="取消"
                confirm-button-text="确认删除"
                cancel-button-type="info"
                confirm-button-type="danger"
                @confirm="remove(row.id)"
                width="300"
            >
              <template #reference>
                <perms-button
                    perms="business_partner:customer:delete"
                    :type="Types.danger"
                    :size="Sizes.small"
                    :plain="true"/>
              </template>
            </el-popconfirm>
          </template>
        </el-table-column>
      </el-table>
      <!--   分页   -->
      <el-pagination
          v-model:current-page="customersForm.page"
          v-model:page-size="customersForm.size"
          @size-change="handleSizeChange"
          @current-change="handleCurrentChange"
          :page-sizes="[10, 20, 30, 40]"
          background
          layout="total, sizes, prev, pager, next, ->,jumper"
          :pager-count="9"
          :disabled="loading"
          :hide-on-single-page="false"
          :total="total"
      ></el-pagination>
    </el-card>
    <el-dialog
        v-model.trim="visible"
        :title="title"
        draggable
        :width="dialogWidth"
        :close-on-click-modal="false"
    >
      <Item
          v-if="visible&&['add', 'edit'].includes(action)"
          :customer="customer"
          @success="handleSuccess"
          @cancel="visible=false"
      />
      <Status
          v-if="visible&&action === 'status'"
          :customer="customer"
          @success="handleSuccess"
          @cancel="visible=false"
      />
      <Transaction
          v-if="visible&&action === 'transaction'"
          :customer="customer"
          @success="getCustomers"
        />
    </el-dialog>

  </div>
</template>

<style scoped lang="scss">
.data {
  margin: 20px 0;
}

.table {
  margin: 20px 0;
}

//应收账款
.cell .money {
  cursor: pointer;
  padding: 5px 11px;
    margin-left: 12px;
}
</style>
