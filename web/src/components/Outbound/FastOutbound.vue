<!-- 极速签收（过渡期手写纸单补录 · 适老化三步引导） -->
<script setup lang="ts">
import { computed, reactive, ref } from "vue";
import NP from "number-precision";
import { ElMessage, ElMessageBox, FormInstance, FormRules } from "element-plus";
import { CustomerOutbondReceiptTypes } from "@/enums/outbound.ts";
import { reqFastDepartureOutboundOrder } from "@/api/outbound";
import { FastOutboundRequest, OutboundOrderMaterial } from "@/api/outbound/types.ts";
import { Material, MaterialPrice, MaterialsRequest } from "@/api/material/types.ts";
import { reqMaterialLatestPrices, reqMaterialPrices, reqMaterials, reqRemoveMaterialPrice } from "@/api/material";
import type { Customer } from "@/api/customer/types.ts";
import MaterialCategoryListItem from "@/components/MaterialCategory/MaterialCategoryListItem.vue";
import CustomerListItem from "@/components/Customer/CustomerListItem.vue";
import {
  DateFormat,
  beijingMonthCode,
  beijingStartOfDayUnix,
} from "@/utils/time.ts";
import { nameEncrypt } from "@/utils/name_encrypt.ts";

defineOptions({
  name: "FastOutbound"
});

const emit = defineEmits(["success"]);

const nowSeconds = () => Math.floor(Date.now() / 1000);
const todayStartSeconds = () => beijingStartOfDayUnix();

const initFastForm = (): FastOutboundRequest => {
  const today = todayStartSeconds();
  return {
    code: `O-${beijingMonthCode()}-`,
    type: "销售出库",
    customer_id: "",
    departure_time: today,
    picking_time: today,
    packing_time: undefined,
    weighing_time: undefined,
    receipt_time: today,
    tax_mode: "tax_included",
    annex: [],
    remark: "",
    materials: []
  };
};

type MaterialQueryForm = MaterialsRequest & { category_id: string };

const initMaterialsForm = (): MaterialQueryForm => ({
  page: 1,
  size: 12,
  name: "",
  category_id: "",
  image: "",
  model: "",
  material: "",
  specification: "",
  surface_treatment: "",
  strength_grade: ""
});

const dialogVisible = ref(false);
const activeStep = ref(0); // 0: 选客户和单号, 1: 选货物, 2: 填数量和单价
const showMoreSettings = ref<string[]>([]);
const showMoreFilters = ref<string[]>([]);
const submitting = ref(false);
const formRef = ref<FormInstance>();
const fastForm = reactive<FastOutboundRequest>(initFastForm());
const selectedCustomerName = ref("");
const outboundMaterials = ref<OutboundOrderMaterial[]>([]);
const materialsForm = ref<MaterialQueryForm>(initMaterialsForm());
const materials = ref<Material[]>([]);
const materialsTotal = ref(0);
const materialsLoading = ref(false);
const materialsLoadedOnce = ref(false);
let materialsRequestSeq = 0;
let priceRequestSeq = 0;
const prices = ref<MaterialPrice[]>([]);
const ossDomain = ref<string>(import.meta.env.VITE_OSS_DOMAIN as string);

const rules = reactive<FormRules>({
  code: [{ required: true, message: "出库单号不能为空", trigger: "blur" }],
  type: [{ required: true, message: "请选择出库类型", trigger: "change" }],
  customer_id: [{ required: true, message: "请选择客户", trigger: "change" }],
  picking_time: [{ required: true, message: "请选择拣货日期", trigger: "change" }],
  departure_time: [{ required: true, message: "请选择出库日期", trigger: "change" }]
});

const selectedIds = computed(() => new Set(outboundMaterials.value.map(item => item.material_id)));

const totalAmount = () => {
  return outboundMaterials.value.reduce((total, current) => NP.plus(total, NP.times(Number(current.price || 0), Number(current.quantity || 0))), 0);
};

const taxableAmount = computed(() => {
  return outboundMaterials.value.reduce((total, current) => {
    const mode = current.tax_mode || fastForm.tax_mode || "tax_included";
    if (mode === "tax_excluded") return total;
    return NP.plus(total, NP.times(Number(current.price || 0), Number(current.quantity || 0)));
  }, 0);
});

const unpricedCount = computed(() => outboundMaterials.value.filter(item => Number(item.price || 0) <= 0).length);

const openDialog = () => {
  resetFastForm();
  dialogVisible.value = true;
};

const resetFastForm = () => {
  Object.assign(fastForm, initFastForm());
  selectedCustomerName.value = "";
  outboundMaterials.value = [];
  prices.value = [];
  activeStep.value = 0;
  showMoreSettings.value = [];
  showMoreFilters.value = [];
  materialsForm.value = initMaterialsForm();
  materialsLoadedOnce.value = false;
};

const handleCustomerSelect = (c: Customer | undefined) => {
  selectedCustomerName.value = c?.name || "";
  if (c) {
    fastForm.tax_mode = c.default_tax_mode || "tax_included";
    outboundMaterials.value.forEach(m => {
      m.tax_mode = fastForm.tax_mode;
    });
  }
};

// 默认用一个简洁的“出库/签收日期”联动拣货、出库、签收三个时间，减少老人重复选择
const handleSimpleDateChange = () => {
  if (!fastForm.departure_time) return;
  const d = Number(fastForm.departure_time);
  fastForm.picking_time = d;
  fastForm.receipt_time = d;
};

const handlePickingTimeChange = () => {
  if (!fastForm.picking_time) return;
  const pickingTime = Number(fastForm.picking_time);
  fastForm.departure_time = pickingTime;
  fastForm.receipt_time = pickingTime;
};

const resetMaterials = async () => {
  materialsForm.value = initMaterialsForm();
  await getMaterials();
};

const searchMaterials = async () => {
  materialsForm.value.page = 1;
  await getMaterials();
};

const getMaterials = async () => {
  const seq = ++materialsRequestSeq;
  materialsLoading.value = true;
  try {
    const res = await reqMaterials(materialsForm.value);
    if (seq !== materialsRequestSeq) return;
    if (res.code === 200) {
      materials.value = res.data.list;
      materialsTotal.value = res.data.total;
      materialsLoadedOnce.value = true;
    } else {
      materials.value = [];
      materialsTotal.value = 0;
      if (res.code !== 401) ElMessage.error(res.msg);
    }
  } finally {
    if (seq === materialsRequestSeq) {
      materialsLoading.value = false;
    }
  }
};

const resortMaterials = () => {
  outboundMaterials.value.forEach((item, idx) => {
    item.index = idx + 1;
  });
};

const toggleMaterial = (row: Material) => {
  if (selectedIds.value.has(row.id)) {
    popMaterial(row);
    return;
  }
  pushMaterial(row);
};

const pushMaterial = (row: Material) => {
  if (outboundMaterials.value.find(one => one.material_id === row.id)) return;

  outboundMaterials.value.push({
    index: outboundMaterials.value.length + 1,
    id: "",
    material_id: row.id,
    name: row.name,
    model: row.model,
    specification: row.specification,
    price: 0,
    tax_mode: fastForm.tax_mode || "tax_included",
    quantity: 1,
    unit: row.unit,
    weight: 0,
    returned_quantity: 0
  });
};

const popMaterial = (row: Material) => {
  outboundMaterials.value = outboundMaterials.value.filter(item => item.material_id !== row.id);
  resortMaterials();
};

const removeById = (materialId: string) => {
  outboundMaterials.value = outboundMaterials.value.filter(item => item.material_id !== materialId);
  resortMaterials();
};

const removeMaterial = (idx: number) => {
  outboundMaterials.value.splice(idx, 1);
  resortMaterials();
};

const getPrices = async (materialId: string) => {
  if (!fastForm.customer_id) {
    ElMessage.warning("请选择客户");
    return;
  }

  const seq = ++priceRequestSeq;
  prices.value = [];
  const res = await reqMaterialPrices(materialId, fastForm.customer_id);
  if (seq !== priceRequestSeq) return;
  if (res.code === 200) {
    prices.value = (res.data || []).sort((a: MaterialPrice, b: MaterialPrice) => a.since - b.since);
  } else if (res.code !== 401) {
    ElMessage.error(res.msg);
  }
};

const removeMaterialPrice = async (id: string, customerId: string, price: number) => {
  try {
    await ElMessageBox.confirm(`确认永久删除该物料历史单价 ${price}？`, "删除价格确认", {
      type: "warning",
      confirmButtonText: "确认删除",
      cancelButtonText: "取消",
    });
  } catch {
    return;
  }
  const res = await reqRemoveMaterialPrice(id, customerId, price);
  if (res.code === 200) {
    ElMessage.success(res.msg);
    await getPrices(id);
  } else {
    ElMessage.error(res.msg);
  }
};

const validateTimeChain = () => {
  const now = nowSeconds();
  const departureTime = Number(fastForm.departure_time);
  const pickingTime = Number(fastForm.picking_time || departureTime);
  const receiptTime = Number(fastForm.receipt_time || now);
  const chain = [
    { label: "拣货时间", value: pickingTime },
    ...(fastForm.packing_time ? [{ label: "打包时间", value: Number(fastForm.packing_time) }] : []),
    ...(fastForm.weighing_time ? [{ label: "称重时间", value: Number(fastForm.weighing_time) }] : []),
    { label: "出库时间", value: departureTime },
    { label: "签收时间", value: receiptTime }
  ];

  for (const one of chain) {
    if (one.value > now) {
      ElMessage.warning(`${one.label}不能超过当前时间`);
      return false;
    }
  }

  for (let i = 1; i < chain.length; i++) {
    if (chain[i].value < chain[i - 1].value) {
      ElMessage.warning(`${chain[i].label}不能早于${chain[i - 1].label}`);
      return false;
    }
  }
  return true;
};

const validateMaterials = () => {
  if (outboundMaterials.value.length === 0) {
    ElMessage.warning("请至少选择一种货物");
    return false;
  }

  for (let i = 0; i < outboundMaterials.value.length; i++) {
    const item = outboundMaterials.value[i];
    if (!item.material_id) {
      ElMessage.warning(`第 ${i + 1} 行货物为空`);
      return false;
    }
    if (Number(item.quantity) <= 0) {
      ElMessage.warning(`第 ${i + 1} 行数量必须大于0`);
      return false;
    }
    if (Number(item.price) < 0) {
      ElMessage.warning(`第 ${i + 1} 行单价不能小于0`);
      return false;
    }
  }
  return true;
};

const fillLatestPrices = async () => {
  if (!fastForm.customer_id) {
    ElMessage.warning("请先选择客户");
    return;
  }
  const ids = outboundMaterials.value.map(item => item.material_id).filter(Boolean);
  if (ids.length === 0) {
    ElMessage.warning("请先选择货物");
    return;
  }
  const res = await reqMaterialLatestPrices({ customer_id: fastForm.customer_id, material_ids: ids });
  if (res.code !== 200) {
    ElMessage.error(res.msg || "查询参考价失败");
    return;
  }
  const map = new Map((res.data || []).map(item => [item.material_id, item]));
  let filled = 0;
  outboundMaterials.value.forEach(row => {
    const info = map.get(row.material_id);
    if (info?.has_price && info.price > 0 && Number(row.price || 0) <= 0) {
      row.price = info.price;
      filled++;
    }
  });
  ElMessage.success(filled > 0 ? `已自动带入 ${filled} 种货物的参考单价` : "暂无可带入的参考单价");
};

const handleAnnexSelect = (url: string) => {
  if (!fastForm.annex) fastForm.annex = [];
  if (!fastForm.annex.includes(url)) fastForm.annex.push(url);
};

const handleAnnexRemove = (url: string) => {
  fastForm.annex = (fastForm.annex || []).filter(item => item !== url);
};

const ensureMaterialsLoaded = () => {
  if (!materialsLoadedOnce.value) {
    void getMaterials();
  }
};

const goStep = (target: number) => {
  if (target === activeStep.value) return;
  if (target >= 1) {
    if (!fastForm.customer_id) {
      ElMessage.warning("请先选择客户");
      return;
    }
    if (!fastForm.code.trim()) {
      ElMessage.warning("请先填写纸单上的出库单号");
      return;
    }
  }
  if (target === 2 && outboundMaterials.value.length === 0) {
    ElMessage.warning("请先选择至少一种货物");
    return;
  }
  if (target === 1) ensureMaterialsLoaded();
  activeStep.value = target;
};

const nextFromStep1 = async () => {
  const valid = await formRef.value?.validate().catch(() => false);
  if (!valid) return;
  if (!validateTimeChain()) return;
  ensureMaterialsLoaded();
  activeStep.value = 1;
};

const nextFromStep2 = () => {
  if (outboundMaterials.value.length === 0) {
    ElMessage.warning("请至少选择一种货物");
    return;
  }
  activeStep.value = 2;
};

const submit = async () => {
  if (submitting.value) return;
  if (!fastForm.customer_id || !fastForm.code.trim()) {
    activeStep.value = 0;
    ElMessage.warning("请先补全客户和出库单号");
    return;
  }
  if (!validateMaterials()) {
    activeStep.value = outboundMaterials.value.length === 0 ? 1 : 2;
    return;
  }
  if (!validateTimeChain()) {
    activeStep.value = 0;
    return;
  }
  if (!CustomerOutbondReceiptTypes.includes(fastForm.type)) {
    ElMessage.warning("极速签收只允许客户应收类出库");
    return;
  }

  const departureTime = Number(fastForm.departure_time);
  const payload: FastOutboundRequest = {
    ...fastForm,
    code: fastForm.code.trim(),
    departure_time: departureTime,
    picking_time: Number(fastForm.picking_time || departureTime),
    packing_time: fastForm.packing_time ? Number(fastForm.packing_time) : undefined,
    weighing_time: fastForm.weighing_time ? Number(fastForm.weighing_time) : undefined,
    receipt_time: fastForm.receipt_time ? Number(fastForm.receipt_time) : undefined,
    tax_mode: fastForm.tax_mode || "tax_included",
    annex: fastForm.annex || [],
    remark: (fastForm.remark || "").trim(),
    materials: outboundMaterials.value.map(item => ({
      material_id: item.material_id,
      price: Number(item.price || 0),
      quantity: Number(item.quantity),
      tax_mode: item.tax_mode || fastForm.tax_mode || "tax_included"
    }))
  };

  try {
    submitting.value = true;
    const res = await reqFastDepartureOutboundOrder(payload);
    if (res.code === 200) {
      ElMessage.success(res.msg || "极速签收成功");
      dialogVisible.value = false;
      emit("success");
    } else {
      ElMessage.error(res.msg || "极速签收失败");
    }
  } finally {
    submitting.value = false;
  }
};
</script>

<template>
  <el-button icon="Promotion" size="default" type="warning" plain @click="openDialog">极速签收</el-button>

  <el-dialog
      v-model="dialogVisible"
      title="极速签收（手写纸单补录）"
      fullscreen
      draggable
      destroy-on-close
      :close-on-click-modal="false"
  >
    <div class="elder-fast">
      <el-alert
          type="warning"
          :closable="false"
          show-icon
          class="top-warn"
          title="手写纸单补录专用（提交后直接已签收并记应收）。已通过【极速开单】打印的送货单，请去【待核价】审核，不要重复补录。"
      />

      <!-- 清晰的大号三步引导条 -->
      <div class="steps-shell">
        <el-steps :active="activeStep" finish-status="success" align-center class="elder-steps">
          <el-step title="第一步：客户和单号" description="填纸单抬头" @click="goStep(0)" />
          <el-step title="第二步：选货物" description="点卡片选货" @click="goStep(1)" />
          <el-step title="第三步：填数量和单价" description="核对并签收" @click="goStep(2)" />
        </el-steps>
      </div>

      <!-- ============ 第一步：客户和单号 ============ -->
      <div v-show="activeStep === 0" class="step-panel step-basic">
        <div class="step-heading">请填写纸质送货单抬头</div>
        <div class="step-subheading">只需选客户、核对单号和日期，其他选项一般不用改</div>

        <el-form
            ref="formRef"
            :model="fastForm"
            :rules="rules"
            label-position="top"
            size="large"
            class="basic-form"
        >
          <CustomerListItem
              :form="fastForm"
              size="large"
              placeholder="点击这里选择客户，或直接打字搜索"
              @select="handleCustomerSelect"
          />

          <div v-if="fastForm.customer_id" class="selected-customer-card">
            <span class="selected-customer-badge">✓ 已选客户</span>
            <span class="selected-customer-name">{{ selectedCustomerName || "已选中客户" }}</span>
            <el-tag size="large" :type="fastForm.tax_mode === 'tax_excluded' ? 'info' : 'primary'" class="tax-tag">
              {{ fastForm.tax_mode === 'tax_excluded' ? '默认未税（不开票）' : '默认含税（需开票）' }}
            </el-tag>
          </div>

          <el-row :gutter="20">
            <el-col :span="12">
              <el-form-item label="出库单号（照纸单填写）" prop="code">
                <el-input v-model.trim="fastForm.code" size="large" placeholder="例如 O-202612-001" clearable />
              </el-form-item>
            </el-col>
            <el-col :span="12">
              <el-form-item label="出库 / 签收日期" prop="departure_time">
                <el-date-picker
                    v-model.number="fastForm.departure_time"
                    type="date"
                    value-format="X"
                    placeholder="默认今天"
                    size="large"
                    style="width: 100%"
                    @change="handleSimpleDateChange"
                />
              </el-form-item>
            </el-col>
          </el-row>

          <el-form-item label="出库类型（默认销售出库）" prop="type">
            <el-radio-group v-model.trim="fastForm.type" size="large" class="elder-radio-group">
              <el-radio-button
                  v-for="(item, idx) in CustomerOutbondReceiptTypes"
                  :key="idx"
                  :label="item"
                  :value="item"
              />
            </el-radio-group>
          </el-form-item>

          <!-- 低频项默认折叠，减轻视觉负担 -->
          <el-collapse v-model="showMoreSettings" class="more-collapse">
            <el-collapse-item name="more" title="更多设置（含税/未税、详细时间、备注、回单照片，一般不用改）">
              <el-form-item label="表头计税方式（选客户后已自动带出）">
                <el-checkbox
                    :model-value="fastForm.tax_mode !== 'tax_excluded'"
                    @update:model-value="(val: any) => { fastForm.tax_mode = val ? 'tax_included' : 'tax_excluded'; outboundMaterials.forEach(m => { m.tax_mode = fastForm.tax_mode }) }"
                >
                  含税价（需开票，纳入开票池）
                </el-checkbox>
              </el-form-item>

              <el-row :gutter="16">
                <el-col :span="12">
                  <el-form-item label="拣货时间" prop="picking_time">
                    <el-date-picker
                        v-model.number="fastForm.picking_time"
                        type="date"
                        value-format="X"
                        placeholder="请选择拣货日期"
                        size="large"
                        style="width: 100%"
                        @change="handlePickingTimeChange"
                    />
                  </el-form-item>
                </el-col>
                <el-col :span="12">
                  <el-form-item label="签收时间" prop="receipt_time">
                    <el-date-picker
                        v-model.number="fastForm.receipt_time"
                        type="date"
                        value-format="X"
                        placeholder="默认与出库日期相同"
                        size="large"
                        style="width: 100%"
                    />
                  </el-form-item>
                </el-col>
                <el-col :span="12">
                  <el-form-item label="打包时间（可选）" prop="packing_time">
                    <el-date-picker
                        v-model.number="fastForm.packing_time"
                        type="date"
                        value-format="X"
                        placeholder="可选"
                        size="large"
                        style="width: 100%"
                    />
                  </el-form-item>
                </el-col>
                <el-col :span="12">
                  <el-form-item label="称重时间（可选）" prop="weighing_time">
                    <el-date-picker
                        v-model.number="fastForm.weighing_time"
                        type="date"
                        value-format="X"
                        placeholder="可选"
                        size="large"
                        style="width: 100%"
                    />
                  </el-form-item>
                </el-col>
              </el-row>

              <el-form-item label="备注（选填）">
                <el-input v-model.trim="fastForm.remark" size="large" placeholder="没有特殊说明可以不填" maxlength="500" />
              </el-form-item>

              <el-form-item label="纸质回单照片（选填，最多 10 张）">
                <ImageUpload
                    scope="outbound_receipt"
                    title="上传纸质回单"
                    :multiple="true"
                    :limit="10"
                    :urls="fastForm.annex || []"
                    @select="handleAnnexSelect"
                    @remove="handleAnnexRemove"
                />
              </el-form-item>
            </el-collapse-item>
          </el-collapse>
        </el-form>

        <div class="elder-footer">
          <el-button size="large" class="elder-btn" @click="dialogVisible = false">取消</el-button>
          <el-button
              type="primary"
              size="large"
              class="elder-btn elder-btn-primary"
              :disabled="!fastForm.customer_id"
              @click="nextFromStep1"
          >
            下一步：选货物 →
          </el-button>
        </div>
      </div>

      <!-- ============ 第二步：选货物（内置大卡片，不再套第二层弹窗） ============ -->
      <div v-show="activeStep === 1" class="step-panel">
        <div class="step-context-bar">
          <div class="context-left">
            <span class="context-customer">客户：<strong>{{ selectedCustomerName || "已选客户" }}</strong></span>
            <el-tag size="large" type="info">单号：{{ fastForm.code }}</el-tag>
            <el-tag size="large" type="success" effect="dark" class="context-count">
              已选 {{ outboundMaterials.length }} 种货物
            </el-tag>
          </div>
          <el-button size="large" @click="activeStep = 0">改抬头</el-button>
        </div>

        <!-- 简洁大号搜索栏 -->
        <el-form class="picker-search" @submit.prevent="searchMaterials">
          <div class="search-main-row">
            <el-input v-model.trim="materialsForm.model" size="large" clearable placeholder="按型号搜索（常用）" class="search-field" />
            <el-input v-model.trim="materialsForm.name" size="large" clearable placeholder="按名称搜索" class="search-field" />
            <el-input v-model.trim="materialsForm.specification" size="large" clearable placeholder="按规格搜索" class="search-field" />
            <el-button type="primary" size="large" native-type="submit" icon="Search" class="search-btn">搜索</el-button>
            <el-button size="large" icon="RefreshRight" @click="resetMaterials">重置</el-button>
          </div>
          <el-collapse v-model="showMoreFilters" class="more-filter-collapse">
            <el-collapse-item name="filters" title="更多筛选条件（分类、材质、表面处理、强度等级）">
              <div class="search-extra-row">
                <MaterialCategoryListItem :form="materialsForm" />
                <el-input v-model.trim="materialsForm.material" size="default" clearable placeholder="材质" style="width: 180px" />
                <el-input v-model.trim="materialsForm.surface_treatment" size="default" clearable placeholder="表面处理" style="width: 180px" />
                <el-input v-model.trim="materialsForm.strength_grade" size="default" clearable placeholder="强度等级" style="width: 180px" />
              </div>
            </el-collapse-item>
          </el-collapse>
        </el-form>

        <!-- 已选货物快捷标签 -->
        <div v-if="outboundMaterials.length > 0" class="selected-chips-bar">
          <span class="chips-label">已选：</span>
          <el-tag
              v-for="item in outboundMaterials"
              :key="item.material_id"
              closable
              size="large"
              type="success"
              class="selected-chip"
              @close="removeById(item.material_id)"
          >
            {{ item.model || item.name }}
          </el-tag>
        </div>

        <!-- 大卡片网格选货区 -->
        <div v-loading="materialsLoading" class="card-grid-wrap">
          <el-empty v-if="materials.length === 0" description="没有找到匹配的货物，请换个关键词搜索" :image-size="72" />
          <div v-else class="material-card-grid">
            <button
                v-for="row in materials"
                :key="row.id"
                type="button"
                class="material-card"
                :class="{ 'is-selected': selectedIds.has(row.id) }"
                @click="toggleMaterial(row)"
            >
              <div class="card-inner">
                <el-image
                    v-if="row.image"
                    class="card-thumb"
                    fit="contain"
                    :src="row.image.endsWith('.svg') ? `${ossDomain}${row.image}` : `${ossDomain}${row.image}_148x148`"
                    @click.stop
                />
                <div class="card-info">
                  <div class="material-card-top">
                    <span class="material-model">{{ row.model || row.name }}</span>
                    <span v-if="selectedIds.has(row.id)" class="material-badge">✓ 已选</span>
                    <span v-else class="material-badge-idle">点我选择</span>
                  </div>
                  <div class="material-name">{{ row.name }}</div>
                  <div class="material-meta">
                    <span v-if="row.specification">规格：{{ row.specification }} ｜ </span>
                    单位：{{ row.unit }}
                  </div>
                </div>
              </div>
            </button>
          </div>
        </div>

        <div class="pager-wrap">
          <el-pagination
              v-model:current-page="materialsForm.page"
              v-model:page-size="materialsForm.size"
              @size-change="getMaterials"
              @current-change="getMaterials"
              :page-sizes="[12, 24, 36]"
              background
              layout="total, prev, pager, next"
              :disabled="materialsLoading"
              :total="materialsTotal"
          />
        </div>

        <div class="elder-footer">
          <el-button size="large" class="elder-btn" @click="activeStep = 0">← 上一步：改抬头</el-button>
          <el-button
              type="primary"
              size="large"
              class="elder-btn elder-btn-primary"
              :disabled="outboundMaterials.length === 0"
              @click="nextFromStep2"
          >
            下一步：填数量和单价（已选 {{ outboundMaterials.length }} 种）→
          </el-button>
        </div>
      </div>

      <!-- ============ 第三步：填数量和单价并签收 ============ -->
      <div v-show="activeStep === 2" class="step-panel">
        <div class="confirm-summary-card">
          <div class="summary-main">
            <div class="summary-line">
              <span class="summary-customer">{{ selectedCustomerName || "已选客户" }}</span>
              <el-tag size="large" type="info">{{ fastForm.code }}</el-tag>
              <el-tag size="large" type="primary">{{ fastForm.type }}</el-tag>
              <el-tag size="large" type="info">{{ DateFormat(fastForm.departure_time) }}</el-tag>
              <el-tag v-if="unpricedCount > 0" size="large" type="warning">还有 {{ unpricedCount }} 种未填单价</el-tag>
            </div>
            <div class="summary-sub">
              点“− / +”或直接输入数字修改数量和单价，核对总金额无误后点击「确认极速签收」。
              <span v-if="fastForm.remark" class="summary-remark">备注：{{ fastForm.remark }}</span>
            </div>
            <div class="summary-quick-links">
              <el-button link type="primary" size="large" @click="activeStep = 0">修改抬头/日期/照片</el-button>
              <el-button link type="primary" size="large" @click="goStep(1)">继续加货/减货</el-button>
            </div>
          </div>
          <div class="summary-amount-box">
            <div class="amount-label">总金额</div>
            <div class="amount-value">¥ {{ totalAmount().toFixed(2) }}</div>
            <div class="amount-sub">入开票池：¥ {{ taxableAmount.toFixed(2) }}</div>
          </div>
        </div>

        <div class="step3-toolbar">
          <el-button
              icon="MagicStick"
              size="large"
              type="success"
              plain
              @click="fillLatestPrices"
          >
            一键带入客户参考价
          </el-button>
          <span class="toolbar-hint">提示：把鼠标放到单价输入框上，可查看该客户历史成交价</span>
        </div>

        <el-table border stripe :data="outboundMaterials" max-height="420" class="elder-table">
          <template #empty>
            <el-empty description="还没有选择货物，请点击“上一步”挑选" :image-size="72" />
          </template>
          <el-table-column label="序号" prop="index" width="72" align="center" />
          <el-table-column label="货物（型号 / 名称 / 规格）" min-width="230">
            <template #default="{ row }">
              <div class="table-model">{{ row.model || row.name }}</div>
              <div class="table-sub">
                {{ row.name }}
                <span v-if="row.specification"> · {{ row.specification }}</span>
              </div>
            </template>
          </el-table-column>
          <el-table-column label="数量" width="250" align="center">
            <template #default="{ row }">
              <div class="qty-cell">
                <el-input-number
                    v-model.trim="row.quantity"
                    :precision="3"
                    :min="0.001"
                    :step="1"
                    size="large"
                    class="qty-input"
                />
                <span class="unit-text">{{ row.unit }}</span>
              </div>
            </template>
          </el-table-column>
          <el-table-column label="出库单价" width="230" align="center">
            <template #default="{ row }">
              <el-popover
                  placement="top"
                  :title="`[${row.name}] 历史价格：`"
                  :width="320"
                  trigger="hover"
                  @beforeEnter="getPrices(row.material_id)"
              >
                <template #reference>
                  <el-input-number
                      v-model.trim="row.price"
                      :controls="false"
                      :precision="3"
                      :step="10"
                      :min="0"
                      size="large"
                      class="price-input"
                  />
                </template>
                <template v-if="prices?.length > 0">
                  <el-tag
                      v-for="(one, idx) in prices"
                      :key="idx"
                      class="m-x-1 price-tag"
                      size="large"
                      closable
                      @click="row.price = one.price"
                      @close="removeMaterialPrice(row.material_id, fastForm.customer_id, one.price)"
                  >
                    {{ one.price }} ({{ nameEncrypt(one.customer_name) }}) [{{ DateFormat(one.since) }}]
                  </el-tag>
                </template>
                <el-text v-else size="small">暂无历史价格</el-text>
              </el-popover>
            </template>
          </el-table-column>
          <el-table-column label="含税开票" width="110" align="center">
            <template #default="{ row }">
              <el-checkbox
                  size="large"
                  :model-value="(row.tax_mode || fastForm.tax_mode) !== 'tax_excluded'"
                  @update:model-value="(val: any) => { row.tax_mode = val ? 'tax_included' : 'tax_excluded' }"
              >含税</el-checkbox>
            </template>
          </el-table-column>
          <el-table-column label="金额" width="140" align="right">
            <template #default="{ row }">
              <span class="row-amount">¥ {{ NP.times(Number(row.price || 0), Number(row.quantity || 0)).toFixed(2) }}</span>
            </template>
          </el-table-column>
          <el-table-column label="操作" width="96" align="center">
            <template #default="{ $index }">
              <el-button type="danger" plain size="default" @click="removeMaterial($index)">删除</el-button>
            </template>
          </el-table-column>
        </el-table>

        <div class="elder-footer">
          <el-button size="large" class="elder-btn" @click="goStep(1)">← 上一步：改货物</el-button>
          <el-button size="large" class="elder-btn" @click="dialogVisible = false">取消</el-button>
          <el-button
              icon="Select"
              type="primary"
              size="large"
              class="elder-btn elder-btn-primary"
              :loading="submitting"
              @click="submit"
          >
            确认极速签收
          </el-button>
        </div>
      </div>
    </div>
  </el-dialog>
</template>

<style scoped lang="scss">
.elder-fast {
  font-size: 16px;
  color: #1f2937;
}

.top-warn {
  margin-bottom: 12px;
  :deep(.el-alert__title) {
    font-size: 15px;
    font-weight: 600;
  }
}

.steps-shell {
  padding: 12px 16px 8px;
  margin-bottom: 18px;
  background: #f5f7fa;
  border-radius: 10px;
}

.elder-steps {
  :deep(.el-step) {
    cursor: pointer;
  }
  :deep(.el-step__title) {
    font-size: 17px;
    font-weight: 700;
  }
  :deep(.el-step__description) {
    font-size: 14px;
  }
}

.step-panel {
  min-height: 440px;
  display: flex;
  flex-direction: column;
}

/* 第一步 */
.step-basic {
  max-width: 780px;
  margin: 0 auto;
  width: 100%;
  padding-top: 6px;
}

.step-heading {
  font-size: 24px;
  font-weight: 700;
  color: #111827;
  text-align: center;
  margin-bottom: 6px;
}

.step-subheading {
  font-size: 15px;
  color: #6b7280;
  text-align: center;
  margin-bottom: 20px;
}

.basic-form {
  :deep(.el-form-item__label) {
    font-size: 16px;
    font-weight: 600;
    color: #374151;
  }
  :deep(.el-input__inner) {
    font-size: 17px;
  }
}

.selected-customer-card {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 12px;
  padding: 14px 18px;
  margin-bottom: 18px;
  border-radius: 10px;
  background: #f0f9eb;
  border: 2px solid #67c23a;
}

.selected-customer-badge {
  font-size: 14px;
  font-weight: 700;
  color: #fff;
  background: #67c23a;
  padding: 4px 10px;
  border-radius: 6px;
}

.selected-customer-name {
  font-size: 20px;
  font-weight: 700;
  color: #1f2937;
}

.tax-tag {
  margin-left: auto;
  font-size: 14px;
  font-weight: 600;
}

.elder-radio-group {
  :deep(.el-radio-button__inner) {
    font-size: 16px;
    padding: 12px 24px;
  }
}

.more-collapse {
  margin-top: 10px;
  border-radius: 8px;
  overflow: hidden;

  :deep(.el-collapse-item__header) {
    font-size: 15px;
    font-weight: 600;
    color: #4b5563;
    padding-left: 12px;
    background: #f9fafb;
  }
  :deep(.el-collapse-item__content) {
    padding: 16px 12px 6px;
  }
}

/* 第二步 */
.step-context-bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 12px 16px;
  margin-bottom: 12px;
  background: #ecf5ff;
  border: 1px solid #b3d8ff;
  border-radius: 10px;
}

.context-left {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.context-customer {
  font-size: 18px;
}

.context-count {
  font-size: 15px;
  font-weight: 700;
}

.picker-search {
  margin-bottom: 12px;
}

.search-main-row {
  display: flex;
  gap: 10px;
  flex-wrap: wrap;
  align-items: center;
}

.search-field {
  flex: 1;
  min-width: 200px;
}

.search-btn {
  min-width: 100px;
}

.more-filter-collapse {
  margin-top: 8px;

  :deep(.el-collapse-item__header) {
    font-size: 14px;
    color: #4b5563;
    background: #f9fafb;
    padding-left: 10px;
  }
  :deep(.el-collapse-item__content) {
    padding: 10px 10px 4px;
  }
}

.search-extra-row {
  display: flex;
  gap: 12px;
  flex-wrap: wrap;
  align-items: center;
}

.selected-chips-bar {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px;
  padding: 10px 12px;
  margin-bottom: 12px;
  background: #f0f9eb;
  border-radius: 8px;
  border: 1px solid #c2e7b0;
}

.chips-label {
  font-size: 15px;
  font-weight: 700;
  color: #3f6212;
}

.selected-chip {
  font-size: 15px;
}

.card-grid-wrap {
  max-height: 410px;
  overflow-y: auto;
  padding: 4px 2px;
}

.material-card-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(300px, 1fr));
  gap: 12px;
}

.material-card {
  text-align: left;
  background: #fff;
  border: 2px solid #dcdfe6;
  border-radius: 10px;
  padding: 12px 14px;
  cursor: pointer;
  transition: border-color 0.15s, background-color 0.15s;

  &:hover {
    border-color: #409eff;
    background: #f5f9ff;
  }

  &.is-selected {
    border-color: #67c23a;
    background: #f0f9eb;
  }
}

.card-inner {
  display: flex;
  gap: 12px;
  align-items: center;
}

.card-thumb {
  width: 68px;
  height: 68px;
  flex-shrink: 0;
  border-radius: 6px;
  background: #f9fafb;
}

.card-info {
  flex: 1;
  min-width: 0;
}

.material-card-top {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  margin-bottom: 4px;
}

.material-model {
  font-size: 17px;
  font-weight: 700;
  color: #111827;
  word-break: break-all;
}

.material-badge {
  font-size: 13px;
  font-weight: 700;
  color: #fff;
  background: #67c23a;
  padding: 2px 8px;
  border-radius: 999px;
  flex-shrink: 0;
}

.material-badge-idle {
  font-size: 13px;
  color: #6b7280;
  background: #f3f4f6;
  padding: 2px 8px;
  border-radius: 999px;
  flex-shrink: 0;
}

.material-name {
  font-size: 15px;
  color: #374151;
  margin-bottom: 4px;
}

.material-meta {
  font-size: 13px;
  color: #6b7280;
}

.pager-wrap {
  margin-top: 12px;
  display: flex;
  justify-content: center;
}

/* 第三步 */
.confirm-summary-card {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 18px;
  padding: 14px 18px;
  margin-bottom: 12px;
  background: #f5f9ff;
  border: 1px solid #b3d8ff;
  border-radius: 10px;
}

.summary-main {
  flex: 1;
}

.summary-line {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 10px;
  margin-bottom: 6px;
}

.summary-customer {
  font-size: 20px;
  font-weight: 700;
  color: #111827;
}

.summary-sub {
  font-size: 14px;
  color: #4b5563;
}

.summary-remark {
  margin-left: 10px;
  color: #b45309;
  font-weight: 600;
}

.summary-quick-links {
  margin-top: 4px;
  display: flex;
  gap: 12px;
}

.summary-amount-box {
  text-align: right;
  flex-shrink: 0;
  padding: 8px 16px;
  background: #fff;
  border-radius: 8px;
  border: 1px solid #dbeafe;
}

.amount-label {
  font-size: 13px;
  color: #6b7280;
}

.amount-value {
  font-size: 26px;
  font-weight: 800;
  color: #dc2626;
  line-height: 1.25;
}

.amount-sub {
  font-size: 13px;
  color: #2563eb;
}

.step3-toolbar {
  display: flex;
  align-items: center;
  gap: 14px;
  flex-wrap: wrap;
  margin-bottom: 12px;
}

.toolbar-hint {
  font-size: 14px;
  color: #6b7280;
}

.elder-table {
  font-size: 16px;

  :deep(.el-table__cell) {
    padding: 12px 8px;
  }
}

.table-model {
  font-size: 17px;
  font-weight: 700;
  color: #111827;
}

.table-sub {
  font-size: 14px;
  color: #4b5563;
  margin-top: 2px;
}

.qty-cell {
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 8px;
}

.qty-input {
  width: 170px;

  :deep(.el-input__inner) {
    font-size: 18px;
    font-weight: 700;
  }
}

.price-input {
  width: 160px;

  :deep(.el-input__inner) {
    font-size: 18px;
    font-weight: 700;
  }
}

.unit-text {
  font-size: 16px;
  font-weight: 700;
  color: #374151;
}

.row-amount {
  font-size: 17px;
  font-weight: 700;
  color: #111827;
}

.price-tag {
  cursor: pointer;
  margin: 2px;
}

/* 底部大号按钮栏 */
.elder-footer {
  margin-top: auto;
  padding-top: 20px;
  display: flex;
  justify-content: flex-end;
  gap: 14px;
  flex-wrap: wrap;
}

.elder-btn {
  font-size: 16px;
  font-weight: 600;
  min-height: 46px;
  padding: 12px 24px;
}

.elder-btn-primary {
  min-width: 210px;
}
</style>
