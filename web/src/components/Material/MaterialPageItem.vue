<script setup lang="ts">
// 带分页与远程搜索的物料下拉菜单
defineOptions({
  name: "MaterialPageItem",
});
import { onBeforeUnmount, onMounted, ref } from "vue";
import { Material, MaterialsRequest } from "@/api/material/types.ts";
import { reqMaterials } from "@/api/material";
import { ElMessage } from "element-plus";

defineProps(["form"]);

const initMaterialsForm = (): MaterialsRequest => ({
  page: 1,
  size: 10,
  name: "",
  image: "",
  material: "",
  specification: "",
  model: "",
  surface_treatment: "",
  strength_grade: "",
});

const materials = ref<Material[]>([]);
const materialsForm = ref<MaterialsRequest>(initMaterialsForm());
const materialsTotal = ref<number>(0);
const loading = ref(false);
let searchTimer: ReturnType<typeof setTimeout> | null = null;
let requestSeq = 0;

const getMaterials = async () => {
  const seq = ++requestSeq;
  loading.value = true;
  try {
    const res = await reqMaterials(materialsForm.value);
    if (seq !== requestSeq) return;
    if (res.code === 200) {
      materials.value = res.data.list ?? [];
      materialsTotal.value = res.data.total ?? 0;
    } else {
      materials.value = [];
      materialsTotal.value = 0;
      ElMessage.error(res.msg);
    }
  } finally {
    if (seq === requestSeq) loading.value = false;
  }
};

const handleRemoteSearch = (keyword: string) => {
  if (searchTimer) clearTimeout(searchTimer);
  searchTimer = setTimeout(() => {
    materialsForm.value.name = keyword.trim();
    materialsForm.value.page = 1;
    getMaterials();
  }, 250);
};

const handleClear = () => {
  if (materialsForm.value.name !== "") {
    materialsForm.value.name = "";
    materialsForm.value.page = 1;
    getMaterials();
  }
};

onMounted(getMaterials);
onBeforeUnmount(() => {
  if (searchTimer) clearTimeout(searchTimer);
});
</script>

<template>
  <el-form-item label="物料列表" prop="material_id">
    <el-select
      v-model="form.material_id"
      filterable
      remote
      reserve-keyword
      :remote-method="handleRemoteSearch"
      :loading="loading"
      autocomplete="off"
      clearable
      @clear="handleClear"
    >
      <el-pagination
        v-model:page-size="materialsForm.size"
        v-model:current-page="materialsForm.page"
        :total="materialsTotal"
        style="width: 100%"
        layout="prev, pager, next"
        @current-change="getMaterials"
      />
      <el-option
        v-for="(one, idx) in materials"
        :key="one.id"
        :label="`${materialsForm.size * (materialsForm.page - 1) + idx + 1}. ${one.name}`"
        :value="one.id"
      />
    </el-select>
  </el-form-item>
</template>

<style scoped lang="scss"></style>
