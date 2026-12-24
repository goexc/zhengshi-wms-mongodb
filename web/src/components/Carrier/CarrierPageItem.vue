<script setup lang="ts">
// 带分页与远程搜索的承运商下拉菜单
defineOptions({
  name: "CarrierPageItem",
});
import { onBeforeUnmount, onMounted, ref } from "vue";
import { Carrier, CarriersRequest } from "@/api/carrier/types.ts";
import { reqCarriers } from "@/api/carrier";
import { ElMessage } from "element-plus";

withDefaults(
  defineProps<{
    form: Record<string, any>;
    size?: "large" | "default" | "small";
    placeholder?: string;
  }>(),
  {
    size: "default",
    placeholder: "请选择或输入承运商名称搜索",
  },
);
const emit = defineEmits<{ (e: "select", carrier: Carrier | undefined): void }>();

const initCarriersForm = (): CarriersRequest => ({
  page: 1,
  size: 10,
  name: "",
  code: "",
  manager: "",
  contact: "",
  email: "",
  level: 1,
});

const carriers = ref<Carrier[]>([]);
const carriersForm = ref<CarriersRequest>(initCarriersForm());
const carriersTotal = ref<number>(0);
const loading = ref(false);
let searchTimer: ReturnType<typeof setTimeout> | null = null;
let requestSeq = 0;

const getCarriers = async () => {
  const seq = ++requestSeq;
  loading.value = true;
  try {
    const res = await reqCarriers(carriersForm.value);
    if (seq !== requestSeq) return;
    if (res.code === 200) {
      carriers.value = res.data.list ?? [];
      carriersTotal.value = res.data.total ?? 0;
    } else {
      carriers.value = [];
      carriersTotal.value = 0;
      ElMessage.error(res.msg);
    }
  } finally {
    if (seq === requestSeq) loading.value = false;
  }
};

const handleRemoteSearch = (keyword: string) => {
  if (searchTimer) clearTimeout(searchTimer);
  searchTimer = setTimeout(() => {
    carriersForm.value.name = keyword.trim();
    carriersForm.value.page = 1;
    getCarriers();
  }, 250);
};

const handleChange = (id: string) => {
  emit("select", carriers.value.find((c) => c.id === id));
};

const handleClear = () => {
  emit("select", undefined);
  if (carriersForm.value.name !== "") {
    carriersForm.value.name = "";
    carriersForm.value.page = 1;
    getCarriers();
  }
};

onMounted(getCarriers);
onBeforeUnmount(() => {
  if (searchTimer) clearTimeout(searchTimer);
});
</script>

<template>
  <el-form-item label="承运商" prop="carrier_id">
    <el-select
      v-model="form.carrier_id"
      :size="size"
      :placeholder="placeholder"
      filterable
      remote
      reserve-keyword
      :remote-method="handleRemoteSearch"
      :loading="loading"
      autocomplete="off"
      clearable
      style="width: 100%"
      @change="handleChange"
      @clear="handleClear"
    >
      <el-pagination
        v-model:page-size="carriersForm.size"
        v-model:current-page="carriersForm.page"
        :total="carriersTotal"
        style="width: 100%"
        layout="prev, pager, next"
        @current-change="getCarriers"
      />
      <el-option
        v-for="(one, idx) in carriers"
        :key="one.id"
        :label="`${carriersForm.size * (carriersForm.page - 1) + idx + 1}. ${one.name}`"
        :value="one.id"
      />
    </el-select>
  </el-form-item>
</template>

<style scoped lang="scss"></style>
