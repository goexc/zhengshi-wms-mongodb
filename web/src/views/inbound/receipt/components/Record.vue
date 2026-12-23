<script setup lang="ts">
// 历史分批入库记录只读追溯组件（用于兼容旧版多批次老单）
import { onMounted, ref } from "vue";
import NP from "number-precision";
import { reqInboundReceiptRecords } from "@/api/inbound";
import { ElMessage } from "element-plus";
import type { InboundReceipt, InboundReceivedRecord } from "@/api/inbound/types.ts";
import { DateFormat } from "@/utils/time.ts";

defineOptions({
  name: "Record",
});

const props = defineProps<{
  form: InboundReceipt;
  canViewPrice?: boolean;
}>();

const records = ref<InboundReceivedRecord[]>([]);
const loading = ref(false);

const getRecords = async () => {
  loading.value = true;
  try {
    const res = await reqInboundReceiptRecords({ inbound_receipt_id: props.form.id });
    if (res.code === 200) {
      records.value = res.data || [];
    } else {
      ElMessage.error(res.msg);
    }
  } finally {
    loading.value = false;
  }
};

onMounted(getRecords);
</script>

<template>
  <div v-loading="loading">
    <el-alert
      type="info"
      :closable="false"
      show-icon
      class="mb-3"
      title="以下为旧版分批收货流程留存的历史实收批次记录（只读追溯）。新版入库单已精简为单表一次到货一张单。"
    />
    <el-descriptions :column="3" border size="small" class="mb-4">
      <el-descriptions-item label="入库单号"><b>{{ form.code }}</b></el-descriptions-item>
      <el-descriptions-item label="入库状态">{{ form.status }}</el-descriptions-item>
      <el-descriptions-item label="入库类型">{{ form.type }}</el-descriptions-item>
      <el-descriptions-item v-if="form.supplier_name" label="供应商">{{ form.supplier_name }}</el-descriptions-item>
      <el-descriptions-item v-if="form.customer_name" label="客户">{{ form.customer_name }}</el-descriptions-item>
      <el-descriptions-item label="备注">{{ form.remark || "—" }}</el-descriptions-item>
    </el-descriptions>

    <el-empty v-if="!loading && records.length === 0" description="暂无历史分批收货记录" />

    <div v-for="(record, idx) in records" :key="record.code || idx" class="record">
      <div class="title">
        <h4>历史批次入库记录 ({{ idx + 1 }}) · {{ record.code }}</h4>
      </div>
      <el-descriptions :column="3" border size="small" class="mb-3">
        <el-descriptions-item label="批次入库日期">{{ DateFormat(record.receiving_date) }}</el-descriptions-item>
        <el-descriptions-item label="承运商">{{ record.carrier_name || "—" }}</el-descriptions-item>
        <el-descriptions-item label="操作人">{{ record.creator_name || "—" }}</el-descriptions-item>
        <el-descriptions-item v-if="canViewPrice" label="运费">￥{{ record.carrier_cost }}</el-descriptions-item>
        <el-descriptions-item v-if="canViewPrice" label="其他费用">￥{{ record.other_cost }}</el-descriptions-item>
        <el-descriptions-item v-if="canViewPrice" label="批次入库金额"><b>￥{{ record.total_amount }}</b></el-descriptions-item>
        <el-descriptions-item label="备注" :span="3">{{ record.remark || "—" }}</el-descriptions-item>
      </el-descriptions>
      <el-table border stripe size="small" :data="record.materials">
        <el-table-column label="序号" prop="index" width="70" align="center" />
        <el-table-column label="物料名称" prop="name" min-width="150" />
        <el-table-column label="物料型号" prop="model" min-width="120" />
        <el-table-column label="本批实收数量" prop="actual_quantity" width="120" align="center" />
        <el-table-column v-if="canViewPrice" label="单价" prop="price" width="110" align="right" />
        <el-table-column v-if="canViewPrice" label="金额" width="120" align="right">
          <template #default="{ row }">
            {{ NP.times(row.price, row.actual_quantity).toFixed(3) }}
          </template>
        </el-table-column>
        <el-table-column label="历史仓位" min-width="200" align="center">
          <template #default="{ row }">
            <span>
              {{ [row.warehouse_name, row.warehouse_zone_name, row.warehouse_rack_name, row.warehouse_bin_name].filter(Boolean).join(" / ") || "—" }}
            </span>
          </template>
        </el-table-column>
        <el-table-column label="入库状态" prop="status" width="100" align="center" />
      </el-table>
    </div>
  </div>
</template>

<style scoped lang="scss">
.title {
  margin-bottom: 10px;
}
.record {
  border: 1px dashed #409eff;
  border-radius: 6px;
  padding: 12px;
  margin-bottom: 14px;
}
</style>
