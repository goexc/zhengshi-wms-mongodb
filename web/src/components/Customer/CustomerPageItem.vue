<script setup lang="ts">
// 带分页与远程搜索的客户下拉菜单
defineOptions({
  name: "CustomerPageItem",
});
import { computed, onBeforeUnmount, onMounted, ref } from "vue";
import { Customer, CustomersRequest } from "@/api/customer/types.ts";
import { reqCustomers } from "@/api/customer";
import { ElMessage } from "element-plus";

const props = withDefaults(
  defineProps<{
    form: { customer_id?: string };
    label?: string;
    placeholder?: string;
    width?: string;
  }>(),
  {
    label: "客户",
    placeholder: "请选择或输入客户名称",
    width: "",
  },
);
const emit = defineEmits<{
  (e: "change", customer: Customer | undefined): void;
}>();

const initCustomersForm = (): CustomersRequest => ({
  page: 1,
  size: 10,
  name: "",
  code: "",
  manager: "",
  contact: "",
  email: "",
  level: 0,
});

const customers = ref<Customer[]>([]);
const customersForm = ref<CustomersRequest>(initCustomersForm());
const customersTotal = ref<number>(0);
const loading = ref(false);
let searchTimer: ReturnType<typeof setTimeout> | null = null;
let requestSeq = 0;

const getCustomers = async () => {
  const seq = ++requestSeq;
  loading.value = true;
  try {
    const res = await reqCustomers(customersForm.value);
    if (seq !== requestSeq) return;
    if (res.code === 200) {
      customers.value = res.data.list ?? [];
      customersTotal.value = res.data.total ?? 0;
    } else {
      customers.value = [];
      customersTotal.value = 0;
      ElMessage.error(res.msg);
    }
  } finally {
    if (seq === requestSeq) loading.value = false;
  }
};

const handleRemoteSearch = (keyword: string) => {
  if (searchTimer) clearTimeout(searchTimer);
  searchTimer = setTimeout(() => {
    customersForm.value.name = keyword.trim();
    customersForm.value.page = 1;
    getCustomers();
  }, 250);
};

const handleClear = () => {
  if (customersForm.value.name !== "") {
    customersForm.value.name = "";
    customersForm.value.page = 1;
    getCustomers();
  }
};

const selectedCustomerName = computed(
  () => customers.value.find((one) => one.id === props.form.customer_id)?.name || "",
);

const handleChange = (id?: string) => {
  emit(
    "change",
    customers.value.find((one) => one.id === id),
  );
};

onMounted(getCustomers);
onBeforeUnmount(() => {
  if (searchTimer) clearTimeout(searchTimer);
});
</script>

<template>
  <el-form-item :label="label" prop="customer_id" class="customer-page-item">
    <el-select
      v-model="form.customer_id"
      :placeholder="placeholder"
      :title="selectedCustomerName || undefined"
      :style="width ? { width } : undefined"
      filterable
      remote
      reserve-keyword
      :remote-method="handleRemoteSearch"
      :loading="loading"
      autocomplete="off"
      clearable
      @change="handleChange"
      @clear="handleClear"
    >
      <el-pagination
        v-model:page-size="customersForm.size"
        v-model:current-page="customersForm.page"
        :total="customersTotal"
        style="width: 100%"
        layout="prev, pager, next"
        @current-change="getCustomers"
      />
      <el-option
        v-for="(one, idx) in customers"
        :key="one.id"
        :label="`${customersForm.size * (customersForm.page - 1) + idx + 1}. ${one.name}`"
        :value="one.id"
      />
    </el-select>
  </el-form-item>
</template>

<style scoped lang="scss"></style>
