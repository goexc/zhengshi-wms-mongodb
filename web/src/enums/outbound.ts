/*出库单*/

// 出库单类型（聚焦客户出库）
export const OutboundOrderTypes = [
  '销售出库',
  '样品出库',
  '赠品出库',
]

// 针对客户的出库单类型
export const CustomerOutbondReceiptTypes = [
  '销售出库',
  '样品出库',
  '赠品出库',
]

// 需要客户定价并计入应收的出库单类型
export const ReceivableOutboundTypes = [
  '销售出库',
  '样品出库',
]

// 出库单核心状态（精简两态）
export const OutboundOrderStatuses = [
  '已出库',
  '已签收',
] as const

// 出库单定价状态筛选项
export const OutboundPriceStatusOptions = [
  { label: '全部', value: '' },
  { label: '含未定价物料', value: 'has_unpriced' },
  { label: '已全部定价', value: 'fully_priced' },
] as const
