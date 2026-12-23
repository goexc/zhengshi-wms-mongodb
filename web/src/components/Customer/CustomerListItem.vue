<script setup lang="ts">
//客户列表
import {onMounted, ref} from "vue";
import {Customer} from "@/api/customer/types.ts";
import {reqCustomerList} from "@/api/customer";
import {ElMessage} from "element-plus";
//不带带分页的客户下拉菜单
defineOptions({
  name: 'CustomerListItem'
})

defineProps(['form'])
const emit = defineEmits<{ (e: 'select', customer: Customer | undefined): void }>()

const customers = ref<Customer[]>([])

const handleChange = (id: string) => {
  emit('select', customers.value.find(c => c.id === id))
}

//查询客户列表
const getCustomers = async () => {
  const res = await reqCustomerList()
  if (res.code === 200) {
    customers.value = res.data.list
  } else {
    customers.value = []
    ElMessage.error(res.msg)
  }
}

onMounted(()=>{
  getCustomers()
})
</script>

<template>
  <el-form-item label="客户" prop="customer_id">
    <el-select filterable v-model.trim="form.customer_id" autocomplete="off" clearable @change="handleChange">
      <el-option v-for="(one,idx) in customers"
                 :label="`${idx+1}. ${one.name}`"
                 :value="one.id" :key="idx"/>
    </el-select>
  </el-form-item>
</template>

<style scoped lang="scss">

</style>