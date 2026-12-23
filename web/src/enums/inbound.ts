/*入库单（精简版：单表闭环 + 财务核价维度）*/

// 新建/编辑允许的入库类型（已取消生产入库）
export const InboundReceiptTypes = [
  '采购入库',
  '外协入库',
  '退货入库',
] as const;

// 查询筛选支持的类型（包含历史生产入库单只读筛选）
export const InboundFilterTypes = [
  '采购入库',
  '外协入库',
  '退货入库',
  '生产入库',
] as const;

export const SupplierPayableInboundTypes = ['采购入库', '外协入库'] as const;

export const InboundPriceStatusOptions = [
  { label: '全部', value: '' },
  { label: '含未定价物料', value: 'has_unpriced' },
  { label: '已全部定价', value: 'fully_priced' },
] as const;

export const InboundLedgerStatusLabels: Record<string, string> = {
  pending: '待入账',
  posted: '已入账',
  adjusted: '已调差',
  not_applicable: '不计账',
};

export const InboundFinanceStatusLabels: Record<string, string> = {
  pending_review: '待财务核价',
  approved: '已核验入账',
};
