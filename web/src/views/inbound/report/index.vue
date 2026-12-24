<script setup lang="ts">
import { computed, ref } from "vue";
import dayjs from "dayjs";
import { ElMessage } from "element-plus";
import NP from "number-precision";
import type { Workbook, Worksheet } from "exceljs";
import { reqInboundSummary } from "@/api/inbound";
import type {
  InboundSummaryRecord,
  InboundSummaryRequest,
} from "@/api/inbound/types.ts";
import { reqSupplierList } from "@/api/supplier";
import { reqCustomerList } from "@/api/customer";
import type { OperatingEntityOption } from "@/api/operating_entity/types.ts";
import { useAuthStore } from "@/store/modules/auth.ts";
import { useUserStore } from "@/store/modules/user.ts";
import SupplierPageItem from "@/components/Supplier/SupplierPageItem.vue";
import CustomerPageItem from "@/components/Customer/CustomerPageItem.vue";
import {
  DateFormat,
  beijingEndOfDayUnix,
  beijingNowUnix,
  beijingSubtractMonthsStartUnix,
  parseBeijingDateEndUnix,
  parseBeijingDateStartUnix,
} from "@/utils/time.ts";
import { amountToChineseUppercase } from "@/utils/rmb.ts";

defineOptions({ name: "InboundReportView" });

const authStore = useAuthStore();
const userStore = useUserStore();
const permSet = computed(
  () => new Set((authStore.authButtonListGet || []).map((b) => b.perms)),
);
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
let searchSeq = 0;

const form = ref<InboundSummaryRequest>({
  side: "supplier",
  supplier_id: "",
  customer_id: "",
  operating_entity_id: "",
  type: "",
  start_date: beijingSubtractMonthsStartUnix(1),
  end_date: beijingEndOfDayUnix(),
});

const startDateYmd = ref<string>(DateFormat(form.value.start_date));
const endDateYmd = ref<string>(DateFormat(form.value.end_date));

const searchedForm = ref<InboundSummaryRequest>({ ...form.value });
const searchedPartnerName = ref<string>("");
const selectedFilterEntityName = ref<string>("");
const searchedEntityName = ref<string>("");
const supplierNameMap = ref<Map<string, string>>(new Map<string, string>());
const customerNameMap = ref<Map<string, string>>(new Map<string, string>());

const handleEntityFilterChange = (opt?: OperatingEntityOption) => {
  selectedFilterEntityName.value = (opt?.name || "").trim();
};

const reportCompanyTitle = computed(() => {
  if (searchedEntityName.value) return searchedEntityName.value;
  if (selectedFilterEntityName.value && !hasSearched.value) return selectedFilterEntityName.value;
  const rowEntityNames = Array.from(
    new Set(
      list.value
        .map((r) => (r.operating_entity_name || "").trim())
        .filter(Boolean),
    ),
  );
  if (rowEntityNames.length === 1) return rowEntityNames[0];
  return (userStore.account?.company_name || "").trim() || "诸城市双喜机械有限公司";
});

const disabledDate = (time: Date) => time.getTime() > Date.now();

const shortcuts = [
  { text: "今天", value: () => new Date() },
  { text: "昨天", value: () => dayjs().subtract(1, "day").toDate() },
  {
    text: "本周一",
    value: () =>
      dayjs()
        .subtract((dayjs().day() + 6) % 7, "day")
        .startOf("day")
        .toDate(),
  },
  { text: "本月初", value: () => dayjs().startOf("month").toDate() },
  {
    text: "上月初",
    value: () => dayjs().subtract(1, "month").startOf("month").toDate(),
  },
  {
    text: "上月末",
    value: () => dayjs().subtract(1, "month").endOf("month").toDate(),
  },
];

// 原始入库明细列表
const list = ref<InboundSummaryRecord[]>([]);

const lineAmount = (row: InboundSummaryRecord): number =>
  NP.strip(NP.times(Number(row.quantity || 0), Number(row.price || 0)));

const totalQuantity = (rows: InboundSummaryRecord[]): number =>
  NP.strip(
    rows.reduce((acc, row) => NP.plus(acc, Number(row.quantity || 0)), 0),
  );

const totalAmount = (rows: InboundSummaryRecord[]): number =>
  NP.strip(rows.reduce((acc, row) => NP.plus(acc, lineAmount(row)), 0));

const totalBillable = (rows: InboundSummaryRecord[]): number =>
  NP.strip(
    rows.reduce((acc, row) => NP.plus(acc, Number(row.billable_amount || 0)), 0),
  );

const compareRecord = (a: InboundSummaryRecord, b: InboundSummaryRecord) =>
  (a.receiving_date || Number.MAX_SAFE_INTEGER) -
    (b.receiving_date || Number.MAX_SAFE_INTEGER) ||
  (a.code || "").localeCompare(b.code || "") ||
  (a.index || 0) - (b.index || 0);

const groupBy = (
  rows: InboundSummaryRecord[],
  keyGetter: (row: InboundSummaryRecord) => string,
) => {
  const groupMap = new Map<string, InboundSummaryRecord[]>();
  rows.forEach((row) => {
    const key = keyGetter(row);
    const existing = groupMap.get(key);
    if (existing) {
      existing.push(row);
    } else {
      groupMap.set(key, [row]);
    }
  });
  return Array.from(groupMap.values());
};

// 按物料分组（型号 -> 名称 -> 规格排序，组内按入库日期/单号排序）
const materialGroups = computed<InboundSummaryRecord[][]>(() =>
  groupBy(
    [...list.value],
    (row) => `${row.material_id || row.name}|${row.model}|${row.unit}`,
  )
    .map((group) => [...group].sort(compareRecord))
    .sort(
      (a, b) =>
        (a[0].model || "").localeCompare(b[0].model || "") ||
        (a[0].name || "").localeCompare(b[0].name || "") ||
        (a[0].specification || "").localeCompare(b[0].specification || ""),
    ),
);

// 按单据分组（按入库日期 -> 单号排序，组内按行号排序）
const orderGroups = computed<InboundSummaryRecord[][]>(() => {
  const sortedRows = [...list.value].sort(compareRecord);
  return groupBy(sortedRows, (row) => row.code).map((group) =>
    [...group].sort(compareRecord),
  );
});

const orderCount = computed(() => orderGroups.value.length);
const materialKindCount = computed(() => materialGroups.value.length);
const reportTotalQuantity = computed(() => totalQuantity(list.value));
const reportTotalAmount = computed(() => totalAmount(list.value));
const reportTotalBillable = computed(() => totalBillable(list.value));
const unpricedLineCount = computed(
  () => list.value.filter((row) => Number(row.price || 0) <= 0).length,
);

const unitSummaryText = computed(() => {
  const map = new Map<string, number>();
  list.value.forEach((row) => {
    const unit = (row.unit || "").trim() || "件";
    map.set(unit, NP.plus(map.get(unit) || 0, Number(row.quantity || 0)));
  });
  if (map.size <= 1) {
    const [unit = "件"] = Array.from(map.keys());
    return `${formatQty(reportTotalQuantity.value)} ${unit}`;
  }
  return Array.from(map.entries())
    .map(([unit, qty]) => `${formatQty(qty)} ${unit}`)
    .join(" / ");
});

const isCustomerSide = computed(
  () => (hasSearched.value ? searchedForm.value.side : form.value.side) === "customer",
);

const activePeriodStart = computed(() =>
  hasSearched.value
    ? searchedForm.value.start_date
    : parseBeijingDateStartUnix(startDateYmd.value) || form.value.start_date,
);
const activePeriodEnd = computed(() =>
  hasSearched.value
    ? searchedForm.value.end_date
    : parseBeijingDateEndUnix(endDateYmd.value) || form.value.end_date,
);

const typeScopeLabel = computed(() => {
  const src = hasSearched.value ? searchedForm.value : form.value;
  if (src.side === "customer") return "退货入库";
  return src.type || "采购入库 / 外协入库";
});

const formatQty = (value: number | undefined): string => {
  const num = Number(value || 0);
  return Number.isFinite(num) ? String(NP.strip(num)) : "0";
};

const formatPrecisionMoney = (value: number | undefined): string => {
  const num = Number(value || 0);
  if (!Number.isFinite(num)) return "0.00";
  const rounded4 = NP.round(num, 4);
  const rounded2 = NP.round(num, 2);
  if (Math.abs(rounded4 - rounded2) > 1e-9) {
    const str = String(NP.strip(rounded4));
    const [intPart, decPart = ""] = str.split(".");
    const intFormatted = Number(intPart).toLocaleString("zh-CN");
    return `${intFormatted}.${decPart.padEnd(2, "0")}`;
  }
  return rounded2.toLocaleString("zh-CN", {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  });
};

const formatSummaryMoney = (value: number | undefined): string => {
  const num = Number(value || 0);
  if (!Number.isFinite(num)) return "0.00";
  return NP.round(num, 2).toLocaleString("zh-CN", {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  });
};

const billableDiffers = (group: InboundSummaryRecord[]): boolean =>
  Math.abs(NP.minus(totalBillable(group), totalAmount(group))) > 0.009;

const resolveSupplierName = async (supplierId?: string) => {
  if (!supplierId) return "";
  const cached = supplierNameMap.value.get(supplierId);
  if (cached) return cached;
  const res = await reqSupplierList();
  if (res.code !== 200) return "";
  (res.data?.list || []).forEach((s) => {
    supplierNameMap.value.set(s.id, s.name);
  });
  return supplierNameMap.value.get(supplierId) || "";
};

const resolveCustomerName = async (customerId?: string) => {
  if (!customerId) return "";
  const cached = customerNameMap.value.get(customerId);
  if (cached) return cached;
  const res = await reqCustomerList();
  if (res.code !== 200) return "";
  (res.data?.list || []).forEach((c) => {
    customerNameMap.value.set(c.id, c.name);
  });
  return customerNameMap.value.get(customerId) || "";
};

const handleSideChange = () => {
  form.value.supplier_id = "";
  form.value.customer_id = "";
  form.value.type = form.value.side === "customer" ? "退货入库" : "";
  list.value = [];
  hasSearched.value = false;
  searchedPartnerName.value = "";
};

// 查询
const handleSearch = async () => {
  const startUnix = parseBeijingDateStartUnix(startDateYmd.value);
  const endUnix = parseBeijingDateEndUnix(endDateYmd.value);
  if (!startUnix || !endUnix) {
    ElMessage.warning("请选择起止日期");
    return;
  }
  if (startUnix > endUnix) {
    ElMessage.warning("起始日期不能晚于截止日期");
    return;
  }

  const queryForm: InboundSummaryRequest = {
    side: form.value.side,
    supplier_id:
      form.value.side === "supplier" ? form.value.supplier_id : undefined,
    customer_id:
      form.value.side === "customer" ? form.value.customer_id : undefined,
    operating_entity_id: form.value.operating_entity_id || undefined,
    type: form.value.type || undefined,
    start_date: startUnix,
    end_date: endUnix,
  };

  const seq = ++searchSeq;
  loading.value = true;
  list.value = [];

  try {
    const res = await reqInboundSummary(queryForm);
    if (seq !== searchSeq) return;
    if (res.code === 200) {
      searchedForm.value = queryForm;
      searchedEntityName.value = queryForm.operating_entity_id
        ? selectedFilterEntityName.value
        : "";
      const partnerName =
        queryForm.side === "supplier"
          ? await resolveSupplierName(queryForm.supplier_id)
          : await resolveCustomerName(queryForm.customer_id);
      if (seq !== searchSeq) return;
      searchedPartnerName.value = partnerName;
      list.value = res.data || [];
      hasSearched.value = true;
    } else {
      list.value = [];
      if (res.code !== 401) ElMessage.error(res.msg || "查询入库汇总失败");
    }
  } finally {
    if (seq === searchSeq) loading.value = false;
  }
};

// Excel 导出（样式对齐出库对账表，严格遵循 canViewPrice 隔离）
const buildReportTitle = () =>
  `${reportCompanyTitle.value}（${DateFormat(searchedForm.value.start_date)} 至 ${DateFormat(searchedForm.value.end_date)}）`;

const buildFileName = (modeLabel: string) => {
  const prefix = isCustomerSide.value ? "退货入库报表" : "入库报表";
  const partner = searchedPartnerName.value
    ? `${searchedPartnerName.value}-`
    : "";
  return `${prefix}-${partner}${modeLabel}-${DateFormat(searchedForm.value.start_date)}-${DateFormat(searchedForm.value.end_date)}.xlsx`;
};

type ExportColumn = {
  header: string;
  width: number;
};

const exportColumns = computed<ExportColumn[]>(() => {
  const base: ExportColumn[] = [
    { header: "序号", width: 8 },
    { header: "产品型号", width: 22 },
    { header: "物料名称", width: 18 },
    { header: "规格", width: 22 },
    { header: "入库日期", width: 13 },
    { header: "入库单号", width: 19 },
    { header: "类型", width: 11 },
    { header: "往来单位", width: 22 },
  ];
  if (canViewPrice.value) {
    base.push(
      { header: "单价", width: 12 },
      { header: "计税", width: 9 },
      { header: "数量", width: 11 },
      { header: "小计数量", width: 12 },
      { header: "金额", width: 13 },
      { header: "小计金额", width: 13 },
      { header: "入开票池金额", width: 14 },
    );
  } else {
    base.push(
      { header: "数量", width: 12 },
      { header: "小计数量", width: 12 },
    );
  }
  return base;
});

const createWorksheet = async (sheetName: string) => {
  const { default: ExcelJS } = await import("exceljs");
  const workbook = new ExcelJS.Workbook();
  const worksheet = workbook.addWorksheet(sheetName);
  const cols = exportColumns.value;

  workbook.creator = "zhengshi-wms";
  worksheet.properties.defaultRowHeight = 22;
  cols.forEach((column, index) => {
    worksheet.getColumn(index + 1).width = column.width;
  });

  worksheet.mergeCells(1, 1, 1, cols.length);
  worksheet.mergeCells(2, 1, 2, cols.length);
  worksheet.getCell(1, 1).value = buildReportTitle();
  const partnerLabel = isCustomerSide.value ? "退货客户" : "对账供应商";
  const partnerVal =
    searchedPartnerName.value ||
    (isCustomerSide.value ? "全部客户" : "全部供应商");
  worksheet.getCell(2, 1).value =
    `${partnerLabel}：${partnerVal}    ｜    单据类型：${typeScopeLabel.value}`;
  worksheet.getCell(1, 1).font = { bold: true, size: 16 };
  worksheet.getCell(1, 1).alignment = {
    horizontal: "center",
    vertical: "middle",
  };
  worksheet.getCell(2, 1).font = { bold: true, size: 12 };
  worksheet.getCell(2, 1).alignment = {
    horizontal: "left",
    vertical: "middle",
  };
  worksheet.getRow(1).height = 28;
  worksheet.getRow(2).height = 24;

  worksheet.addRow(cols.map((column) => column.header));
  worksheet.getRow(3).eachCell((cell) => {
    cell.font = { bold: true };
    cell.alignment = { horizontal: "center", vertical: "middle" };
    cell.fill = {
      type: "pattern",
      pattern: "solid",
      fgColor: { argb: "FFF6E8A6" },
    };
    cell.border = {
      top: { style: "thin" },
      left: { style: "thin" },
      bottom: { style: "thin" },
      right: { style: "thin" },
    };
  });
  worksheet.views = [{ state: "frozen", ySplit: 3 }];

  return { workbook, worksheet };
};

const mergeGroupCells = (
  worksheet: Worksheet,
  startRow: number,
  endRow: number,
  columns: number[],
) => {
  if (endRow <= startRow) return;
  columns.forEach((column) => {
    worksheet.mergeCells(startRow, column, endRow, column);
  });
};

const styleDataRows = (worksheet: Worksheet, lastDataRow: number) => {
  for (let rowIndex = 4; rowIndex <= lastDataRow; rowIndex++) {
    const row = worksheet.getRow(rowIndex);
    row.eachCell((cell) => {
      cell.alignment = {
        horizontal: "center",
        vertical: "middle",
        wrapText: true,
      };
      cell.border = {
        top: { style: "thin" },
        left: { style: "thin" },
        bottom: { style: "thin" },
        right: { style: "thin" },
      };
    });
    if (canViewPrice.value) {
      row.getCell(9).numFmt = "#,##0.000";
      row.getCell(11).numFmt = "#,##0.###";
      row.getCell(12).numFmt = "#,##0.###";
      row.getCell(13).numFmt = "#,##0.000";
      row.getCell(14).numFmt = "#,##0.00";
      row.getCell(15).numFmt = "#,##0.00";
    } else {
      row.getCell(9).numFmt = "#,##0.###";
      row.getCell(10).numFmt = "#,##0.###";
    }
  }
};

const appendExcelGrandTotal = (worksheet: Worksheet) => {
  const rowIndex = worksheet.rowCount + 1;
  if (canViewPrice.value) {
    worksheet.addRow([
      "总计",
      `共 ${orderCount.value} 单 · ${materialKindCount.value} 种物料 · 大写：人民币${amountToChineseUppercase(reportTotalAmount.value)}`,
      "",
      "",
      "",
      "",
      "",
      "",
      "",
      "",
      "",
      reportTotalQuantity.value,
      "",
      reportTotalAmount.value,
      reportTotalBillable.value,
    ]);
    worksheet.mergeCells(rowIndex, 2, rowIndex, 11);
    const row = worksheet.getRow(rowIndex);
    row.height = 26;
    row.eachCell((cell) => {
      cell.font = { bold: true };
      cell.fill = {
        type: "pattern",
        pattern: "solid",
        fgColor: { argb: "FFF6E8A6" },
      };
      cell.alignment = { horizontal: "center", vertical: "middle" };
      cell.border = {
        top: { style: "medium" },
        left: { style: "thin" },
        bottom: { style: "medium" },
        right: { style: "thin" },
      };
    });
    row.getCell(2).alignment = { horizontal: "left", vertical: "middle" };
    row.getCell(12).numFmt = "#,##0.###";
    row.getCell(14).numFmt = "#,##0.00";
    row.getCell(15).numFmt = "#,##0.00";
  } else {
    worksheet.addRow([
      "总计",
      `共 ${orderCount.value} 单 · ${materialKindCount.value} 种物料`,
      "",
      "",
      "",
      "",
      "",
      "",
      "",
      reportTotalQuantity.value,
    ]);
    worksheet.mergeCells(rowIndex, 2, rowIndex, 9);
    const row = worksheet.getRow(rowIndex);
    row.height = 26;
    row.eachCell((cell) => {
      cell.font = { bold: true };
      cell.fill = {
        type: "pattern",
        pattern: "solid",
        fgColor: { argb: "FFF6E8A6" },
      };
      cell.alignment = { horizontal: "center", vertical: "middle" };
      cell.border = {
        top: { style: "medium" },
        left: { style: "thin" },
        bottom: { style: "medium" },
        right: { style: "thin" },
      };
    });
    row.getCell(2).alignment = { horizontal: "left", vertical: "middle" };
    row.getCell(10).numFmt = "#,##0.###";
  }
};

const saveWorkbook = async (workbook: Workbook, fileName: string) => {
  const buffer = await workbook.xlsx.writeBuffer();
  const blob = new Blob([buffer as BlobPart], {
    type: "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
  });
  const url = URL.createObjectURL(blob);
  const link = document.createElement("a");
  link.href = url;
  link.download = fileName;
  document.body.appendChild(link);
  link.click();
  document.body.removeChild(link);
  window.setTimeout(() => URL.revokeObjectURL(url), 0);
};

const ensureExportable = () => {
  if (list.value.length === 0) {
    ElMessage.warning("暂无可导出的数据");
    return false;
  }
  return true;
};

const exportByMaterial = async () => {
  if (!ensureExportable()) return;

  const { workbook, worksheet } = await createWorksheet("按物料导出");
  materialGroups.value.forEach((group, groupIndex) => {
    const startRow = worksheet.rowCount + 1;
    const gQty = totalQuantity(group);
    const gAmt = totalAmount(group);
    const gBillable = totalBillable(group);

    group.forEach((row) => {
      if (canViewPrice.value) {
        worksheet.addRow([
          groupIndex + 1,
          row.model,
          row.name,
          row.specification || "",
          DateFormat(row.receiving_date),
          row.code,
          row.type,
          row.partner_name || "",
          row.price,
          row.tax_mode === "tax_excluded" ? "未税" : "含税",
          row.quantity,
          gQty,
          lineAmount(row),
          gAmt,
          gBillable,
        ]);
      } else {
        worksheet.addRow([
          groupIndex + 1,
          row.model,
          row.name,
          row.specification || "",
          DateFormat(row.receiving_date),
          row.code,
          row.type,
          row.partner_name || "",
          row.quantity,
          gQty,
        ]);
      }
    });
    mergeGroupCells(
      worksheet,
      startRow,
      worksheet.rowCount,
      canViewPrice.value ? [1, 2, 3, 4, 12, 14, 15] : [1, 2, 3, 4, 10],
    );
  });

  styleDataRows(worksheet, worksheet.rowCount);
  appendExcelGrandTotal(worksheet);
  await saveWorkbook(workbook, buildFileName("按物料"));
};

const exportByOrder = async () => {
  if (!ensureExportable()) return;

  const { workbook, worksheet } = await createWorksheet("按单据导出");
  orderGroups.value.forEach((group, groupIndex) => {
    const startRow = worksheet.rowCount + 1;
    const gQty = totalQuantity(group);
    const gAmt = totalAmount(group);
    const gBillable = totalBillable(group);

    group.forEach((row) => {
      if (canViewPrice.value) {
        worksheet.addRow([
          groupIndex + 1,
          row.model,
          row.name,
          row.specification || "",
          DateFormat(row.receiving_date),
          row.code,
          row.type,
          row.partner_name || "",
          row.price,
          row.tax_mode === "tax_excluded" ? "未税" : "含税",
          row.quantity,
          gQty,
          lineAmount(row),
          gAmt,
          gBillable,
        ]);
      } else {
        worksheet.addRow([
          groupIndex + 1,
          row.model,
          row.name,
          row.specification || "",
          DateFormat(row.receiving_date),
          row.code,
          row.type,
          row.partner_name || "",
          row.quantity,
          gQty,
        ]);
      }
    });
    mergeGroupCells(
      worksheet,
      startRow,
      worksheet.rowCount,
      canViewPrice.value ? [1, 5, 6, 7, 8, 12, 14, 15] : [1, 5, 6, 7, 8, 10],
    );
  });

  styleDataRows(worksheet, worksheet.rowCount);
  appendExcelGrandTotal(worksheet);
  await saveWorkbook(workbook, buildFileName("按单据"));
};

// A4 横向打印当前视图的对账汇总表
const escapeHtml = (text: string | number | undefined): string =>
  String(text ?? "")
    .replace(/&/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;");

const printReport = () => {
  if (!ensureExportable()) return;

  const isMaterial = viewMode.value === "material";
  const showPrice = canViewPrice.value;
  const groups = isMaterial ? materialGroups.value : orderGroups.value;
  const sheetLabel = isCustomerSide.value
    ? "客户退货入库明细汇总表"
    : "供应商入库明细汇总对账表";
  const partnerLabel = isCustomerSide.value ? "退货客户" : "对账供应商";
  const partnerDisplay =
    searchedPartnerName.value ||
    (isCustomerSide.value ? "全部客户" : "全部供应商");

  const headHtml = isMaterial
    ? showPrice
      ? `<tr>
          <th style="width:3.5%">序</th>
          <th style="width:11%">产品型号</th>
          <th style="width:9.5%">物料名称</th>
          <th style="width:10%">规格</th>
          <th style="width:7.5%">入库日期</th>
          <th style="width:11%">入库单号</th>
          <th style="width:10%">往来单位</th>
          <th style="width:6.5%">单价</th>
          <th style="width:4%">计税</th>
          <th style="width:5.5%">数量</th>
          <th style="width:6%">小计数量</th>
          <th style="width:7%">金额</th>
          <th style="width:8.5%">小计金额</th>
        </tr>`
      : `<tr>
          <th style="width:4.5%">序</th>
          <th style="width:14%">产品型号</th>
          <th style="width:13%">物料名称</th>
          <th style="width:13.5%">规格</th>
          <th style="width:9%">入库日期</th>
          <th style="width:14%">入库单号</th>
          <th style="width:14%">往来单位</th>
          <th style="width:9%">数量</th>
          <th style="width:9%">小计数量</th>
        </tr>`
    : showPrice
      ? `<tr>
          <th style="width:3.5%">序</th>
          <th style="width:11%">入库单号</th>
          <th style="width:7.5%">入库日期</th>
          <th style="width:10%">往来单位</th>
          <th style="width:11%">产品型号</th>
          <th style="width:9.5%">物料名称</th>
          <th style="width:10%">规格</th>
          <th style="width:6.5%">单价</th>
          <th style="width:4%">计税</th>
          <th style="width:5.5%">数量</th>
          <th style="width:6%">本单数量</th>
          <th style="width:7%">金额</th>
          <th style="width:8.5%">本单金额</th>
        </tr>`
      : `<tr>
          <th style="width:4.5%">序</th>
          <th style="width:14%">入库单号</th>
          <th style="width:9%">入库日期</th>
          <th style="width:14%">往来单位</th>
          <th style="width:14%">产品型号</th>
          <th style="width:13%">物料名称</th>
          <th style="width:13.5%">规格</th>
          <th style="width:9%">数量</th>
          <th style="width:9%">本单数量</th>
        </tr>`;

  const bodyHtml = groups
    .map((group, gIdx) => {
      const gQty = totalQuantity(group);
      const gAmt = totalAmount(group);
      const gBillable = totalBillable(group);
      const showBillSub = Math.abs(NP.minus(gBillable, gAmt)) > 0.009;
      const len = group.length;
      return group
        .map((row, rIdx) => {
          const isFirst = rIdx === 0;
          const rowClass = rIdx === len - 1 ? "group-end" : "";
          const taxText = row.tax_mode === "tax_excluded" ? "未税" : "含税";
          if (isMaterial) {
            return `<tr class="${rowClass}">
              ${isFirst ? `<td class="c" rowspan="${len}">${gIdx + 1}</td>` : ""}
              ${isFirst ? `<td class="b" rowspan="${len}">${escapeHtml(row.model)}</td>` : ""}
              ${isFirst ? `<td rowspan="${len}">${escapeHtml(row.name)}</td>` : ""}
              ${isFirst ? `<td rowspan="${len}">${escapeHtml(row.specification)}</td>` : ""}
              <td class="c">${escapeHtml(DateFormat(row.receiving_date))}</td>
              <td class="c">${escapeHtml(row.code)}</td>
              <td>${escapeHtml(row.partner_name)}</td>
              ${showPrice ? `<td class="r">${escapeHtml(formatPrecisionMoney(row.price))}</td><td class="c">${taxText}</td>` : ""}
              <td class="r">${escapeHtml(formatQty(row.quantity))}</td>
              ${isFirst ? `<td class="r b" rowspan="${len}">${escapeHtml(formatQty(gQty))}</td>` : ""}
              ${showPrice ? `<td class="r">${escapeHtml(formatPrecisionMoney(lineAmount(row)))}</td>` : ""}
              ${showPrice && isFirst ? `<td class="r b" rowspan="${len}">¥${escapeHtml(formatPrecisionMoney(gAmt))}${showBillSub ? `<div class="sub">开票池 ¥${escapeHtml(formatPrecisionMoney(gBillable))}</div>` : ""}</td>` : ""}
            </tr>`;
          }
          return `<tr class="${rowClass}">
            ${isFirst ? `<td class="c" rowspan="${len}">${gIdx + 1}</td>` : ""}
            ${isFirst ? `<td class="c b" rowspan="${len}">${escapeHtml(row.code)}<div class="sub">${escapeHtml(row.type)}</div></td>` : ""}
            ${isFirst ? `<td class="c" rowspan="${len}">${escapeHtml(DateFormat(row.receiving_date))}</td>` : ""}
            ${isFirst ? `<td rowspan="${len}">${escapeHtml(row.partner_name)}</td>` : ""}
            <td class="b">${escapeHtml(row.model)}</td>
            <td>${escapeHtml(row.name)}</td>
            <td>${escapeHtml(row.specification)}</td>
            ${showPrice ? `<td class="r">${escapeHtml(formatPrecisionMoney(row.price))}</td><td class="c">${taxText}</td>` : ""}
            <td class="r">${escapeHtml(formatQty(row.quantity))}</td>
            ${isFirst ? `<td class="r b" rowspan="${len}">${escapeHtml(formatQty(gQty))}</td>` : ""}
            ${showPrice ? `<td class="r">${escapeHtml(formatPrecisionMoney(lineAmount(row)))}</td>` : ""}
            ${showPrice && isFirst ? `<td class="r b" rowspan="${len}">¥${escapeHtml(formatPrecisionMoney(gAmt))}${showBillSub ? `<div class="sub">开票池 ¥${escapeHtml(formatPrecisionMoney(gBillable))}</div>` : ""}</td>` : ""}
          </tr>`;
        })
        .join("");
    })
    .join("");

  const footHtml = showPrice
    ? `<tr class="total-row">
        <td class="c">总计</td>
        <td colspan="8">大写金额：人民币${escapeHtml(amountToChineseUppercase(reportTotalAmount.value))} ｜ 入开票池：¥${escapeHtml(formatSummaryMoney(reportTotalBillable.value))}</td>
        <td class="r" colspan="2">${escapeHtml(unitSummaryText.value)}</td>
        <td class="r" colspan="2">¥${escapeHtml(formatSummaryMoney(reportTotalAmount.value))}</td>
      </tr>`
    : `<tr class="total-row">
        <td class="c">总计</td>
        <td colspan="6">共 ${orderCount.value} 单 · ${materialKindCount.value} 种物料</td>
        <td class="r" colspan="2">${escapeHtml(unitSummaryText.value)}</td>
      </tr>`;

  const html = `<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8" />
<title>${escapeHtml(sheetLabel)}-${escapeHtml(partnerDisplay)}</title>
<style>
  @page { size: A4 landscape; margin: 8mm 10mm; }
  * { box-sizing: border-box; -webkit-print-color-adjust: exact; print-color-adjust: exact; }
  body { margin: 0; color: #111827; background: #fff; font-family: "Microsoft YaHei", "SimSun", sans-serif; font-size: 10.5px; line-height: 1.35; }
  .head { text-align: center; margin-bottom: 8px; }
  .title { font-size: 18px; font-weight: 700; letter-spacing: 4px; border-bottom: 2px double #111827; display: inline-block; padding-bottom: 2px; }
  .sub { margin-top: 4px; font-size: 11.5px; }
  .meta { display: flex; justify-content: space-between; margin: 8px 0 6px; font-size: 11px; }
  table { width: 100%; border-collapse: collapse; table-layout: fixed; }
  thead { display: table-header-group; }
  tr { page-break-inside: avoid; }
  th, td { border: 1px solid #374151; padding: 3px 4px; word-break: break-all; }
  th { background: #f3f4f6; text-align: center; font-weight: 700; }
  .group-end td { border-bottom: 1.5px solid #111827; }
  .c { text-align: center; }
  .r { text-align: right; font-variant-numeric: tabular-nums; }
  .b { font-weight: 700; }
  td .sub { font-size: 9px; font-weight: 400; color: #4b5563; margin-top: 1px; }
  .total-row td { background: #f3f4f6; font-weight: 700; border-top: 1.5px solid #111827; padding: 5px 4px; }
  .foot { display: flex; justify-content: space-between; margin-top: 12px; font-size: 11px; }
</style>
</head>
<body>
  <div class="head">
    <div class="title">${escapeHtml(reportCompanyTitle.value)}</div>
    <div class="sub">${escapeHtml(sheetLabel)}（${isMaterial ? "按物料汇总" : "按单据汇总"} · ${escapeHtml(typeScopeLabel.value)}）</div>
  </div>
  <div class="meta">
    <span><b>${partnerLabel}：</b>${escapeHtml(partnerDisplay)}</span>
    <span><b>统计周期：</b>${escapeHtml(DateFormat(searchedForm.value.start_date))} 至 ${escapeHtml(DateFormat(searchedForm.value.end_date))}</span>
    <span><b>统计汇总：</b>${orderCount.value} 单 / ${materialKindCount.value} 种物料 / ${list.value.length} 条明细</span>
  </div>
  <table>
    <thead>${headHtml}</thead>
    <tbody>${bodyHtml}</tbody>
    <tfoot>${footHtml}</tfoot>
  </table>
  <div class="foot">
    <span>制表单位：${escapeHtml(reportCompanyTitle.value)}</span>
    <span>${isCustomerSide.value ? "客户确认" : "供应商确认"}（签字/盖章）：______________________</span>
    <span>打印日期：${escapeHtml(DateFormat(beijingNowUnix()))}</span>
  </div>
</body>
</html>`;

  const iframe = document.createElement("iframe");
  iframe.style.position = "fixed";
  iframe.style.right = "0";
  iframe.style.bottom = "0";
  iframe.style.width = "0";
  iframe.style.height = "0";
  iframe.style.border = "0";
  document.body.appendChild(iframe);

  const doc = iframe.contentWindow?.document;
  if (!doc || !iframe.contentWindow) {
    document.body.removeChild(iframe);
    ElMessage.error("无法拉起浏览器打印窗口");
    return;
  }
  doc.open();
  doc.write(html);
  doc.close();
  iframe.onload = () => {
    setTimeout(() => {
      iframe.contentWindow?.focus();
      iframe.contentWindow?.print();
      setTimeout(() => {
        if (iframe.parentNode) iframe.parentNode.removeChild(iframe);
      }, 1000);
    }, 150);
  };
};
</script>

<template>
  <div class="inbound-report-page">
    <!-- 顶部查询与导出栏 -->
    <el-card shadow="never" class="query-card">
      <el-form
        :model="form"
        inline
        size="default"
        class="query-form"
        @submit.prevent="handleSearch"
      >
        <el-form-item label="对账方向">
          <el-radio-group v-model="form.side" @change="handleSideChange">
            <el-radio-button value="supplier">供应商（采购/外协）</el-radio-button>
            <el-radio-button value="customer">客户（退货入库）</el-radio-button>
          </el-radio-group>
        </el-form-item>

        <el-form-item v-if="form.side === 'supplier'" label="入库类型">
          <el-select
            v-model="form.type"
            clearable
            placeholder="采购+外协"
            style="width: 145px"
          >
            <el-option label="全部（采购/外协）" value="" />
            <el-option label="采购入库" value="采购入库" />
            <el-option label="外协入库" value="外协入库" />
          </el-select>
        </el-form-item>

        <SupplierPageItem v-if="form.side === 'supplier'" :form="form" />
        <CustomerPageItem v-else :form="form" />

        <el-form-item label="我方主体">
          <OperatingEntitySelect
            v-model="form.operating_entity_id"
            status="all"
            placeholder="全部经营主体"
            width="190px"
            @change="handleEntityFilterChange"
          />
        </el-form-item>

        <el-form-item label="起始日期">
          <el-date-picker
            v-model="startDateYmd"
            type="date"
            value-format="YYYY-MM-DD"
            placeholder="请选择起始日期"
            :disabled-date="disabledDate"
            :shortcuts="shortcuts"
            style="width: 158px"
          />
        </el-form-item>
        <el-form-item label="截止日期">
          <el-date-picker
            v-model="endDateYmd"
            type="date"
            value-format="YYYY-MM-DD"
            placeholder="请选择截止日期"
            :disabled-date="disabledDate"
            :shortcuts="shortcuts"
            style="width: 158px"
          />
        </el-form-item>

        <el-form-item>
          <el-button
            type="primary"
            icon="Search"
            :loading="loading"
            native-type="submit"
          >
            生成对账表
          </el-button>
          <el-button
            type="success"
            plain
            icon="Download"
            :disabled="loading || list.length === 0"
            @click="exportByOrder"
          >
            按单据导出
          </el-button>
          <el-button
            type="success"
            plain
            icon="Download"
            :disabled="loading || list.length === 0"
            @click="exportByMaterial"
          >
            按物料导出
          </el-button>
          <el-button
            plain
            icon="Printer"
            :disabled="loading || list.length === 0"
            @click="printReport"
          >
            打印对账表
          </el-button>
        </el-form-item>
      </el-form>
    </el-card>

    <!-- 经典黄底蓝线黑字 · 入库汇总对账表 -->
    <article v-loading="loading" class="report-sheet">
      <!-- 顶部虚线撕边工具条 -->
      <div class="voucher-toolbar">
        <div class="toolbar-left">
          <el-radio-group v-model="viewMode" size="small">
            <el-radio-button value="material">按物料汇总</el-radio-button>
            <el-radio-button value="order">按单据汇总</el-radio-button>
          </el-radio-group>
          <el-tag
            v-if="canViewPrice && unpricedLineCount > 0"
            size="small"
            type="danger"
            effect="dark"
          >
            含 {{ unpricedLineCount }} 笔未定价明细，建议补价核验后再对账
          </el-tag>
          <span v-else-if="hasSearched && list.length > 0" class="toolbar-note">
            当前展示口径：仅统计已核验入账的入库明细（按入库自然日北京时间归集）
          </span>
        </div>

        <div class="toolbar-right">
          <el-button
            size="small"
            plain
            icon="Printer"
            :disabled="loading || list.length === 0"
            @click="printReport"
          >
            A4 横向打印
          </el-button>
          <el-button
            size="small"
            type="success"
            plain
            icon="Download"
            :disabled="loading || list.length === 0"
            @click="
              viewMode === 'material' ? exportByMaterial() : exportByOrder()
            "
          >
            导出当前视图 Excel
          </el-button>
        </div>
      </div>

      <!-- 纸单本体 + 右侧竖排联次边注 -->
      <div class="voucher-body">
        <div class="voucher-main">
          <!-- 对账单抬头 -->
          <header class="voucher-masthead">
            <div class="masthead-left">
              <div class="masthead-badges">
                <span class="paper-chip paper-chip-blue">
                  {{ isCustomerSide ? "客户退货对账联" : "供应商月度对账联" }}
                </span>
                <span class="paper-chip paper-chip-blue">
                  {{ viewMode === "material" ? "按物料汇总" : "按单据汇总" }}
                </span>
              </div>
              <div
                v-if="hasSearched && list.length > 0"
                class="voucher-stamp"
                :class="
                  canViewPrice && unpricedLineCount > 0
                    ? 'stamp-review'
                    : 'stamp-verified'
                "
              >
                <span class="stamp-inner">
                  {{
                    canViewPrice && unpricedLineCount > 0
                      ? `待补价 · ${unpricedLineCount} 项`
                      : `已核汇总 · ${orderCount} 单`
                  }}
                </span>
              </div>
            </div>

            <div class="masthead-center">
              <h2 class="voucher-title">{{ reportCompanyTitle }}</h2>
              <div class="voucher-subtitle">
                {{
                  isCustomerSide
                    ? "客户退货入库明细汇总表"
                    : "供应商入库明细汇总对账表"
                }}（{{ DateFormat(activePeriodStart) }} 至
                {{ DateFormat(activePeriodEnd) }}）
              </div>
            </div>

            <!-- 纸面右上角紧凑统计核算框 -->
            <div class="masthead-right">
              <div class="kpi-mini-grid">
                <div class="kpi-cell">
                  <span class="kpi-label">入库单数</span>
                  <span class="kpi-val">{{ orderCount }}<small>单</small></span>
                </div>
                <div class="kpi-cell">
                  <span class="kpi-label">{{
                    canViewPrice ? "合计数量" : "物料种数"
                  }}</span>
                  <span class="kpi-val">
                    <template v-if="canViewPrice">{{
                      formatQty(reportTotalQuantity)
                    }}</template>
                    <template v-else
                      >{{ materialKindCount }}<small>种</small></template
                    >
                  </span>
                </div>
                <template v-if="canViewPrice">
                  <div class="kpi-cell kpi-cell-amount">
                    <span class="kpi-label">对账总金额</span>
                    <span class="kpi-val kpi-val-red"
                      >¥{{ formatSummaryMoney(reportTotalAmount) }}</span
                    >
                  </div>
                  <div class="kpi-cell kpi-cell-pool">
                    <span class="kpi-label">入开票池</span>
                    <span class="kpi-val kpi-val-blue"
                      >¥{{ formatSummaryMoney(reportTotalBillable) }}</span
                    >
                  </div>
                </template>
                <template v-else>
                  <div class="kpi-cell">
                    <span class="kpi-label">明细条数</span>
                    <span class="kpi-val"
                      >{{ list.length }}<small>条</small></span
                    >
                  </div>
                  <div class="kpi-cell kpi-cell-amount">
                    <span class="kpi-label">合计数量</span>
                    <span class="kpi-val">{{
                      formatQty(reportTotalQuantity)
                    }}</span>
                  </div>
                </template>
              </div>
            </div>
          </header>

          <!-- 蓝线主表框 -->
          <div class="voucher-frame">
            <div class="voucher-meta-grid">
              <div class="meta-cell meta-cell-partner">
                <span class="meta-label">{{
                  isCustomerSide ? "退货客户：" : "对账供应商："
                }}</span>
                <span class="meta-value meta-value-strong">
                  {{
                    hasSearched
                      ? searchedPartnerName ||
                        (isCustomerSide ? "全部客户" : "全部供应商")
                      : "请点击上方「生成对账表」"
                  }}
                </span>
              </div>
              <div class="meta-cell">
                <span class="meta-label">统计周期（入库日）：</span>
                <span class="meta-value meta-num">
                  {{ DateFormat(activePeriodStart) }} 至
                  {{ DateFormat(activePeriodEnd) }}
                </span>
              </div>
              <div class="meta-cell">
                <span class="meta-label">单据范围 / 明细：</span>
                <span class="meta-value meta-num">
                  {{ typeScopeLabel }} · {{ orderCount }} 单 /
                  {{ materialKindCount }} 种 / {{ list.length }} 条
                </span>
              </div>
            </div>

            <!-- 未查询 / 空结果引导 -->
            <div v-if="!hasSearched" class="report-empty-panel">
              <el-empty
                description="请选择对账方向与起止日期，点击「生成对账表」查看已核验入库汇总"
              />
            </div>
            <div v-else-if="list.length === 0" class="report-empty-panel">
              <el-empty
                :description="`所选范围在 ${DateFormat(searchedForm.start_date)} 至 ${DateFormat(searchedForm.end_date)} 期间暂无已核验入库记录`"
              />
            </div>

            <!-- 统一单一表格 -->
            <div v-else class="voucher-table-wrap">
              <!-- 视图 A：按物料汇总 -->
              <table v-if="viewMode === 'material'" class="report-ledger">
                <thead>
                  <tr>
                    <th class="col-seq">序号</th>
                    <th class="col-model">产品型号</th>
                    <th class="col-name">物料名称</th>
                    <th class="col-spec">规格尺寸</th>
                    <th class="col-date">入库日期</th>
                    <th class="col-code">入库单号</th>
                    <th class="col-partner">往来单位</th>
                    <th v-if="canViewPrice" class="col-price">单价(元)</th>
                    <th v-if="canViewPrice" class="col-tax">计税</th>
                    <th class="col-qty">数量</th>
                    <th class="col-sub-qty">小计数量</th>
                    <th v-if="canViewPrice" class="col-amount">金额(元)</th>
                    <th v-if="canViewPrice" class="col-sub-amount">
                      小计金额(元)
                    </th>
                  </tr>
                </thead>
                <tbody
                  v-for="(group, gIdx) in materialGroups"
                  :key="`${group[0]?.material_id || group[0]?.name}-${group[0]?.model}-${gIdx}`"
                  :class="gIdx % 2 === 1 ? 'group-alt' : 'group-main'"
                >
                  <tr
                    v-for="(row, rIdx) in group"
                    :key="`${row.code}-${row.index}-${rIdx}`"
                    :class="{ 'group-last-row': rIdx === group.length - 1 }"
                  >
                    <td
                      v-if="rIdx === 0"
                      :rowspan="group.length"
                      class="cell-center cell-num cell-group-anchor"
                    >
                      {{ gIdx + 1 }}
                    </td>
                    <td
                      v-if="rIdx === 0"
                      :rowspan="group.length"
                      class="cell-model cell-group-anchor"
                    >
                      {{ row.model || "-" }}
                    </td>
                    <td
                      v-if="rIdx === 0"
                      :rowspan="group.length"
                      class="cell-name cell-group-anchor"
                    >
                      {{ row.name || "-" }}
                    </td>
                    <td
                      v-if="rIdx === 0"
                      :rowspan="group.length"
                      class="cell-spec cell-group-anchor"
                    >
                      {{ row.specification || "-" }}
                    </td>
                    <td class="cell-center cell-num">
                      {{ DateFormat(row.receiving_date) }}
                    </td>
                    <td class="cell-center cell-code">
                      {{ row.code }}
                    </td>
                    <td class="cell-partner">
                      {{ row.partner_name || "-" }}
                    </td>
                    <td
                      v-if="canViewPrice"
                      class="cell-right cell-num"
                      :class="{ 'cell-unpriced': Number(row.price || 0) <= 0 }"
                    >
                      <span>{{ formatPrecisionMoney(row.price) }}</span>
                      <span
                        v-if="Number(row.price || 0) <= 0"
                        class="unpriced-pill"
                      >
                        未定价
                      </span>
                    </td>
                    <td v-if="canViewPrice" class="cell-center">
                      <span
                        class="paper-chip-mini"
                        :class="
                          row.tax_mode === 'tax_excluded'
                            ? 'chip-muted'
                            : 'chip-blue'
                        "
                      >
                        {{ row.tax_mode === "tax_excluded" ? "未税" : "含税" }}
                      </span>
                    </td>
                    <td class="cell-right cell-num">
                      {{ formatQty(row.quantity) }}
                      <span v-if="row.unit" class="unit-mini">{{
                        row.unit
                      }}</span>
                    </td>
                    <td
                      v-if="rIdx === 0"
                      :rowspan="group.length"
                      class="cell-right cell-subtotal-qty cell-group-anchor"
                      :class="{ 'cell-last-col': !canViewPrice }"
                    >
                      {{ formatQty(totalQuantity(group)) }}
                      <span v-if="row.unit" class="unit-mini">{{
                        row.unit
                      }}</span>
                    </td>
                    <td v-if="canViewPrice" class="cell-right cell-num">
                      {{ formatPrecisionMoney(lineAmount(row)) }}
                    </td>
                    <td
                      v-if="canViewPrice && rIdx === 0"
                      :rowspan="group.length"
                      class="cell-right cell-subtotal-amount cell-group-anchor cell-last-col"
                    >
                      <div>¥{{ formatPrecisionMoney(totalAmount(group)) }}</div>
                      <div v-if="billableDiffers(group)" class="billable-sub">
                        开票池 ¥{{ formatPrecisionMoney(totalBillable(group)) }}
                      </div>
                    </td>
                  </tr>
                </tbody>
                <tfoot>
                  <tr class="summary-row">
                    <td class="cell-center summary-label">总计</td>
                    <td
                      :colspan="canViewPrice ? 8 : 6"
                      class="summary-words"
                    >
                      <span class="summary-count">
                        共 {{ orderCount }} 单 · {{ materialKindCount }} 种物料
                      </span>
                      <template v-if="canViewPrice">
                        <span class="summary-divider">｜</span>
                        <span class="summary-upper-label">大写金额：</span>
                        <span class="summary-upper-value">
                          人民币{{
                            amountToChineseUppercase(reportTotalAmount)
                          }}
                        </span>
                        <span class="summary-divider">｜</span>
                        <span class="summary-pool">
                          入开票池：¥{{
                            formatSummaryMoney(reportTotalBillable)
                          }}
                        </span>
                      </template>
                    </td>
                    <td colspan="2" class="cell-right summary-qty">
                      {{ unitSummaryText }}
                    </td>
                    <td
                      v-if="canViewPrice"
                      colspan="2"
                      class="cell-right summary-total"
                    >
                      ¥{{ formatSummaryMoney(reportTotalAmount) }}
                    </td>
                  </tr>
                </tfoot>
              </table>

              <!-- 视图 B：按单据汇总 -->
              <table v-else class="report-ledger">
                <thead>
                  <tr>
                    <th class="col-seq">序号</th>
                    <th class="col-code">入库单号</th>
                    <th class="col-date">入库日期</th>
                    <th class="col-partner">往来单位</th>
                    <th class="col-model">产品型号</th>
                    <th class="col-name">物料名称</th>
                    <th class="col-spec">规格尺寸</th>
                    <th v-if="canViewPrice" class="col-price">单价(元)</th>
                    <th v-if="canViewPrice" class="col-tax">计税</th>
                    <th class="col-qty">数量</th>
                    <th class="col-sub-qty">本单数量</th>
                    <th v-if="canViewPrice" class="col-amount">金额(元)</th>
                    <th v-if="canViewPrice" class="col-sub-amount">
                      本单金额(元)
                    </th>
                  </tr>
                </thead>
                <tbody
                  v-for="(group, gIdx) in orderGroups"
                  :key="group[0]?.code || gIdx"
                  :class="gIdx % 2 === 1 ? 'group-alt' : 'group-main'"
                >
                  <tr
                    v-for="(row, rIdx) in group"
                    :key="`${row.code}-${row.material_id}-${row.index}-${rIdx}`"
                    :class="{ 'group-last-row': rIdx === group.length - 1 }"
                  >
                    <td
                      v-if="rIdx === 0"
                      :rowspan="group.length"
                      class="cell-center cell-num cell-group-anchor"
                    >
                      {{ gIdx + 1 }}
                    </td>
                    <td
                      v-if="rIdx === 0"
                      :rowspan="group.length"
                      class="cell-center cell-code cell-code-strong cell-group-anchor"
                    >
                      <div>{{ row.code }}</div>
                      <div class="code-type-sub">{{ row.type }}</div>
                    </td>
                    <td
                      v-if="rIdx === 0"
                      :rowspan="group.length"
                      class="cell-center cell-num cell-group-anchor"
                    >
                      {{ DateFormat(row.receiving_date) }}
                    </td>
                    <td
                      v-if="rIdx === 0"
                      :rowspan="group.length"
                      class="cell-partner cell-group-anchor"
                    >
                      {{ row.partner_name || "-" }}
                    </td>
                    <td class="cell-model">{{ row.model || "-" }}</td>
                    <td class="cell-name">{{ row.name || "-" }}</td>
                    <td class="cell-spec">{{ row.specification || "-" }}</td>
                    <td
                      v-if="canViewPrice"
                      class="cell-right cell-num"
                      :class="{ 'cell-unpriced': Number(row.price || 0) <= 0 }"
                    >
                      <span>{{ formatPrecisionMoney(row.price) }}</span>
                      <span
                        v-if="Number(row.price || 0) <= 0"
                        class="unpriced-pill"
                      >
                        未定价
                      </span>
                    </td>
                    <td v-if="canViewPrice" class="cell-center">
                      <span
                        class="paper-chip-mini"
                        :class="
                          row.tax_mode === 'tax_excluded'
                            ? 'chip-muted'
                            : 'chip-blue'
                        "
                      >
                        {{ row.tax_mode === "tax_excluded" ? "未税" : "含税" }}
                      </span>
                    </td>
                    <td class="cell-right cell-num">
                      {{ formatQty(row.quantity) }}
                      <span v-if="row.unit" class="unit-mini">{{
                        row.unit
                      }}</span>
                    </td>
                    <td
                      v-if="rIdx === 0"
                      :rowspan="group.length"
                      class="cell-right cell-subtotal-qty cell-group-anchor"
                      :class="{ 'cell-last-col': !canViewPrice }"
                    >
                      {{ formatQty(totalQuantity(group)) }}
                    </td>
                    <td v-if="canViewPrice" class="cell-right cell-num">
                      {{ formatPrecisionMoney(lineAmount(row)) }}
                    </td>
                    <td
                      v-if="canViewPrice && rIdx === 0"
                      :rowspan="group.length"
                      class="cell-right cell-subtotal-amount cell-group-anchor cell-last-col"
                    >
                      <div>¥{{ formatPrecisionMoney(totalAmount(group)) }}</div>
                      <div v-if="billableDiffers(group)" class="billable-sub">
                        开票池 ¥{{ formatPrecisionMoney(totalBillable(group)) }}
                      </div>
                    </td>
                  </tr>
                </tbody>
                <tfoot>
                  <tr class="summary-row">
                    <td class="cell-center summary-label">总计</td>
                    <td
                      :colspan="canViewPrice ? 8 : 6"
                      class="summary-words"
                    >
                      <span class="summary-count">
                        共 {{ orderCount }} 单 · {{ materialKindCount }} 种物料
                      </span>
                      <template v-if="canViewPrice">
                        <span class="summary-divider">｜</span>
                        <span class="summary-upper-label">大写金额：</span>
                        <span class="summary-upper-value">
                          人民币{{
                            amountToChineseUppercase(reportTotalAmount)
                          }}
                        </span>
                        <span class="summary-divider">｜</span>
                        <span class="summary-pool">
                          入开票池：¥{{
                            formatSummaryMoney(reportTotalBillable)
                          }}
                        </span>
                      </template>
                    </td>
                    <td colspan="2" class="cell-right summary-qty">
                      {{ unitSummaryText }}
                    </td>
                    <td
                      v-if="canViewPrice"
                      colspan="2"
                      class="cell-right summary-total"
                    >
                      ¥{{ formatSummaryMoney(reportTotalAmount) }}
                    </td>
                  </tr>
                </tfoot>
              </table>
            </div>

            <!-- 底部签认栏 -->
            <footer class="voucher-sign-strip">
              <div class="sign-item">
                <span class="meta-label">制表单位：</span>
                <span class="meta-value">{{ reportCompanyTitle }}</span>
              </div>
              <div class="sign-item">
                <span class="meta-label">{{
                  isCustomerSide ? "客户核对签章：" : "供应商核对签章："
                }}</span>
                <span class="meta-value sign-blank">__________________</span>
              </div>
              <div class="sign-item">
                <span class="meta-label">制表日期：</span>
                <span class="meta-value meta-num">{{
                  DateFormat(beijingNowUnix())
                }}</span>
              </div>
            </footer>
          </div>
        </div>

        <!-- 右侧传统多联单竖排边注 -->
        <aside class="voucher-stub" aria-hidden="true">
          {{
            isCustomerSide
              ? "黄联 · 客户退货明细汇总对账单"
              : "黄联 · 供应商入库明细汇总对账单"
          }}
        </aside>
      </div>
    </article>
  </div>
</template>

<style scoped lang="scss">
.inbound-report-page {
  --voucher-paper: #fdf6d3;
  --voucher-paper-top: #fffceb;
  --voucher-paper-head: #f6e8a6;
  --voucher-paper-stripe: #f9efc0;
  --voucher-paper-hover: #fffbe6;
  --voucher-blue: #1b56a8;
  --voucher-blue-deep: #144080;
  --voucher-blue-line: #467bc2;
  --voucher-ink: #111827;
  --voucher-ink-muted: #3f4b5c;
  --voucher-stamp-red: #c62828;
  --voucher-stamp-green: #1e7e45;
}

.query-card {
  margin-bottom: 16px;
}

.query-form {
  display: flex;
  flex-wrap: wrap;
  gap: 0 14px;
  align-items: center;

  :deep(.el-form-item) {
    max-width: 100%;
    margin-right: 0;
    margin-bottom: 12px;
  }

  :deep(.el-radio-group) {
    flex-wrap: wrap;
    row-gap: 6px;
  }
}

/* 黄底蓝线黑字对账报表主纸张 */
.report-sheet {
  position: relative;
  overflow: hidden;
  color: var(--voucher-ink);
  background: linear-gradient(
    180deg,
    #fef9de 0%,
    var(--voucher-paper) 54%,
    #fbf0bd 100%
  );
  border: 1.5px solid var(--voucher-blue);
  border-radius: 3px;
  box-shadow:
    0 6px 18px rgb(27 86 168 / 10%),
    0 1px 3px rgb(17 24 39 / 8%);
}

.voucher-toolbar {
  display: flex;
  flex-wrap: wrap;
  gap: 8px 12px;
  align-items: center;
  justify-content: space-between;
  padding: 9px 18px;
  background-color: var(--voucher-paper-top);
  border-bottom: 1.5px dashed var(--voucher-blue-line);
}

.toolbar-left {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
  align-items: center;
}

.toolbar-note {
  font-size: 12px;
  color: var(--voucher-ink-muted);
}

.toolbar-right {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  align-items: center;
  margin-left: auto;
}

.voucher-body {
  display: flex;
  gap: 10px;
  align-items: stretch;
  padding: 16px 12px 18px 20px;
}

.voucher-main {
  flex: 1;
  min-width: 0;
}

.voucher-stub {
  display: flex;
  flex-shrink: 0;
  align-items: center;
  justify-content: center;
  width: 20px;
  padding-left: 4px;
  font-size: 11px;
  font-weight: 600;
  color: var(--voucher-blue);
  letter-spacing: 3px;
  user-select: none;
  border-left: 1px dotted rgb(27 86 168 / 35%);
  opacity: 0.78;
  writing-mode: vertical-rl;
  text-orientation: upright;
}

/* 对账单三列抬头 */
.voucher-masthead {
  display: grid;
  grid-template-columns: 1fr auto 1fr;
  gap: 12px;
  align-items: center;
  margin-bottom: 14px;
}

.masthead-left {
  display: flex;
  flex-direction: column;
  gap: 8px;
  align-items: flex-start;
}

.masthead-badges {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  align-items: center;
}

.paper-chip {
  display: inline-flex;
  align-items: center;
  padding: 2px 8px;
  font-size: 12px;
  font-weight: 600;
  line-height: 1.4;
  border-radius: 2px;
}

.paper-chip-blue {
  color: var(--voucher-blue-deep);
  background-color: rgb(27 86 168 / 8%);
  border: 1px solid rgb(27 86 168 / 42%);
}

.voucher-stamp {
  display: inline-flex;
  padding: 2px;
  user-select: none;
  border: 2px solid currentcolor;
  border-radius: 4px;
  opacity: 0.9;
  transform: rotate(-3deg);

  .stamp-inner {
    display: inline-block;
    padding: 2px 9px;
    font-family: "Songti SC", SimSun, STSong, "Microsoft YaHei", serif;
    font-size: 13px;
    font-weight: 700;
    line-height: 1.25;
    letter-spacing: 1.5px;
    border: 1px dashed currentcolor;
    border-radius: 2px;
  }

  &.stamp-verified {
    color: var(--voucher-stamp-green);
  }

  &.stamp-review {
    color: var(--voucher-stamp-red);
  }
}

.masthead-center {
  text-align: center;
}

.voucher-title {
  display: inline-block;
  padding: 0 0 5px 0.25em;
  margin: 0;
  font-family: "Songti SC", SimSun, STSong, "Noto Serif SC", "Microsoft YaHei", serif;
  font-size: 24px;
  font-weight: 700;
  line-height: 1.2;
  color: var(--voucher-blue-deep);
  letter-spacing: 0.25em;
  border-bottom: 3px double var(--voucher-blue);
}

.voucher-subtitle {
  margin-top: 6px;
  font-size: 13px;
  font-weight: 600;
  color: var(--voucher-blue);
  letter-spacing: 1px;
}

/* 右上角纸面核算小表 */
.masthead-right {
  display: flex;
  justify-content: flex-end;
}

.kpi-mini-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(112px, auto));
  background-color: rgb(255 252 235 / 82%);
  border: 1.5px solid var(--voucher-blue);
}

.kpi-cell {
  display: flex;
  flex-direction: column;
  gap: 2px;
  padding: 5px 10px;
  text-align: right;
  border-right: 1px solid var(--voucher-blue-line);
  border-bottom: 1px solid var(--voucher-blue-line);

  &:nth-child(2n) {
    border-right: none;
  }

  &:nth-child(n + 3) {
    border-bottom: none;
  }
}

.kpi-cell-amount {
  background-color: rgb(246 232 166 / 58%);
}

.kpi-cell-pool {
  background-color: rgb(27 86 168 / 6%);
}

.kpi-label {
  font-size: 11px;
  font-weight: 600;
  color: var(--voucher-blue-deep);
}

.kpi-val {
  font-size: 16px;
  font-weight: 700;
  font-variant-numeric: tabular-nums;
  line-height: 1.25;
  color: var(--voucher-ink);
  white-space: nowrap;

  small {
    margin-left: 2px;
    font-size: 11px;
    font-weight: 600;
    color: var(--voucher-ink-muted);
  }
}

.kpi-val-red {
  color: var(--voucher-stamp-red);
}

.kpi-val-blue {
  color: var(--voucher-blue-deep);
}

/* 蓝线主票据框 */
.voucher-frame {
  background-color: rgb(255 253 238 / 45%);
  border: 2px solid var(--voucher-blue);
}

.voucher-meta-grid {
  display: grid;
  grid-template-columns: minmax(250px, 1.6fr) minmax(220px, 1.2fr) minmax(220px, 1.2fr);
}

.meta-cell {
  display: flex;
  flex-wrap: wrap;
  gap: 2px 4px;
  align-items: baseline;
  padding: 8px 11px;
  font-size: 14px;
  line-height: 1.45;
  border-right: 1px solid var(--voucher-blue-line);
  border-bottom: 1px solid var(--voucher-blue-line);

  &:nth-child(3n) {
    border-right: none;
  }
}

.meta-label {
  flex-shrink: 0;
  font-size: 13px;
  font-weight: 600;
  color: var(--voucher-blue-deep);
}

.meta-value {
  color: var(--voucher-ink);
  overflow-wrap: anywhere;
}

.meta-value-strong {
  font-size: 15px;
  font-weight: 700;
}

.meta-num {
  font-weight: 600;
  font-variant-numeric: tabular-nums;
}

.report-empty-panel {
  padding: 36px 16px;
  background-color: rgb(255 252 235 / 60%);
}

/* 统一蓝线黑字对账明细表 */
.voucher-table-wrap {
  width: 100%;
  max-height: 68vh;
  overflow: auto;

  &::-webkit-scrollbar {
    width: 0;
    height: 8px;
  }

  &::-webkit-scrollbar-track {
    background-color: var(--voucher-paper);
  }

  &::-webkit-scrollbar-thumb {
    background-color: rgb(27 86 168 / 32%);
    border-radius: 4px;
  }

  &::-webkit-scrollbar-thumb:hover {
    background-color: rgb(27 86 168 / 55%);
  }

  @supports not selector(::-webkit-scrollbar) {
    scrollbar-width: none;
  }
}

.report-ledger {
  width: 100%;
  font-size: 13.5px;
  color: var(--voucher-ink);
  table-layout: auto;
  border-spacing: 0;
  border-collapse: separate;

  th,
  td {
    padding: 7px 8px;
    line-height: 1.4;
    vertical-align: middle;
    border-right: 1px solid var(--voucher-blue-line);
    border-bottom: 1px solid var(--voucher-blue-line);
  }

  thead tr th:last-child,
  tbody td.cell-last-col,
  tfoot tr.summary-row td:last-child {
    border-right: none;
  }

  thead tr th {
    position: sticky;
    top: 0;
    z-index: 3;
    font-size: 12.5px;
    font-weight: 700;
    color: var(--voucher-blue-deep);
    text-align: center;
    letter-spacing: 0.4px;
    white-space: nowrap;
    background-color: var(--voucher-paper-head);
    border-top: none;
    border-bottom: 1.5px solid var(--voucher-blue);
    box-shadow: 0 -2px 0 var(--voucher-paper-head);
  }

  tbody.group-main tr {
    background-color: rgb(254 248 214 / 78%);
  }

  tbody.group-alt tr {
    background-color: var(--voucher-paper-stripe);
  }

  tbody tr:hover {
    background-color: var(--voucher-paper-hover);
  }

  tbody tr.group-last-row td,
  tbody td.cell-group-anchor {
    border-bottom: 1.5px solid var(--voucher-blue);
  }

  tbody:last-of-type tr.group-last-row td,
  tbody:last-of-type td.cell-group-anchor {
    border-bottom: none;
  }

  .col-seq {
    width: 46px;
  }

  .col-model {
    min-width: 126px;
  }

  .col-name {
    min-width: 102px;
  }

  .col-spec {
    min-width: 112px;
  }

  .col-date {
    min-width: 98px;
  }

  .col-code {
    min-width: 138px;
  }

  .col-partner {
    min-width: 122px;
  }

  .col-price {
    min-width: 88px;
  }

  .col-tax {
    width: 58px;
  }

  .col-qty,
  .col-sub-qty {
    min-width: 80px;
  }

  .col-amount,
  .col-sub-amount {
    min-width: 100px;
  }

  .cell-center {
    text-align: center;
  }

  .cell-right {
    text-align: right;
  }

  .cell-num {
    font-variant-numeric: tabular-nums;
    white-space: nowrap;
  }

  .cell-model {
    font-family: Consolas, "Microsoft YaHei", monospace;
    font-weight: 700;
    color: var(--voucher-ink);
  }

  .cell-name {
    font-weight: 600;
    color: var(--voucher-ink);
  }

  .cell-spec {
    color: #1f2937;
  }

  .cell-partner {
    color: var(--voucher-ink);
    overflow-wrap: anywhere;
  }

  .cell-code {
    font-family: Consolas, SFMono-Regular, monospace;
    font-size: 12.5px;
    color: var(--voucher-ink);
    white-space: nowrap;
  }

  .cell-code-strong {
    font-weight: 700;
    color: var(--voucher-stamp-red);
  }

  .code-type-sub {
    margin-top: 2px;
    font-family: "Microsoft YaHei", sans-serif;
    font-size: 11px;
    font-weight: 600;
    color: var(--voucher-blue-deep);
  }

  .paper-chip-mini {
    display: inline-block;
    padding: 0 5px;
    font-size: 11px;
    font-weight: 600;
    line-height: 1.5;
    border-radius: 2px;
    white-space: nowrap;
  }

  .chip-blue {
    color: var(--voucher-blue-deep);
    background-color: rgb(27 86 168 / 8%);
    border: 1px solid rgb(27 86 168 / 38%);
  }

  .chip-muted {
    color: var(--voucher-ink-muted);
    background-color: rgb(17 24 39 / 6%);
    border: 1px solid rgb(17 24 39 / 22%);
  }

  .unit-mini {
    margin-left: 2px;
    font-size: 11px;
    font-weight: 500;
    color: var(--voucher-ink-muted);
  }

  .cell-subtotal-qty {
    font-size: 14px;
    font-weight: 700;
    font-variant-numeric: tabular-nums;
    color: var(--voucher-blue-deep);
    white-space: nowrap;
  }

  .cell-subtotal-amount {
    font-size: 14px;
    font-weight: 700;
    font-variant-numeric: tabular-nums;
    color: var(--voucher-ink);
    white-space: nowrap;
  }

  .billable-sub {
    margin-top: 2px;
    font-size: 11px;
    font-weight: 600;
    color: var(--voucher-blue-deep);
  }

  .cell-unpriced {
    font-weight: 700;
    color: var(--voucher-stamp-red);
    background-color: rgb(198 40 40 / 8%);
  }

  .unpriced-pill {
    display: inline-block;
    padding: 0 4px;
    margin-left: 4px;
    font-size: 10.5px;
    font-weight: 700;
    color: var(--voucher-stamp-red);
    background-color: #fff5f5;
    border: 1px solid rgb(198 40 40 / 55%);
    border-radius: 2px;
  }

  tfoot tr.summary-row td {
    position: sticky;
    bottom: 0;
    z-index: 3;
    padding: 9px 10px;
    background-color: var(--voucher-paper-head);
    border-top: 2px solid var(--voucher-blue);
    border-bottom: none;
    box-shadow: 0 2px 0 var(--voucher-paper-head);
  }

  .summary-label {
    font-weight: 700;
    color: var(--voucher-blue-deep);
    letter-spacing: 2px;
  }

  .summary-words {
    font-size: 13.5px;
    color: var(--voucher-ink);
  }

  .summary-count {
    font-weight: 700;
    color: var(--voucher-blue-deep);
  }

  .summary-divider {
    margin: 0 6px;
    color: var(--voucher-blue-line);
  }

  .summary-upper-label {
    font-size: 12.5px;
    font-weight: 600;
    color: var(--voucher-blue-deep);
  }

  .summary-upper-value {
    font-family: "Songti SC", SimSun, STSong, "Microsoft YaHei", serif;
    font-size: 14.5px;
    font-weight: 700;
    color: var(--voucher-ink);
    letter-spacing: 0.5px;
  }

  .summary-pool {
    font-size: 13px;
    font-weight: 700;
    font-variant-numeric: tabular-nums;
    color: var(--voucher-blue-deep);
  }

  .summary-qty {
    font-size: 14px;
    font-weight: 700;
    font-variant-numeric: tabular-nums;
    color: var(--voucher-ink);
    white-space: nowrap;
  }

  .summary-total {
    font-size: 15.5px;
    font-weight: 700;
    font-variant-numeric: tabular-nums;
    color: var(--voucher-stamp-red);
    white-space: nowrap;
  }
}

.voucher-sign-strip {
  position: relative;
  z-index: 4;
  display: grid;
  grid-template-columns: repeat(3, minmax(160px, 1fr));
  padding: 8px 11px;
  font-size: 13px;
  background-color: rgb(246 232 166 / 38%);
  border-top: 1.5px solid var(--voucher-blue);
}

.sign-item {
  display: flex;
  gap: 4px;
  align-items: baseline;
}

.sign-blank {
  color: var(--voucher-blue-line);
  letter-spacing: 1px;
}

@media (width <= 1120px) {
  .voucher-masthead {
    grid-template-columns: 1fr;
    text-align: center;
  }

  .masthead-left,
  .masthead-right {
    align-items: center;
    justify-content: center;
  }

  .voucher-meta-grid,
  .voucher-sign-strip {
    grid-template-columns: 1fr;
  }

  .meta-cell {
    border-right: none;
  }

  .voucher-stub {
    display: none;
  }

  .voucher-body {
    padding: 14px;
  }
}
</style>
