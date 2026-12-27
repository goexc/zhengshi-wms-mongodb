export interface OutboundOrdersRequest {
  page: number;
  size: number;
  status: string; // 出库单状态：''全部，'已出库'，'已签收'
  type: string; // 出库单类型：销售出库 / 样品出库 / 赠品出库
  price_status?: string; // 定价状态：''全部，has_unpriced，unpriced，partial_priced，fully_priced
  finance_status?: string; // 财务核验状态：pending_review / approved
  pending_finance?: number; // 1 仅查待核价队列
  code: string; // 出库单号
  model: string; // 物料型号
  customer_id: string; // 客户
  operating_entity_id?: string; // 我方交易主体
  start_time?: string; // 签收起始日期（YYYY-MM-DD）
  end_time?: string; // 签收截止日期（YYYY-MM-DD）
}

export interface OutboundOrdersResponse {
  code: number;
  msg: string;
  data: OutboundOrderPaginate;
}

export interface OutboundRemoveInventory {
  inventory_id: string;
  material_id: string;
  name: string;
  model: string;
  unit: string;
  warehouse_name: string;
  release_locked_quantity: number;
  restore_available_quantity: number;
}

export interface OutboundRemovePreview {
  id: string;
  code: string;
  customer_name: string;
  status: string;
  allowed: boolean;
  block_reason: string;
  preview_token: string;
  transaction_count: number;
  receivable_reduction: number;
  receivable_before: number;
  credit_before: number;
  receivable_after: number;
  credit_after: number;
  inventorys: OutboundRemoveInventory[];
}

export interface OutboundRemovePreviewResponse {
  code: number;
  msg: string;
  data: OutboundRemovePreview;
}

export interface OutboundOrderPaginate {
  total: number;
  list: OutboundOrder[];
}

export interface OutboundDispatchSnapshot {
  index: number;
  material_id: string;
  name: string;
  model: string;
  specification: string;
  unit: string;
  quantity: number;
}

export interface OutboundOrder {
  id: string;
  code: string;
  type: string;
  status: string;
  total_amount: number;
  tax_mode?: 'tax_included' | 'tax_excluded' | '';
  partner_default_tax_mode?: 'tax_unset' | 'tax_included' | 'tax_excluded' | 'tax_mixed';
  taxable_amount?: number;
  unpriced_line_count?: number;
  price_status?: string;
  ar_status?: string;
  finance_status?: 'pending_review' | 'approved' | string;
  revision_no?: number;
  inventory_deducted?: boolean;
  lock_flags?: string[];
  locked_at?: number;
  locked_by?: string;
  lock_remark?: string;
  delivery_changed?: boolean;
  delivery_has_mark?: boolean;
  delivery_remark?: string;
  delivered_by?: string;
  approved_at?: number;
  approved_by?: string;
  reject_reason?: string;
  creator_name?: string;
  created_at?: number;
  supplier_id?: string;
  supplier_name?: string;
  customer_id: string;
  customer_name: string;
  operating_entity_id?: string;
  operating_entity_name?: string;
  operating_entity_short_name?: string;
  carrier_id?: string;
  carrier_name?: string;
  carrier_cost: number;
  other_cost: number;
  departure_time: number;
  receipt_time: number;
  dispatch_materials?: OutboundDispatchSnapshot[];
  materials: OutboundOrderMaterial[];
  annex: string[];
  remark: string;
}

export interface OutboundOrderMaterialsRequest {
  order_code: string;
}

export interface OutboundOrderMaterialsResponse {
  code: number;
  msg: string;
  data: OutboundOrderMaterial[];
}

export interface OutboundOrderMaterial {
  id: string;
  order_code?: string;
  index: number;
  material_id: string;
  name: string;
  model: string;
  specification: string;
  price: number;
  tax_mode?: 'tax_included' | 'tax_excluded' | '';
  billable_amount?: number;
  quantity: number;
  unit: string;
  weight: number;
  returned_quantity?: number;
}

export interface OutboundDispatchMaterial {
  material_id: string;
  quantity: number;
}

export interface OutboundDispatchRequest {
  code?: string;
  type: string;
  customer_id: string;
  operating_entity_id?: string;
  departure_time?: string;
  remark?: string;
  materials: OutboundDispatchMaterial[];
}

export interface OutboundDispatchUpdateRequest {
  code: string;
  revision_no?: number;
  type: string;
  customer_id: string;
  operating_entity_id?: string;
  departure_time?: string;
  remark?: string;
  materials: OutboundDispatchMaterial[];
}

export interface OutboundDispatchData {
  id: string;
  code: string;
}

export interface OutboundDispatchResponse {
  code: number;
  msg: string;
  data: OutboundDispatchData;
}

export interface OutboundCustomerMaterialsRequest {
  customer_id: string;
  keyword?: string;
  limit?: number;
}

export interface OutboundCustomerMaterialItem {
  material_id: string;
  name: string;
  model: string;
  specification: string;
  unit: string;
  material: string;
  surface_treatment: string;
  strength_grade: string;
  last_delivery_time: number;
  delivery_count: number;
}

export interface OutboundCustomerMaterialsResponse {
  code: number;
  msg: string;
  data: OutboundCustomerMaterialItem[];
}

export interface OutboundRecentCustomersRequest {
  days?: number;
  limit?: number;
}

export interface OutboundRecentCustomerItem {
  customer_id: string;
  customer_name: string;
  customer_code?: string;
  default_tax_mode?: string;
  operating_entity_id?: string;
  operating_entity_name?: string;
  operating_entity_short_name?: string;
  order_count: number;
  last_created_at: number;
}

export interface OutboundRecentCustomersResponse {
  code: number;
  msg: string;
  data: OutboundRecentCustomerItem[];
}

// 签收（Web / WindowsApp / App 三端通用）
export interface OutboundOrderReceiptRequest {
  code: string;
  revision_no?: number;
  receipt_time: number;
  annex?: string[];
  materials?: OutboundDispatchMaterial[];
  delivery_has_mark?: boolean;
  delivery_remark?: string;
}

// 财务左图右表核价入账
export interface OutboundFinanceApproveRequest {
  code: string;
  revision_no?: number;
  type?: string;
  operating_entity_id?: string;
  tax_mode?: 'tax_included' | 'tax_excluded';
  receipt_time?: number;
  carrier_cost?: number;
  other_cost?: number;
  annex?: string[];
  remark?: string;
  materials: {
    material_id: string;
    price: number;
    quantity: number;
    tax_mode?: 'tax_included' | 'tax_excluded';
  }[];
}

// 财务退回重签
export interface OutboundFinanceRejectRequest {
  code: string;
  revision_no?: number;
  reason: string;
}

// 出库汇总
export interface OutboundOrderSummaryRequest {
  customer_id: string;
  operating_entity_id?: string;
  start_date: string;
  end_date: string;
}

export interface OutboundOrderSummaryResponse {
  code: number;
  msg: string;
  data: OutboundOrderRecord[];
}

export interface OutboundOrderRecord extends OutboundOrderMaterial {
  code: string;
  operating_entity_id?: string;
  operating_entity_name?: string;
  operating_entity_short_name?: string;
  departure_date: number;
  receipt_date: number;
  order_code: string;
}

// 修改出库单物料单价
export interface OutboundOrderMaterialRevise {
  code: string;
  customer_id: string;
  materials_price: OutboundMaterialPrice[];
}

export interface OutboundMaterialPrice {
  material_id: string;
  price: number;
  tax_mode?: 'tax_included' | 'tax_excluded';
}

export interface OutboundOrderCorrectRequest {
  code: string;
  revision_no?: number;
  customer_id: string;
  operating_entity_id?: string;
  type?: string;
  tax_mode?: 'tax_included' | 'tax_excluded';
  remark?: string;
  reason: string;
  materials: {
    material_id: string;
    price: number;
    quantity: number;
    tax_mode?: 'tax_included' | 'tax_excluded';
  }[];
}

// 极速签收（原极速出库，过渡期补录手写纸单）
export interface FastOutboundRequest {
  code: string;
  type: string;
  customer_id: string;
  operating_entity_id?: string;
  departure_time: string;
  picking_time?: string;
  packing_time?: string;
  weighing_time?: string;
  receipt_time?: string;
  tax_mode?: 'tax_included' | 'tax_excluded';
  annex?: string[];
  remark?: string;
  materials: FastOutboundMaterial[];
}

export interface FastOutboundMaterial {
  material_id: string;
  price: number;
  quantity: number;
  tax_mode?: 'tax_included' | 'tax_excluded';
}
