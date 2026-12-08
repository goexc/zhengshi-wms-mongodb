import NP from "number-precision";
import {
  MaterialQuote,
  MaterialQuoteCostItem,
  MaterialQuoteSaveRequest,
} from "@/api/material/types.ts";

export interface CostSectionDef {
  code: string;
  name: string;
  defaults: string[];
}

export const quoteStatusMap: Record<string, string> = {
  draft: "草稿",
  submitted: "已提交",
  quoted: "已报价",
  priced: "已定价",
  void: "已作废",
};

export const costSections: CostSectionDef[] = [
  {
    code: "material",
    name: "材料成本",
    defaults: ["原材料", "辅料", "材料损耗"],
  },
  {
    code: "process",
    name: "加工工序成本",
    defaults: ["下料", "折弯", "焊接", "机加工", "表面处理"],
  },
  {
    code: "labor_equipment",
    name: "人工/设备成本",
    defaults: ["人工工时", "设备工时", "调机费"],
  },
  { code: "quality", name: "质量成本", defaults: ["检验", "返工预估"] },
  {
    code: "packing_logistics",
    name: "包装/物流成本",
    defaults: ["清点", "标签", "打包", "纸箱", "运费", "装卸费"],
  },
  { code: "management", name: "管理成本", defaults: ["管理费", "财务成本"] },
  {
    code: "tooling",
    name: "模具/治具摊销",
    defaults: ["模具摊销", "治具摊销"],
  },
  { code: "loss", name: "损耗成本", defaults: ["生产损耗", "异常损耗"] },
  { code: "other", name: "其他成本", defaults: ["其他"] },
];

export const MONEY_DECIMALS = 3;
export const RATE_DECIMALS = 3;
export const MONEY_STEP = 0.001;
export const RATE_STEP = 0.001;

export const roundDecimal = (value: number, decimals = MONEY_DECIMALS) =>
  NP.round(Number(value || 0), decimals);

export const roundMoney = (value: number) =>
  roundDecimal(value, MONEY_DECIMALS);

export const roundRateFraction = (value: number) =>
  roundDecimal(value, RATE_DECIMALS + 2);

export function profitAmountFromRate(totalCost?: number, profitRate?: number) {
  const cost = Number(totalCost || 0);
  const rate = Number(profitRate || 0);
  if (cost <= 0 || rate <= 0 || rate >= 1) return 0;
  return roundMoney(NP.divide(NP.times(cost, rate), NP.minus(1, rate)));
}

export const priceText = (value: number) =>
  value > 0 ? roundMoney(value).toFixed(MONEY_DECIMALS) : "-";

export const percentText = (value: number) =>
  roundDecimal(NP.times(value, 100), RATE_DECIMALS).toFixed(RATE_DECIMALS);

export const quoteStatusLabel = (status: string) =>
  quoteStatusMap[status] || status || "-";

export const costAmount = (item: MaterialQuoteCostItem) =>
  roundMoney(Number(item.amount || 0));

export function createDefaultCostItems(): MaterialQuoteCostItem[] {
  const items: MaterialQuoteCostItem[] = [];
  costSections.forEach((section) => {
    section.defaults.forEach((name, idx) => {
      items.push({
        index: idx + 1,
        category_code: section.code,
        category_name: section.name,
        name,
        enabled: section.code === "material" && idx === 0,
        custom: false,
        amount: 0,
        remark: "",
      });
    });
  });
  return items;
}

export function normalizeCostItemIndexes(
  items: MaterialQuoteCostItem[],
): MaterialQuoteCostItem[] {
  const clonedItems = items.map((item) => ({
    ...item,
    amount: roundMoney(Number(item.amount || 0)),
  }));
  costSections.forEach((section) => {
    clonedItems
      .filter((item) => item.category_code === section.code)
      .sort((a, b) => a.index - b.index)
      .forEach((item, index) => {
        item.index = index + 1;
      });
  });
  return clonedItems;
}

export const getSectionCostItems = (
  items: MaterialQuoteCostItem[],
  code: string,
) =>
  items
    .filter((item) => item.category_code === code)
    .sort((a, b) => a.index - b.index);

export const computeSectionTotal = (
  items: MaterialQuoteCostItem[],
  code: string,
) =>
  roundMoney(
    items
      .filter((item) => item.category_code === code && item.enabled)
      .reduce((sum, item) => NP.plus(sum, costAmount(item)), 0),
  );

export const computeTotalCost = (items: MaterialQuoteCostItem[]) =>
  roundMoney(
    items
      .filter((item) => item.enabled)
      .reduce((sum, item) => NP.plus(sum, costAmount(item)), 0),
  );

export const buildNormalizedCostItems = (items: MaterialQuoteCostItem[]) =>
  costSections.flatMap((section) =>
    getSectionCostItems(items, section.code).map((item, index) => ({
      ...item,
      index: index + 1,
      amount: costAmount(item),
    })),
  );

export const initQuoteForm = (): MaterialQuoteSaveRequest => ({
  id: "",
  delivery_id: "",
  quote_mode: "detailed",
  currency: "CNY",
  cost_items: createDefaultCostItems(),
  simple_price: 0,
  profit_amount: 0,
  tax_rate: 0,
  final_price: 0,
  valid_from: 0,
  valid_to: 0,
  remark: "",
});

export const toQuoteForm = (
  quote: MaterialQuote,
): MaterialQuoteSaveRequest => ({
  id: quote.id,
  delivery_id: quote.delivery_id,
  quote_mode: quote.quote_mode,
  currency: quote.currency || "CNY",
  cost_items: quote.cost_items?.length
    ? normalizeCostItemIndexes(quote.cost_items)
    : createDefaultCostItems(),
  simple_price: roundMoney(quote.simple_price),
  profit_amount:
    quote.profit_amount ||
    profitAmountFromRate(quote.total_cost, quote.profit_rate),
  tax_rate: roundRateFraction(quote.tax_rate),
  final_price: roundMoney(quote.final_price),
  valid_from: quote.valid_from,
  valid_to: quote.valid_to,
  remark: quote.remark,
});
