<script setup lang="ts">
import { computed, ref } from "vue";
import dayjs from "dayjs";
import { ElMessage } from "element-plus";
import NP from "number-precision";
import { reqInboundSummary } from "@/api/inbound";
import type {
  InboundSummaryRecord,
  InboundSummaryRequest,
} from "@/api/inbound/types.ts";
import { useAuthStore } from "@/store/modules/auth.ts";
import SupplierPageItem from "@/components/Supplier/SupplierPageItem.vue";
import CustomerPageItem from "@/components/Customer/CustomerPageItem.vue";
import {
  DateFormat,
  beijingEndOfDayUnix,
  beijingSubtractMonthsStartUnix,
} from "@/utils/time.ts";

defineOptions({ name: "InboundReportView" });

const authStore = useAuthStore();
const permSet = computed(() => new Set((authStore.authButtonListGet || []).map((b) => b.perms)));
const canViewPrice = computed(
  () =>
    permSet.value.has("inbound:price:view") ||
    permSet.value.has("inbound:receipt:finance_approve") ||
    permSet.value.has("inbound:receipt:revise") ||
    permSet.value.has("inbound:receipt:fast"),
);

type ViewMode = "material" | "order";
const viewMode = ref<ViewMode>("material");
const loading = ref(false);
const hasSearched = ref(false);

const form = ref<InboundSummaryRequest>({
  side: "supplier",
  supplier_id: "",
  customer_id: "",
  type: "",
  start_date: beijingSubtractMonthsStartUnix(1),
  end_date: beijingEndOfDayUnix(),
});

const dateRange = ref<[string, string]>([
  String(form.value.start_date),
  String(form.value.end_date),
]);

const list = ref<InboundSummaryRecord[]>([]);

const handleSideChange = () => {
  form.value.supplier_id = "";
  form.value.customer_id = "";
  form.value.type = form.value.side === "customer" ? "退货入库" : "";
  list.value = [];
  hasSearched.value = false;
};

const search = async () => {
  if (!dateRange.value || !dateRange.value[0] || !dateRange.value[1]) {
    ElMessage.warning("请选择起止日期");
    return;
  }
  form.value.start_date = Number(dateRange.value[0]);
  form.value.end_date = Number(dateRange.value[1]);

  loading.value = true;
  try {
    const res = await reqInboundSummary({
      side: form.value.side,
      supplier_id: form.value.side === "supplier" ? form.value.supplier_id : undefined,
      customer_id: form.value.side === "customer" ? form.value.customer_id : undefined,
      type: form.value.type || undefined,
      start_date: form.value.start_date,
      end_date: form.value.end_date,
    });
    if (res.code === 200) {
      list.value = res.data || [];
      hasSearched.value = true;
    } else {
      list.value = [];
      ElMessage.error(res.msg || "查询入库汇总失败");
    }
  } finally {
    loading.value = false;
  }
};

const lineAmount = (r: InboundSummaryRecord) =>
  NP.times(Number(r.quantity || 0), Number(r.price || 0));

interface MaterialSummaryRow {
  key: string;
  name: string;
  model: string;
  specification: string;
  unit: string;
  quantity: number;
  amount: number;
  billable: number;
  count: number;
}

const materialSummaryRows = computed<MaterialSummaryRow[]>(() => {
  const map = new Map<string, MaterialSummaryRow>();
  for (const r of list.value) {
    const key = `${r.material_id || r.name}|${r.model}|${r.unit}`;
    const existing = map.get(key);
    const amt = lineAmount(r);
    const billable = Number(r.billable_amount || 0);
    if (!existing) {
      map.set(key, {
        key,
        name: r.name,
        model: r.model,
        specification: r.specification || "",
        unit: r.unit,
        quantity: Number(r.quantity || 0),
        amount: amt,
        billable,
        count: 1,
      });
    } else {
      existing.quantity = NP.plus(existing.quantity, Number(r.quantity || 0));
      existing.amount = NP.plus(existing.amount, amt);
      existing.billable = NP.plus(existing.billable, billable);
      existing.count += 1;
    }
  }
  return Array.from(map.values());
});

const grandQuantity = computed(() =>
  list.value.reduce((s, r) => NP.plus(s, Number(r.quantity || 0)), 0),
);
const grandAmount = computed(() =>
  list.value.reduce((s, r) => NP.plus(s, lineAmount(r)), 0),
);
const grandBillable = computed(() =>
  list.value.reduce((s, r) => NP.plus(s, Number(r.billable_amount || 0)), 0),
);

const exportExcel = async () => {
  if (list.value.length === 0) {
    ElMessage.warning("暂无可导出的数据");
    return;
  }
  const ExcelJS = (await import("exceljs")).default;
  const wb = new ExcelJS.Workbook();
  const ws = wb.addWorksheet(viewMode.value === "material" ? "入库按物料汇总" : "入库按单据明细");

  if (viewMode.value === "material") {
    const headers = canViewPrice.value
      ? ["物料名称", "型号", "规格", "单位", "入库笔数", "合计数量", "合计金额", "入开票池金额"]
      : ["物料名称", "型号", "规格", "单位", "入库笔数", "合计数量"];
    ws.addRow(headers);
    for (const r of materialSummaryRows.value) {
      ws.addRow(
        canViewPrice.value
          ? [r.name, r.model, r.specification, r.unit, r.count, r.quantity, Number(r.amount.toFixed(2)), Number(r.billable.toFixed(2))]
          : [r.name, r.model, r.specification, r.unit, r.count, r.quantity],
      );
    }
  } else {
    const headers = canViewPrice.value
      ? ["入库日期", "入库单号", "类型", "往来单位", "物料名称", "型号", "数量", "单位", "单价", "计税", "小计金额", "备注"]
      : ["入库日期", "入库单号", "类型", "往来单位", "物料名称", "型号", "数量", "单位", "备注"];
    ws.addRow(headers);
    for (const r of list.value) {
      ws.addRow(
        canViewPrice.value
          ? [
              DateFormat(r.receiving_date),
              r.code,
              r.type,
              r.partner_name,
              r.name,
              r.model,
              r.quantity,
              r.unit,
              r.price,
              r.tax_mode === "tax_excluded" ? "未税" : "含税",
              Number(lineAmount(r).toFixed(2)),
              r.remark,
            ]
          : [DateFormat(r.receiving_date), r.code, r.type, r.partner_name, r.name, r.model, r.quantity, r.unit, r.remark],
      );
    }
  }

  const buf = await wb.xlsx.writeBuffer();
  const blob = new Blob([buf], { type: "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" });
  const url = URL.createObjectURL(blob);
  const a = document.createElement("a");
  a.href = url;
  a.download = `入库对账汇总_${dayjs().format("YYYYMMDD_HHmmss")}.xlsx`;
  a.click();
  URL.revokeObjectURL(url);
};
</script>

<template>
  <div class="inbound-report">
    <el-card shadow="never" class="mb-3">
      <el-form inline size="default" @submit.prevent="search">
        <el-form-item label="对账方向">
          <el-radio-group v-model="form.side" @change="handleSideChange">
            <el-radio-button value="supplier" label="supplier">供应商（采购/外协）</el-radio-button>
            <el-radio-button value="customer" label="customer">客户（退货入库）</el-radio-button>
          </el-radio-group>
        </el-form-item>

        <el-form-item v-if="form.side === 'supplier'" label="入库类型">
          <el-select v-model="form.type" clearable placeholder="采购+外协" style="width: 130px">
            <el-option label="全部(采购/外协)" value="" />
            <el-option label="采购入库" value="采购入库" />
            <el-option label="外协入库" value="外协入库" />
          </el-select>
        </el-form-item>

        <SupplierPageItem v-if="form.side === 'supplier'" :form="form" />
        <CustomerPageItem v-else :form="form" />

        <el-form-item label="入库日期">
          <el-date-picker
            v-model="dateRange"
            type="daterange"
            value-format="X"
            range-separator="至"
            start-placeholder="开始日期"
            end-placeholder="结束日期"
            style="width: 240px"
          />
        </el-form-item>

        <el-form-item>
          <el-button type="primary" native-type="submit" :loading="loading" icon="Search">查询汇总</el-button>
          <el-button type="success" plain :disabled="list.length === 0" icon="Download" @click="exportExcel">导出 Excel</el-button>
        </el-form-item>
      </el-form>
    </el-card>

    <el-card shadow="never">
      <div class="report-toolbar">
        <el-radio-group v-model="viewMode" size="small">
          <el-radio-button value="material" label="material">按物料汇总</el-radio-button>
          <el-radio-button value="order" label="order">按单据明细</el-radio-button>
        </el-radio-group>

        <div v-if="hasSearched" class="summary-stats">
          <span>明细条数：<b>{{ list.length }}</b></span>
          <span class="ml-4">合计数量：<b>{{ grandQuantity }}</b></span>
          <span v-if="canViewPrice" class="ml-4">合计金额：<b class="text-red-600">￥{{ grandAmount.toFixed(2) }}</b></span>
          <span v-if="canViewPrice" class="ml-4">入开票池：<b class="text-blue-600">￥{{ grandBillable.toFixed(2) }}</b></span>
        </div>
      </div>

      <el-table v-if="viewMode === 'material'" v-loading="loading" :data="materialSummaryRows" border stripe>
        <template #empty>
          <el-empty :description="hasSearched ? '所选日期区间无已核验入库记录' : '请点击上方「查询汇总」生成入库对账表'" />
        </template>
        <el-table-column type="index" label="#" width="56" align="center" />
        <el-table-column prop="name" label="物料名称" min-width="160" />
        <el-table-column prop="model" label="型号" min-width="130" />
        <el-table-column prop="specification" label="规格" min-width="110" />
        <el-table-column prop="count" label="入库笔数" width="95" align="center" />
        <el-table-column label="合计数量" width="130" align="right">
          <template #default="{ row }"><b>{{ row.quantity }}</b> {{ row.unit }}</template>
        </el-table-column>
        <el-table-column v-if="canViewPrice" label="合计金额" width="135" align="right">
          <template #default="{ row }"><b>￥{{ row.amount.toFixed(2) }}</b></template>
        </el-table-column>
        <el-table-column v-if="canViewPrice" label="入开票池金额" width="145" align="right">
          <template #default="{ row }">￥{{ row.billable.toFixed(2) }}</template>
        </el-table-column>
      </el-table>

      <el-table v-else v-loading="loading" :data="list" border stripe>
        <template #empty>
          <el-empty :description="hasSearched ? '所选日期区间无已核验入库记录' : '请点击上方「查询汇总」生成入库对账表'" />
        </template>
        <el-table-column label="入库日期" width="110" align="center">
          <template #default="{ row }">{{ DateFormat(row.receiving_date) }}</template>
        </el-table-column>
        <el-table-column prop="code" label="入库单号" min-width="155" />
        <el-table-column prop="type" label="类型" width="95" align="center" />
        <el-table-column prop="partner_name" label="往来单位" min-width="140" show-overflow-tooltip />
        <el-table-column prop="name" label="物料名称" min-width="150" />
        <el-table-column prop="model" label="型号" min-width="120" />
        <el-table-column label="数量" width="115" align="right">
          <template #default="{ row }">{{ row.quantity }} {{ row.unit }}</template>
        </el-table-column>
        <el-table-column v-if="canViewPrice" label="单价" width="105" align="right">
          <template #default="{ row }">￥{{ Number(row.price || 0).toFixed(3) }}</template>
        </el-table-column>
        <el-table-column v-if="canViewPrice" label="计税" width="76" align="center">
          <template #default="{ row }">
            <el-tag size="small" :type="row.tax_mode === 'tax_excluded' ? 'info' : 'primary'">
              {{ row.tax_mode === "tax_excluded" ? "未税" : "含税" }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column v-if="canViewPrice" label="小计金额" width="120" align="right">
          <template #default="{ row }"><b>￥{{ lineAmount(row).toFixed(2) }}</b></template>
        </el-table-column>
        <el-table-column prop="remark" label="备注" min-width="120" show-overflow-tooltip />
      </el-table>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.inbound-report {
  .report-toolbar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    flex-wrap: wrap;
    gap: 12px;
    margin-bottom: 14px;
  }
  .summary-stats {
    font-size: 13px;
    color: #303133;
  }
}
</style>
