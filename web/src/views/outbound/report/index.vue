<script setup lang="ts">
import { computed, ref } from "vue";
import dayjs from "dayjs";
import { ElMessage } from "element-plus";
import NP from "number-precision";
import type { Workbook, Worksheet } from "exceljs";
import CustomerPageItem from "@/components/Customer/CustomerPageItem.vue";
import type {
  OutboundOrderRecord,
  OutboundOrderSummaryRequest,
} from "@/api/outbound/types.ts";
import type { Customer } from "@/api/customer/types.ts";
import type { OperatingEntityOption } from "@/api/operating_entity/types.ts";
import { reqOutboundOrderSummary } from "@/api/outbound";
import { reqCustomerList } from "@/api/customer";
import { useUserStore } from "@/store/modules/user.ts";
import {
  DateFormat,
  beijingEndOfDayUnix,
  beijingNowUnix,
  beijingSubtractMonthsStartUnix,
} from "@/utils/time.ts";
import { amountToChineseUppercase } from "@/utils/rmb.ts";

defineOptions({ name: "OutboundReportView" });

type ViewMode = "material" | "order";

const userStore = useUserStore();
const form = ref<OutboundOrderSummaryRequest>({
  customer_id: "",
  operating_entity_id: "",
  start_date: beijingSubtractMonthsStartUnix(1),
  end_date: beijingEndOfDayUnix(),
});
const customerName = ref<string>("");
const selectedCustomerEntityName = ref<string>("");
const selectedFilterEntityName = ref<string>("");
const searchedEntityName = ref<string>("");
const searchedForm = ref<OutboundOrderSummaryRequest>({ ...form.value });
const searchedCustomerName = ref<string>("");
const customerNameMap = ref<Map<string, string>>(new Map<string, string>());
const customerEntityNameMap = ref<Map<string, string>>(new Map<string, string>());
const loading = ref(false);
const hasSearched = ref(false);
const viewMode = ref<ViewMode>("material");
let searchSeq = 0;

const disabledDate = (time: Date) => time.getTime() > Date.now();

const shortcuts = [
  {
    text: "今天",
    value: () => new Date(),
  },
  {
    text: "昨天",
    value: () => dayjs().subtract(1, "day").toDate(),
  },
  {
    text: "本周一",
    value: () =>
      dayjs()
        .subtract((dayjs().day() + 6) % 7, "day")
        .startOf("day")
        .toDate(),
  },
  {
    text: "本月初",
    value: () => dayjs().startOf("month").toDate(),
  },
  {
    text: "上月初",
    value: () => dayjs().subtract(1, "month").startOf("month").toDate(),
  },
  {
    text: "上月末",
    value: () => dayjs().subtract(1, "month").endOf("month").toDate(),
  },
];

// 原始出库明细列表
const list = ref<OutboundOrderRecord[]>([]);

const amount = (row: OutboundOrderRecord): number =>
  NP.strip(NP.times(Number(row.quantity || 0), Number(row.price || 0)));

const totalQuantity = (rows: OutboundOrderRecord[]): number =>
  NP.strip(
    rows.reduce((acc, row) => NP.plus(acc, Number(row.quantity || 0)), 0),
  );

const totalAmount = (rows: OutboundOrderRecord[]): number =>
  NP.strip(rows.reduce((acc, row) => NP.plus(acc, amount(row)), 0));

const compareRecord = (a: OutboundOrderRecord, b: OutboundOrderRecord) =>
  (a.receipt_date || Number.MAX_SAFE_INTEGER) -
    (b.receipt_date || Number.MAX_SAFE_INTEGER) ||
  a.order_code.localeCompare(b.order_code) ||
  a.index - b.index;

const groupBy = (
  rows: OutboundOrderRecord[],
  keyGetter: (row: OutboundOrderRecord) => string,
) => {
  const groupMap = new Map<string, OutboundOrderRecord[]>();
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

// 按物料分组（型号 -> 名称 -> 规格排序，组内按签收日期/单号排序）
const materialGroups = computed<OutboundOrderRecord[][]>(() =>
  groupBy([...list.value], (row) => row.material_id)
    .map((group) => [...group].sort(compareRecord))
    .sort(
      (a, b) =>
        (a[0].model || "").localeCompare(b[0].model || "") ||
        (a[0].name || "").localeCompare(b[0].name || "") ||
        (a[0].specification || "").localeCompare(b[0].specification || ""),
    ),
);

// 按单据分组（按签收日期 -> 单号排序，组内按原行号排序）
const orderGroups = computed<OutboundOrderRecord[][]>(() => {
  const sortedRows = [...list.value].sort(compareRecord);
  return groupBy(sortedRows, (row) => row.order_code || row.code).map((group) =>
    [...group].sort(compareRecord),
  );
});

const orderCount = computed(() => orderGroups.value.length);
const materialKindCount = computed(() => materialGroups.value.length);
const reportTotalQuantity = computed(() => totalQuantity(list.value));
const reportTotalAmount = computed(() => totalAmount(list.value));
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

const handleCustomerChange = (customer?: Customer) => {
  customerName.value = customer?.name || "";
  selectedCustomerEntityName.value = (customer?.operating_entity_name || "").trim();
  if (customer?.id && customer.name) {
    customerNameMap.value.set(customer.id, customer.name);
    if (customer.operating_entity_name) {
      customerEntityNameMap.value.set(customer.id, customer.operating_entity_name.trim());
    }
  }
};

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
  const cusEntity =
    customerEntityNameMap.value.get(searchedForm.value.customer_id) ||
    selectedCustomerEntityName.value;
  if (cusEntity) return cusEntity;
  return (userStore.account?.company_name || "").trim() || "诸城市双喜机械有限公司";
});

const resolveCustomerName = async (customerId: string) => {
  if (!customerId) return "";
  const cachedName = customerNameMap.value.get(customerId);
  if (cachedName) return cachedName;

  const res = await reqCustomerList();
  if (res.code !== 200) {
    ElMessage.error(res.msg);
    return "";
  }
  res.data.list.forEach((customer) => {
    customerNameMap.value.set(customer.id, customer.name);
    if (customer.operating_entity_name) {
      customerEntityNameMap.value.set(customer.id, customer.operating_entity_name.trim());
    }
  });
  return customerNameMap.value.get(customerId) || "";
};

const buildReportTitle = () =>
  `${reportCompanyTitle.value}（${DateFormat(searchedForm.value.start_date)} 至 ${DateFormat(searchedForm.value.end_date)}）`;

const buildFileName = (type: string) =>
  `出库报表-${searchedCustomerName.value ? `${searchedCustomerName.value}-` : ""}${type}-${DateFormat(searchedForm.value.start_date)}-${DateFormat(searchedForm.value.end_date)}.xlsx`;

type ExportColumn = {
  header: string;
  width: number;
};

const exportColumns: ExportColumn[] = [
  { header: "序号", width: 8 },
  { header: "产品型号", width: 24 },
  { header: "名称", width: 18 },
  { header: "规格", width: 24 },
  { header: "签收日期", width: 14 },
  { header: "出库单编号", width: 20 },
  { header: "单价", width: 12 },
  { header: "数量", width: 12 },
  { header: "总数量", width: 12 },
  { header: "金额", width: 14 },
  { header: "总金额", width: 14 },
];

const createWorksheet = async (sheetName: string) => {
  const { default: ExcelJS } = await import("exceljs");
  const workbook = new ExcelJS.Workbook();
  const worksheet = workbook.addWorksheet(sheetName);

  workbook.creator = "zhengshi-wms";
  worksheet.properties.defaultRowHeight = 22;
  exportColumns.forEach((column, index) => {
    worksheet.getColumn(index + 1).width = column.width;
  });

  worksheet.mergeCells(1, 1, 1, exportColumns.length);
  worksheet.mergeCells(2, 1, 2, exportColumns.length);
  worksheet.getCell(1, 1).value = buildReportTitle();
  worksheet.getCell(2, 1).value =
    `客户：${searchedCustomerName.value || "全部客户"}`;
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

  worksheet.addRow(exportColumns.map((column) => column.header));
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

const appendExcelGrandTotal = (worksheet: Worksheet) => {
  const rowIndex = worksheet.rowCount + 1;
  worksheet.addRow([
    "总计",
    `共 ${orderCount.value} 单 · ${materialKindCount.value} 种物料 · 大写：人民币${amountToChineseUppercase(reportTotalAmount.value)}`,
    "",
    "",
    "",
    "",
    "",
    "",
    reportTotalQuantity.value,
    "",
    reportTotalAmount.value,
  ]);
  worksheet.mergeCells(rowIndex, 2, rowIndex, 8);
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
  row.getCell(9).numFmt = "#,##0.###";
  row.getCell(11).numFmt = "#,##0.00";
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
    row.getCell(7).numFmt = "#,##0.000";
    row.getCell(8).numFmt = "#,##0.###";
    row.getCell(9).numFmt = "#,##0.###";
    row.getCell(10).numFmt = "#,##0.000";
    row.getCell(11).numFmt = "#,##0.000";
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
    ElMessage.warning("暂无可导出数据");
    return false;
  }
  return true;
};

const exportByOrder = async () => {
  if (!ensureExportable()) return;

  const { workbook, worksheet } = await createWorksheet("按单据导出");
  orderGroups.value.forEach((group, groupIndex) => {
    const startRow = worksheet.rowCount + 1;
    const groupTotalQuantity = totalQuantity(group);
    const groupTotalAmount = totalAmount(group);

    group.forEach((row) => {
      worksheet.addRow([
        groupIndex + 1,
        row.model,
        row.name,
        row.specification,
        DateFormat(row.receipt_date),
        row.order_code,
        row.price,
        row.quantity,
        groupTotalQuantity,
        amount(row),
        groupTotalAmount,
      ]);
    });
    mergeGroupCells(worksheet, startRow, worksheet.rowCount, [1, 5, 6, 9, 11]);
  });

  const lastDataRow = worksheet.rowCount;
  styleDataRows(worksheet, lastDataRow);
  appendExcelGrandTotal(worksheet);
  await saveWorkbook(workbook, buildFileName("按单据"));
};

const exportByMaterial = async () => {
  if (!ensureExportable()) return;

  const { workbook, worksheet } = await createWorksheet("按物料导出");
  materialGroups.value.forEach((group, groupIndex) => {
    const startRow = worksheet.rowCount + 1;
    const groupTotalQuantity = totalQuantity(group);
    const groupTotalAmount = totalAmount(group);

    group.forEach((row) => {
      worksheet.addRow([
        groupIndex + 1,
        row.model,
        row.name,
        row.specification,
        DateFormat(row.receipt_date),
        row.order_code,
        row.price,
        row.quantity,
        groupTotalQuantity,
        amount(row),
        groupTotalAmount,
      ]);
    });
    mergeGroupCells(
      worksheet,
      startRow,
      worksheet.rowCount,
      [1, 2, 3, 4, 9, 11],
    );
  });

  const lastDataRow = worksheet.rowCount;
  styleDataRows(worksheet, lastDataRow);
  appendExcelGrandTotal(worksheet);
  await saveWorkbook(workbook, buildFileName("按物料"));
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
  const headHtml = isMaterial
    ? `<tr>
        <th style="width:4%">序</th>
        <th style="width:13%">产品型号</th>
        <th style="width:11%">物料名称</th>
        <th style="width:12%">规格</th>
        <th style="width:8%">出库日期</th>
        <th style="width:8%">签收日期</th>
        <th style="width:12%">出库单号</th>
        <th style="width:7%">单价</th>
        <th style="width:6%">数量</th>
        <th style="width:6%">小计数量</th>
        <th style="width:6.5%">金额</th>
        <th style="width:6.5%">小计金额</th>
      </tr>`
    : `<tr>
        <th style="width:4%">序</th>
        <th style="width:12%">出库单号</th>
        <th style="width:8%">出库日期</th>
        <th style="width:8%">签收日期</th>
        <th style="width:13%">产品型号</th>
        <th style="width:11%">物料名称</th>
        <th style="width:12%">规格</th>
        <th style="width:7%">单价</th>
        <th style="width:6%">数量</th>
        <th style="width:6%">本单数量</th>
        <th style="width:6.5%">金额</th>
        <th style="width:6.5%">本单金额</th>
      </tr>`;

  const groups = isMaterial ? materialGroups.value : orderGroups.value;
  const bodyHtml = groups
    .map((group, gIdx) => {
      const gQty = totalQuantity(group);
      const gAmt = totalAmount(group);
      const len = group.length;
      return group
        .map((row, rIdx) => {
          const isFirst = rIdx === 0;
          const rowClass = rIdx === len - 1 ? "group-end" : "";
          if (isMaterial) {
            return `<tr class="${rowClass}">
              ${isFirst ? `<td class="c" rowspan="${len}">${gIdx + 1}</td>` : ""}
              ${isFirst ? `<td class="b" rowspan="${len}">${escapeHtml(row.model)}</td>` : ""}
              ${isFirst ? `<td rowspan="${len}">${escapeHtml(row.name)}</td>` : ""}
              ${isFirst ? `<td rowspan="${len}">${escapeHtml(row.specification)}</td>` : ""}
              <td class="c">${escapeHtml(DateFormat(row.departure_date))}</td>
              <td class="c">${escapeHtml(DateFormat(row.receipt_date))}</td>
              <td class="c">${escapeHtml(row.order_code)}</td>
              <td class="r">${escapeHtml(formatPrecisionMoney(row.price))}</td>
              <td class="r">${escapeHtml(formatQty(row.quantity))}</td>
              ${isFirst ? `<td class="r b" rowspan="${len}">${escapeHtml(formatQty(gQty))}</td>` : ""}
              <td class="r">${escapeHtml(formatPrecisionMoney(amount(row)))}</td>
              ${isFirst ? `<td class="r b" rowspan="${len}">¥${escapeHtml(formatPrecisionMoney(gAmt))}</td>` : ""}
            </tr>`;
          }
          return `<tr class="${rowClass}">
            ${isFirst ? `<td class="c" rowspan="${len}">${gIdx + 1}</td>` : ""}
            ${isFirst ? `<td class="c b" rowspan="${len}">${escapeHtml(row.order_code)}</td>` : ""}
            ${isFirst ? `<td class="c" rowspan="${len}">${escapeHtml(DateFormat(row.departure_date))}</td>` : ""}
            ${isFirst ? `<td class="c" rowspan="${len}">${escapeHtml(DateFormat(row.receipt_date))}</td>` : ""}
            <td class="b">${escapeHtml(row.model)}</td>
            <td>${escapeHtml(row.name)}</td>
            <td>${escapeHtml(row.specification)}</td>
            <td class="r">${escapeHtml(formatPrecisionMoney(row.price))}</td>
            <td class="r">${escapeHtml(formatQty(row.quantity))}</td>
            ${isFirst ? `<td class="r b" rowspan="${len}">${escapeHtml(formatQty(gQty))}</td>` : ""}
            <td class="r">${escapeHtml(formatPrecisionMoney(amount(row)))}</td>
            ${isFirst ? `<td class="r b" rowspan="${len}">¥${escapeHtml(formatPrecisionMoney(gAmt))}</td>` : ""}
          </tr>`;
        })
        .join("");
    })
    .join("");

  const html = `<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8" />
<title>出库对账汇总表-${escapeHtml(searchedCustomerName.value)}</title>
<style>
  @page { size: A4 landscape; margin: 8mm 10mm; }
  * { box-sizing: border-box; -webkit-print-color-adjust: exact; print-color-adjust: exact; }
  body { margin: 0; color: #111827; background: #fff; font-family: "Microsoft YaHei", "SimSun", sans-serif; font-size: 11px; line-height: 1.35; }
  .head { text-align: center; margin-bottom: 8px; }
  .title { font-size: 18px; font-weight: 700; letter-spacing: 4px; border-bottom: 2px double #111827; display: inline-block; padding-bottom: 2px; }
  .sub { margin-top: 4px; font-size: 12px; }
  .meta { display: flex; justify-content: space-between; margin: 8px 0 6px; font-size: 11.5px; }
  table { width: 100%; border-collapse: collapse; table-layout: fixed; }
  thead { display: table-header-group; }
  tr { page-break-inside: avoid; }
  th, td { border: 1px solid #374151; padding: 3px 4px; word-break: break-all; }
  th { background: #f3f4f6; text-align: center; font-weight: 700; }
  .group-end td { border-bottom: 1.5px solid #111827; }
  .c { text-align: center; }
  .r { text-align: right; font-variant-numeric: tabular-nums; }
  .b { font-weight: 700; }
  .total-row td { background: #f3f4f6; font-weight: 700; border-top: 1.5px solid #111827; padding: 5px 4px; }
  .foot { display: flex; justify-content: space-between; margin-top: 12px; font-size: 11.5px; }
</style>
</head>
<body>
  <div class="head">
    <div class="title">${escapeHtml(reportCompanyTitle.value)}</div>
    <div class="sub">客户出库明细汇总对账表（${isMaterial ? "按物料汇总" : "按单据汇总"}）</div>
  </div>
  <div class="meta">
    <span><b>对账客户：</b>${escapeHtml(searchedCustomerName.value || "-")}</span>
    <span><b>对账周期：</b>${escapeHtml(DateFormat(searchedForm.value.start_date))} 至 ${escapeHtml(DateFormat(searchedForm.value.end_date))}</span>
    <span><b>统计汇总：</b>${orderCount.value} 单 / ${materialKindCount.value} 种物料 / ${list.value.length} 条明细</span>
  </div>
  <table>
    <thead>${headHtml}</thead>
    <tbody>${bodyHtml}</tbody>
    <tfoot>
      <tr class="total-row">
        <td class="c">总计</td>
        <td colspan="7">大写金额：人民币${escapeHtml(amountToChineseUppercase(reportTotalAmount.value))}</td>
        <td class="r" colspan="2">${escapeHtml(unitSummaryText.value)}</td>
        <td class="r" colspan="2">¥${escapeHtml(formatSummaryMoney(reportTotalAmount.value))}</td>
      </tr>
    </tfoot>
  </table>
  <div class="foot">
    <span>制表单位：${escapeHtml(reportCompanyTitle.value)}</span>
    <span>客户确认（签字/盖章）：______________________</span>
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

// 查询
const handleSearch = async () => {
  const queryForm = { ...form.value };
  if (!queryForm.customer_id) {
    ElMessage.warning("请选择客户");
    return;
  }
  if (!queryForm.start_date || !queryForm.end_date) {
    ElMessage.warning("请选择起止日期");
    return;
  }
  if (queryForm.start_date > queryForm.end_date) {
    ElMessage.warning("起始日期不能晚于截止日期");
    return;
  }

  const seq = ++searchSeq;
  loading.value = true;
  list.value = [];

  try {
    const res = await reqOutboundOrderSummary(queryForm);
    if (seq !== searchSeq) return;
    if (res.code === 200) {
      searchedForm.value = queryForm;
      searchedEntityName.value = queryForm.operating_entity_id
        ? selectedFilterEntityName.value
        : "";
      searchedCustomerName.value = await resolveCustomerName(
        queryForm.customer_id,
      );
      if (seq !== searchSeq) return;
      list.value = res.data || [];
      hasSearched.value = true;
    } else {
      list.value = [];
      if (res.code !== 401) ElMessage.error(res.msg);
    }
  } finally {
    if (seq === searchSeq) {
      loading.value = false;
    }
  }
};
</script>

<template>
  <div class="outbound-report-page">
    <!-- 顶部查询与导出栏 -->
    <el-card shadow="never" class="query-card">
      <el-form
        :model="form"
        inline
        size="default"
        class="query-form"
        @submit.prevent="handleSearch"
      >
        <CustomerPageItem :form="form" @change="handleCustomerChange" />
        <el-form-item label="我方主体" prop="operating_entity_id">
          <OperatingEntitySelect
            v-model="form.operating_entity_id"
            status="all"
            placeholder="全部经营主体"
            width="190px"
            @change="handleEntityFilterChange"
          />
        </el-form-item>
        <el-form-item label="起始日期" prop="start_date">
          <el-date-picker
            v-model.number="form.start_date"
            type="date"
            placeholder="请选择起始日期"
            value-format="X"
            :disabled-date="disabledDate"
            :shortcuts="shortcuts"
            style="width: 160px"
          />
        </el-form-item>
        <el-form-item label="截止日期" prop="end_date">
          <el-date-picker
            v-model.number="form.end_date"
            type="date"
            placeholder="请选择截止日期"
            value-format="X"
            :disabled-date="disabledDate"
            :shortcuts="shortcuts"
            style="width: 160px"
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

    <!-- 经典黄底蓝线黑字 · 客户出库汇总对账表 -->
    <article v-loading="loading" class="report-sheet">
      <!-- 顶部虚线撕边工具条 -->
      <div class="voucher-toolbar">
        <div class="toolbar-left">
          <el-radio-group v-model="viewMode" size="small">
            <el-radio-button value="material">按物料汇总</el-radio-button>
            <el-radio-button value="order">按单据汇总</el-radio-button>
          </el-radio-group>
          <el-tag
            v-if="unpricedLineCount > 0"
            size="small"
            type="danger"
            effect="dark"
          >
            含 {{ unpricedLineCount }} 笔未定价明细，建议核价补全后再对账
          </el-tag>
          <span v-else-if="hasSearched && list.length > 0" class="toolbar-note">
            当前展示口径：按客户签收自然日（北京时间）统计，列线已全局对齐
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
            @click="viewMode === 'material' ? exportByMaterial() : exportByOrder()"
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
                <span class="paper-chip paper-chip-blue">客户月度对账联</span>
                <span class="paper-chip paper-chip-blue">
                  {{ viewMode === "material" ? "按物料汇总" : "按单据汇总" }}
                </span>
              </div>
              <div
                v-if="hasSearched && list.length > 0"
                class="voucher-stamp"
                :class="unpricedLineCount > 0 ? 'stamp-review' : 'stamp-verified'"
              >
                <span class="stamp-inner">
                  {{
                    unpricedLineCount > 0
                      ? `待补价 · ${unpricedLineCount} 项`
                      : `已核汇总 · ${orderCount} 单`
                  }}
                </span>
              </div>
            </div>

            <div class="masthead-center">
              <h2 class="voucher-title">{{ reportCompanyTitle }}</h2>
              <div class="voucher-subtitle">
                客户出库明细汇总对账表（{{
                  DateFormat(
                    hasSearched ? searchedForm.start_date : form.start_date,
                  )
                }}
                至
                {{
                  DateFormat(
                    hasSearched ? searchedForm.end_date : form.end_date,
                  )
                }}）
              </div>
            </div>

            <!-- 纸面右上角紧凑统计核算框（替代突兀的亮蓝横幅） -->
            <div class="masthead-right">
              <div class="kpi-mini-grid">
                <div class="kpi-cell">
                  <span class="kpi-label">出库单数</span>
                  <span class="kpi-val">{{ orderCount }}<small>单</small></span>
                </div>
                <div class="kpi-cell">
                  <span class="kpi-label">物料种数</span>
                  <span class="kpi-val"
                    >{{ materialKindCount }}<small>种</small></span
                  >
                </div>
                <div class="kpi-cell">
                  <span class="kpi-label">合计数量</span>
                  <span class="kpi-val">{{ formatQty(reportTotalQuantity) }}</span>
                </div>
                <div class="kpi-cell kpi-cell-amount">
                  <span class="kpi-label">对账总金额</span>
                  <span class="kpi-val kpi-val-red"
                    >¥{{ formatSummaryMoney(reportTotalAmount) }}</span
                  >
                </div>
              </div>
            </div>
          </header>

          <!-- 蓝线主表框 -->
          <div class="voucher-frame">
            <div class="voucher-meta-grid">
              <div class="meta-cell meta-cell-customer">
                <span class="meta-label">对账客户（购货单位）：</span>
                <span class="meta-value meta-value-strong">
                  {{
                    hasSearched
                      ? searchedCustomerName || "未指定客户"
                      : customerName || "请先在上方选择客户"
                  }}
                </span>
              </div>
              <div class="meta-cell">
                <span class="meta-label">统计周期（签收日）：</span>
                <span class="meta-value meta-num">
                  {{
                    DateFormat(
                      hasSearched ? searchedForm.start_date : form.start_date,
                    )
                  }}
                  至
                  {{
                    DateFormat(
                      hasSearched ? searchedForm.end_date : form.end_date,
                    )
                  }}
                </span>
              </div>
              <div class="meta-cell">
                <span class="meta-label">明细统计：</span>
                <span class="meta-value meta-num">
                  {{ orderCount }} 单 / {{ materialKindCount }} 种 /
                  {{ list.length }} 条
                </span>
              </div>
            </div>

            <!-- 未查询 / 空结果引导 -->
            <div v-if="!hasSearched" class="report-empty-panel">
              <el-empty description="请选择客户与对账起止日期，点击「生成对账表」查看出库汇总" />
            </div>
            <div v-else-if="list.length === 0" class="report-empty-panel">
              <el-empty
                :description="`「${searchedCustomerName || '所选客户'}」在 ${DateFormat(searchedForm.start_date)} 至 ${DateFormat(searchedForm.end_date)} 期间暂无已签收出库记录`"
              />
            </div>

            <!-- 统一单一表格（彻底解决旧版分组表列宽错位问题） -->
            <div v-else class="voucher-table-wrap">
              <!-- 视图 A：按物料汇总 -->
              <table v-if="viewMode === 'material'" class="report-ledger">
                <thead>
                  <tr>
                    <th class="col-seq">序号</th>
                    <th class="col-model">产品型号</th>
                    <th class="col-name">物料名称</th>
                    <th class="col-spec">规格尺寸</th>
                    <th class="col-date">出库日期</th>
                    <th class="col-date">签收日期</th>
                    <th class="col-code">出库单编号</th>
                    <th class="col-price">单价(元)</th>
                    <th class="col-qty">数量</th>
                    <th class="col-sub-qty">小计数量</th>
                    <th class="col-amount">金额(元)</th>
                    <th class="col-sub-amount">小计金额(元)</th>
                  </tr>
                </thead>
                <tbody
                  v-for="(group, gIdx) in materialGroups"
                  :key="group[0]?.material_id || gIdx"
                  :class="gIdx % 2 === 1 ? 'group-alt' : 'group-main'"
                >
                  <tr
                    v-for="(row, rIdx) in group"
                    :key="row.id || `${row.order_code}-${row.index}-${rIdx}`"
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
                      {{ DateFormat(row.departure_date) }}
                    </td>
                    <td class="cell-center cell-num">
                      {{ DateFormat(row.receipt_date) }}
                    </td>
                    <td class="cell-center cell-code">
                      {{ row.order_code || row.code }}
                    </td>
                    <td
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
                    >
                      {{ formatQty(totalQuantity(group)) }}
                      <span v-if="row.unit" class="unit-mini">{{
                        row.unit
                      }}</span>
                    </td>
                    <td class="cell-right cell-num">
                      {{ formatPrecisionMoney(amount(row)) }}
                    </td>
                    <td
                      v-if="rIdx === 0"
                      :rowspan="group.length"
                      class="cell-right cell-subtotal-amount cell-group-anchor"
                    >
                      ¥{{ formatPrecisionMoney(totalAmount(group)) }}
                    </td>
                  </tr>
                </tbody>
                <tfoot>
                  <tr class="summary-row">
                    <td class="cell-center summary-label">总计</td>
                    <td colspan="7" class="summary-words">
                      <span class="summary-count">
                        共 {{ orderCount }} 单 · {{ materialKindCount }} 种物料
                      </span>
                      <span class="summary-divider">｜</span>
                      <span class="summary-upper-label">大写金额：</span>
                      <span class="summary-upper-value">
                        人民币{{ amountToChineseUppercase(reportTotalAmount) }}
                      </span>
                    </td>
                    <td colspan="2" class="cell-right summary-qty">
                      {{ unitSummaryText }}
                    </td>
                    <td colspan="2" class="cell-right summary-total">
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
                    <th class="col-code">出库单编号</th>
                    <th class="col-date">出库日期</th>
                    <th class="col-date">签收日期</th>
                    <th class="col-model">产品型号</th>
                    <th class="col-name">物料名称</th>
                    <th class="col-spec">规格尺寸</th>
                    <th class="col-price">单价(元)</th>
                    <th class="col-qty">数量</th>
                    <th class="col-sub-qty">本单数量</th>
                    <th class="col-amount">金额(元)</th>
                    <th class="col-sub-amount">本单金额(元)</th>
                  </tr>
                </thead>
                <tbody
                  v-for="(group, gIdx) in orderGroups"
                  :key="group[0]?.order_code || gIdx"
                  :class="gIdx % 2 === 1 ? 'group-alt' : 'group-main'"
                >
                  <tr
                    v-for="(row, rIdx) in group"
                    :key="row.id || `${row.material_id}-${row.index}-${rIdx}`"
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
                      {{ row.order_code || row.code }}
                    </td>
                    <td
                      v-if="rIdx === 0"
                      :rowspan="group.length"
                      class="cell-center cell-num cell-group-anchor"
                    >
                      {{ DateFormat(row.departure_date) }}
                    </td>
                    <td
                      v-if="rIdx === 0"
                      :rowspan="group.length"
                      class="cell-center cell-num cell-group-anchor"
                    >
                      {{ DateFormat(row.receipt_date) }}
                    </td>
                    <td class="cell-model">{{ row.model || "-" }}</td>
                    <td class="cell-name">{{ row.name || "-" }}</td>
                    <td class="cell-spec">{{ row.specification || "-" }}</td>
                    <td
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
                    >
                      {{ formatQty(totalQuantity(group)) }}
                    </td>
                    <td class="cell-right cell-num">
                      {{ formatPrecisionMoney(amount(row)) }}
                    </td>
                    <td
                      v-if="rIdx === 0"
                      :rowspan="group.length"
                      class="cell-right cell-subtotal-amount cell-group-anchor"
                    >
                      ¥{{ formatPrecisionMoney(totalAmount(group)) }}
                    </td>
                  </tr>
                </tbody>
                <tfoot>
                  <tr class="summary-row">
                    <td class="cell-center summary-label">总计</td>
                    <td colspan="7" class="summary-words">
                      <span class="summary-count">
                        共 {{ orderCount }} 单 · {{ materialKindCount }} 种物料
                      </span>
                      <span class="summary-divider">｜</span>
                      <span class="summary-upper-label">大写金额：</span>
                      <span class="summary-upper-value">
                        人民币{{ amountToChineseUppercase(reportTotalAmount) }}
                      </span>
                    </td>
                    <td colspan="2" class="cell-right summary-qty">
                      {{ unitSummaryText }}
                    </td>
                    <td colspan="2" class="cell-right summary-total">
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
                <span class="meta-label">客户核对签章：</span>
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
          黄联 · 客户出库明细汇总对账单
        </aside>
      </div>
    </article>
  </div>
</template>

<style scoped lang="scss">
.outbound-report-page {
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
  align-items: center;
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

/* 蓝线主票据框 */
.voucher-frame {
  background-color: rgb(255 253 238 / 45%);
  border: 2px solid var(--voucher-blue);
}

.voucher-meta-grid {
  display: grid;
  grid-template-columns: minmax(260px, 1.8fr) minmax(220px, 1.2fr) minmax(180px, 1fr);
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

  /* 全局样式定义了 10px 透明滚动条，隐藏纵向滚动条占位避免最右列与外框脱节，保留窄屏横向滚动条 */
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
  font-size: 14px;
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

  /* 仅去掉视觉最右列（第 12 列）右边框，由外层 .voucher-frame 封口；
     多行合并分组的后续行 DOM :last-child 为第 11 列（金额），需保留其右边框 */
  thead tr th:last-child,
  tbody td.cell-subtotal-amount,
  tfoot tr.summary-row td:last-child {
    border-right: none;
  }

  thead tr th {
    position: sticky;
    top: 0;
    z-index: 3;
    font-size: 13px;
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
    width: 48px;
  }

  .col-model {
    min-width: 148px;
  }

  .col-name {
    min-width: 112px;
  }

  .col-spec {
    min-width: 136px;
  }

  .col-date {
    min-width: 102px;
  }

  .col-code {
    min-width: 148px;
  }

  .col-price {
    min-width: 96px;
  }

  .col-qty,
  .col-sub-qty {
    min-width: 86px;
  }

  .col-amount,
  .col-sub-amount {
    min-width: 108px;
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

  .cell-code {
    font-family: Consolas, SFMono-Regular, monospace;
    font-size: 13px;
    color: var(--voucher-ink);
    white-space: nowrap;
  }

  .cell-code-strong {
    font-weight: 700;
    color: var(--voucher-stamp-red);
  }

  .unit-mini {
    margin-left: 2px;
    font-size: 11.5px;
    font-weight: 500;
    color: var(--voucher-ink-muted);
  }

  .cell-subtotal-qty {
    font-size: 14.5px;
    font-weight: 700;
    font-variant-numeric: tabular-nums;
    color: var(--voucher-blue-deep);
    white-space: nowrap;
  }

  .cell-subtotal-amount {
    font-size: 14.5px;
    font-weight: 700;
    font-variant-numeric: tabular-nums;
    color: var(--voucher-ink);
    white-space: nowrap;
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
    font-size: 11px;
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

    /* 向下延展 2px 同色阴影封堵高分屏/小数 vh 高度下 sticky 底部的亚像素漏缝，由 .voucher-table-wrap 裁剪 */
    box-shadow: 0 2px 0 var(--voucher-paper-head);
  }

  .summary-label {
    font-weight: 700;
    color: var(--voucher-blue-deep);
    letter-spacing: 2px;
  }

  .summary-words {
    font-size: 14px;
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
    font-size: 13px;
    font-weight: 600;
    color: var(--voucher-blue-deep);
  }

  .summary-upper-value {
    font-family: "Songti SC", SimSun, STSong, "Microsoft YaHei", serif;
    font-size: 15px;
    font-weight: 700;
    color: var(--voucher-ink);
    letter-spacing: 0.5px;
  }

  .summary-qty {
    font-size: 14.5px;
    font-weight: 700;
    font-variant-numeric: tabular-nums;
    color: var(--voucher-ink);
    white-space: nowrap;
  }

  .summary-total {
    font-size: 16px;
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
