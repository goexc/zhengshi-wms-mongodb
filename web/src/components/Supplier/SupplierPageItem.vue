<script setup lang="ts">
// 带分页与远程搜索的供应商下拉菜单
defineOptions({
  name: "SupplierPageItem",
});
import { computed, onBeforeUnmount, onMounted, ref } from "vue";
import { Supplier, SuppliersRequest } from "@/api/supplier/types.ts";
import { reqSuppliers } from "@/api/supplier";
import { ElMessage } from "element-plus";

const props = withDefaults(
  defineProps<{
    form: { supplier_id?: string };
    label?: string;
    placeholder?: string;
    width?: string;
  }>(),
  {
    label: "供应商",
    placeholder: "请选择或输入供应商名称",
    width: "",
  },
);
const emit = defineEmits<{
  (e: "change", supplier: Supplier | undefined): void;
}>();

const initSuppliersForm = (): SuppliersRequest => ({
  page: 1,
  size: 10,
  name: "",
  code: "",
  manager: "",
  contact: "",
  email: "",
  level: 0,
});

const suppliers = ref<Supplier[]>([]);
const suppliersForm = ref<SuppliersRequest>(initSuppliersForm());
const suppliersTotal = ref<number>(0);
const loading = ref(false);
let searchTimer: ReturnType<typeof setTimeout> | null = null;
let requestSeq = 0;

const getSuppliers = async () => {
  const seq = ++requestSeq;
  loading.value = true;
  try {
    const res = await reqSuppliers(suppliersForm.value);
    if (seq !== requestSeq) return;
    if (res.code === 200) {
      suppliers.value = res.data.list ?? [];
      suppliersTotal.value = res.data.total ?? 0;
    } else {
      suppliers.value = [];
      suppliersTotal.value = 0;
      ElMessage.error(res.msg);
    }
  } finally {
    if (seq === requestSeq) loading.value = false;
  }
};

const handleRemoteSearch = (keyword: string) => {
  if (searchTimer) clearTimeout(searchTimer);
  searchTimer = setTimeout(() => {
    suppliersForm.value.name = keyword.trim();
    suppliersForm.value.page = 1;
    getSuppliers();
  }, 250);
};

const handleClear = () => {
  if (suppliersForm.value.name !== "") {
    suppliersForm.value.name = "";
    suppliersForm.value.page = 1;
    getSuppliers();
  }
};

const selectedSupplierName = computed(
  () => suppliers.value.find((one) => one.id === props.form.supplier_id)?.name || "",
);

const handleChange = (id?: string) => {
  emit(
    "change",
    suppliers.value.find((one) => one.id === id),
  );
};

onMounted(getSuppliers);
onBeforeUnmount(() => {
  if (searchTimer) clearTimeout(searchTimer);
});
</script>

<template>
  <el-form-item :label="label" prop="supplier_id" class="supplier-page-item">
    <el-select
      v-model="form.supplier_id"
      :placeholder="placeholder"
      :title="selectedSupplierName || undefined"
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
        v-model:page-size="suppliersForm.size"
        v-model:current-page="suppliersForm.page"
        :total="suppliersTotal"
        style="width: 100%"
        layout="prev, pager, next"
        @current-change="getSuppliers"
      />
      <el-option
        v-for="(one, idx) in suppliers"
        :key="one.id"
        :label="`${suppliersForm.size * (suppliersForm.page - 1) + idx + 1}. ${one.name}`"
        :value="one.id"
      />
    </el-select>
  </el-form-item>
</template>

<style scoped lang="scss"></style>
