<script setup lang="ts">

import {computed, onMounted, ref} from "vue";
import {ElMessage} from "element-plus";
import {Carrier, CarriersRequest, CarrierStatusRequest} from "@/api/carrier/types.ts";
import {reqChangeCarrierStatus, reqCarriers} from "@/api/carrier";
import {Sizes, Types} from "@/utils/enum.ts";
import {TimeFormat} from "@/utils/time.ts";
import {useAuthStore} from "@/store/modules/auth.ts";
import Status from "./components/Status.vue";
import Item from "./components/Item.vue";
import PartnerTransaction from "../components/PartnerTransaction.vue";

const initCarriersForm = () => {
  return <CarriersRequest>{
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

const statusType = (status:string) => {
  switch (status) {
    case '待审核':
      return ''
    case '审核中':
      return 'info'
    case '审核不通过':
      return 'warning'
    case '审核通过':
      return 'success'
    case '活跃':
      return 'success'
    case '停用':
      return 'warning'
    case '暂停合作':
      return 'warning'
    case '终止合作':
      return 'danger'
    case '资质过期':
      return 'info'
    default:
      return ''
  }
}

//图片域名
const oss_domain = ref<string>(import.meta.env.VITE_OSS_DOMAIN)

const loading = ref<boolean>(false)
const carriersForm = ref<CarriersRequest>(initCarriersForm())
const carriers = ref<Carrier[]>([])
const total = ref<number>(0)

const getCarriers = async () => {
  loading.value = true
  try {
    const res = await reqCarriers(carriersForm.value)
    if (res.code === 200) {
      carriers.value = res.data.list
      total.value = res.data.total
    } else {
      carriers.value = []
      total.value = 0
      if (res.code !== 401) ElMessage.error(res.msg || '查询承运商失败')
    }
  } finally {
    loading.value = false
  }
}

const handleSearch = async () => {
  carriersForm.value.page = 1
  await getCarriers()
}

const reset = async () => {
  carriersForm.value = initCarriersForm()
  await getCarriers()
}

const handleSizeChange = () => {
  getCarriers()
}
const handleCurrentChange = () => {
  getCarriers()
}

//删除承运商
const remove = async (id: string) => {
  const req = <CarrierStatusRequest>{id: id, status: '删除'}
  const res = await reqChangeCarrierStatus(req)
  if (res.code === 200) {
    ElMessage.success(res.msg)
    await getCarriers()
  } else {
    ElMessage.error(res.msg)
  }
}

const authStore = useAuthStore()
const canManageTransaction = computed(() =>
  authStore.authButtonListGet.some(item => item.perms === 'business_partner:carrier:transaction')
)
const title = ref<string>('')
const visible = ref<boolean>(false)
const action = ref<string>('')
const dialogWidth = ref<number>(800)
const txPreset = ref<'increase' | 'payment' | ''>('')

const initCarrier = () => {
  return <Carrier>{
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
  }
}

const carrier = ref<Carrier>(initCarrier())

//添加承运商
const add = async () => {

  action.value = 'add'
  dialogWidth.value = 800
  carrier.value = initCarrier()
  title.value = '添加承运商'
  visible.value = true
}

//修改承运商
const edit = (item: Carrier) => {
  action.value = 'edit'
  dialogWidth.value = 800
  carrier.value = item
  title.value = `修改承运商[${item.name}]`
  visible.value = true
}

//修改状态
const changeStatus = (item: Carrier) => {
  action.value = 'status'
  dialogWidth.value = 800
  carrier.value = item
  title.value = `修改承运商[${item.name}]状态`
  visible.value = true
}

//承运商财务流水
const openTransactions = (item: Carrier, preset: 'increase' | 'payment' | '' = '') => {
  action.value = 'transaction'
  dialogWidth.value = 1120
  txPreset.value = preset
  carrier.value = item
  title.value = `承运商[${item.name}]财务流水`
  visible.value = true
}

//表单提交成功
const handleSuccess = () => {
  getCarriers()
  visible.value = false
}

onMounted(() => {
  getCarriers()
})
</script>

<template>
  <div>
    <el-card
        v-auth="'business_partner:carrier:list'"
    >
      <el-form
          @submit.prevent="handleSearch"
          inline
          :model="carriersForm"
          label-width="80px"
          style="display: flex; flex-wrap: wrap;"
      >
        <el-form-item prop="name" label="名称">
          <el-input v-model.trim="carriersForm.name" placeholder="请填写承运商名称" clearable/>
        </el-form-item>
        <el-form-item prop="code" label="编号">
          <el-input v-model.trim="carriersForm.code" placeholder="请填写承运商编号" clearable/>
        </el-form-item>
        <el-form-item prop="manager" label="负责人">
          <el-input v-model.trim="carriersForm.manager" placeholder="请填写负责人" clearable/>
        </el-form-item>
        <el-form-item prop="contact" label="联系方式">
          <el-input v-model.trim="carriersForm.contact" placeholder="请填写联系方式" clearable/>
        </el-form-item>
        <el-form-item prop="email" label="Email">
          <el-input v-model.trim="carriersForm.email" placeholder="请填写Email" clearable/>
        </el-form-item>
        <el-form-item prop="operating_entity_id" label="我方主体">
          <OperatingEntitySelect v-model="carriersForm.operating_entity_id" status="all" placeholder="全部经营主体" width="200px" />
        </el-form-item>
        <el-form-item label=" ">
          <perms-button
              perms="business_partner:carrier:list"
              :type="Types.primary"
              :size="Sizes.large"
              :plain="true"
              native-type="submit"
          />
          <perms-button
              perms="business_partner:carrier:list"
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
    <!--  承运商分页  -->
    <el-card
        class="data"
    >
      <perms-button
          perms="business_partner:carrier:add"
          :type="Types.primary"
          :size="Sizes.large"
          :plain="true"
          icon=""
          text="添加承运商"
          @click="add"
      />
      <el-table
          v-loading="loading"
          class="table"
          border
          stripe
          :data="carriers"
      >
        <el-table-column label="承运商名称" prop="name" fixed width="250px">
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
        <el-table-column label="承运商图片" width="150px" align="center">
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
        <el-table-column label="应付运费" width="240px" align="center">
          <template #default="{row}">
            <div>
              <el-text type="danger" tag="b">￥{{ Number(row.payable_balance ?? 0).toFixed(4) }}</el-text>
            </div>
            <div v-if="Number(row.prepaid_balance ?? 0) > 0">
              <el-text type="success" size="small">预付 ￥{{ Number(row.prepaid_balance ?? 0).toFixed(4) }}</el-text>
            </div>
            <div v-if="canManageTransaction" class="money-actions">
              <el-button link type="danger" size="small" @click="openTransactions(row, 'increase')">+应付</el-button>
              <el-button link type="success" size="small" @click="openTransactions(row, 'payment')">-结款</el-button>
              <el-button link type="primary" size="small" @click="openTransactions(row)">查看流水</el-button>
            </div>
          </template>
        </el-table-column>
        <el-table-column label="承运商状态" prop="status" width="120px" align="center">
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
        <el-table-column label="承运商类型" prop="type" width="120px"></el-table-column>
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
        <el-table-column label="操作" fixed="right" width="360px">
          <template #default="{row}">
            <perms-button
                perms="business_partner:carrier:transaction"
                :type="Types.success"
                :size="Sizes.small"
                :plain="true"
                text="财务流水"
                @click="openTransactions(row)"
            />
            <perms-button
                perms="business_partner:carrier:status"
                :type="Types.primary"
                :size="Sizes.small"
                :plain="true"
                @click="changeStatus(row)"
            />
            <perms-button
                perms="business_partner:carrier:edit"
                :type="Types.warning"
                :size="Sizes.small"
                :plain="true"
                @click="edit(row)"
            />
            <el-popconfirm
                :title="`确定删除承运商[${row.name}]吗?`"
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
                    perms="business_partner:carrier:delete"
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
          v-model:current-page="carriersForm.page"
          v-model:page-size="carriersForm.size"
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
        v-model="visible"
        :title="title"
        draggable
        :width="dialogWidth"
        :close-on-click-modal="false"
    >
      <Item
          v-if="visible&&['add', 'edit'].includes(action)"
          :carrier="carrier"
          @success="handleSuccess"
          @cancel="visible=false"
      />
      <Status
          v-if="visible&&action === 'status'"
          :carrier="carrier"
          @success="handleSuccess"
          @cancel="visible=false"
      />
      <PartnerTransaction
          v-if="visible&&action === 'transaction'"
          partner-kind="carrier"
          :partner-id="carrier.id"
          :partner-name="carrier.name"
          :initial-payable="carrier.payable_balance"
          :initial-prepaid="carrier.prepaid_balance"
          :initial-preset="txPreset"
          @changed="getCarriers"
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

//应付账款操作链接
.money-actions {
  display: flex;
  justify-content: center;
  gap: 6px;
  margin-top: 4px;
}
</style>
