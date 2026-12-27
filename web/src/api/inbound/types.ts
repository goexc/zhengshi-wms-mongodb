export type TaxMode = 'tax_included' | 'tax_excluded';
export type PartnerTaxMode = 'tax_unset' | 'tax_included' | 'tax_excluded' | 'tax_mixed';

export interface InboundSimpleMaterial {
  material_id: string;
  quantity: number;
}

export interface InboundPricedMaterial {
  material_id: string;
  quantity: number;
  price: number;
  tax_mode?: TaxMode;
}

export interface InboundReceiptAddRequest {
  code?: string;
  type: string;
  supplier_id?: string;
  customer_id?: string;
  operating_entity_id?: string;
  receiving_date?: string;
  materials: InboundSimpleMaterial[];
  annex?: string[];
  remark?: string;
}

export interface InboundReceiptCreateData {
  id: string;
  code: string;
}

export interface InboundReceiptCreateResponse {
  code: number;
  msg: string;
  data: InboundReceiptCreateData;
}

export interface InboundReceiptUpdateRequest {
  id: string;
  revision_no?: number;
  type: string;
  supplier_id?: string;
  customer_id?: string;
  operating_entity_id?: string;
  receiving_date?: string;
  materials: InboundSimpleMaterial[];
  annex?: string[];
  remark?: string;
}

export interface InboundFastRequest {
  code?: string;
  type: string;
  supplier_id?: string;
  customer_id?: string;
  operating_entity_id?: string;
  receiving_date: string;
  tax_mode?: TaxMode;
  carrier_id?: string;
  carrier_cost?: number;
  other_cost?: number;
  annex?: string[];
  remark?: string;
  materials: InboundPricedMaterial[];
}

export interface InboundFinanceApproveRequest {
  id: string;
  revision_no?: number;
  type?: string;
  supplier_id?: string;
  customer_id?: string;
  operating_entity_id?: string;
  tax_mode?: TaxMode;
  receiving_date?: string;
  carrier_id?: string;
  carrier_cost?: number;
  other_cost?: number;
  annex?: string[];
  remark?: string;
  materials: InboundPricedMaterial[];
}

export interface InboundFinanceRejectRequest {
  id: string;
  revision_no?: number;
  reason: string;
}

export interface InboundReceiptsRequest {
  page: number;
  size: number;
  code?: string;
  status?: string;
  finance_status?: '' | 'pending_review' | 'approved';
  pending_finance?: 0 | 1;
  price_status?: '' | 'has_unpriced' | 'unpriced' | 'partial_priced' | 'fully_priced';
  type?: string;
  model?: string;
  supplier_id?: string;
  customer_id?: string;
  operating_entity_id?: string;
  start_time?: string;
  end_time?: string;
}

export interface InboundReceiptsResponse {
  code: number;
  msg: string;
  data: InboundReceiptPaginate;
}

export interface InboundReceiptPaginate {
  total: number;
  list: InboundReceipt[];
}

export interface InboundMaterialItem {
  index: number;
  id: string;
  name: string;
  model: string;
  specification?: string;
  unit: string;
  price: number;
  tax_mode?: TaxMode | '';
  billable_amount?: number;
  quantity?: number;
  estimated_quantity: number;
  actual_quantity: number;
  status?: string;
}

export interface InboundReceipt {
  id: string;
  code: string;
  status: string;
  type: string;
  type_code?: string;
  supplier_id: string;
  supplier_name: string;
  customer_id: string;
  customer_name: string;
  operating_entity_id?: string;
  operating_entity_name?: string;
  operating_entity_short_name?: string;
  carrier_id?: string;
  carrier_name?: string;
  carrier_cost?: number;
  other_cost?: number;
  receiving_date: number;
  total_amount: number;
  tax_mode?: TaxMode | '';
  partner_default_tax_mode?: PartnerTaxMode;
  taxable_amount?: number;
  unpriced_line_count?: number;
  price_status?: string;
  ledger_status?: string;
  finance_status?: 'pending_review' | 'approved';
  approved_at?: number;
  approved_by?: string;
  reject_reason?: string;
  revision_no?: number;
  lock_flags?: string[];
  locked_at?: number;
  locked_by?: string;
  lock_remark?: string;
  has_legacy_records?: boolean;
  creator_name?: string;
  created_at?: number;
  materials: InboundMaterialItem[];
  annex: string[];
  remark: string;
}

export interface InboundRemovePreview {
  id: string;
  code: string;
  type: string;
  status: string;
  finance_status: string;
  partner_type: 'supplier' | 'customer' | '';
  partner_name: string;
  allowed: boolean;
  block_reason: string;
  preview_token: string;
  transaction_count: number;
  ledger_impact: number;
  balance_before: number;
  credit_before: number;
  balance_after: number;
  credit_after: number;
  legacy_receive_count: number;
}

export interface InboundRemovePreviewResponse {
  code: number;
  msg: string;
  data: InboundRemovePreview;
}

export interface InboundReceivedRecordsRequest {
  inbound_receipt_id: string;
}

export interface InboundReceivedRecordsResponse {
  code: number;
  msg: string;
  data: InboundReceivedRecord[];
}

export interface InboundReceivedRecord {
  id: string;
  inbound_receipt_id: string;
  code: string;
  carrier_name: string;
  carrier_cost: number;
  other_cost: number;
  total_amount: number;
  receiving_date: number;
  materials: InboundReceiveMaterial[];
  annex: string[];
  remark: string;
  creator_id: string;
  creator_name: string;
  created_at: number;
}

export interface InboundReceiveMaterial {
  id: string;
  index: number;
  price: number;
  name: string;
  model: string;
  unit: string;
  actual_quantity: number;
  status: string;
  warehouse_name: string;
  warehouse_zone_name: string;
  warehouse_rack_name: string;
  warehouse_bin_name: string;
  tax_mode?: TaxMode;
  billable_amount?: number;
}

export interface InboundReviseMaterial {
  index: number;
  id: string;
  price: number;
  tax_mode?: TaxMode;
}

export interface InboundReceiptReviseRequest {
  id: string;
  revision_no?: number;
  tax_mode?: TaxMode;
  reason?: string;
  materials: InboundReviseMaterial[];
}

export interface InboundReceiptCorrectRequest {
  id: string;
  revision_no?: number;
  type?: string;
  supplier_id?: string;
  customer_id?: string;
  operating_entity_id?: string;
  receiving_date?: string;
  tax_mode?: TaxMode;
  carrier_id?: string;
  carrier_cost?: number;
  other_cost?: number;
  annex?: string[];
  remark?: string;
  reason: string;
  materials: InboundPricedMaterial[];
}

export interface InboundPartnerMaterialsRequest {
  type?: string;
  supplier_id?: string;
  customer_id?: string;
  keyword?: string;
  limit?: number;
}

export interface InboundPartnerMaterialItem {
  material_id: string;
  name: string;
  model: string;
  specification: string;
  unit: string;
  material: string;
  surface_treatment: string;
  strength_grade: string;
  last_inbound_time: number;
  inbound_count: number;
}

export interface InboundPartnerMaterialsResponse {
  code: number;
  msg: string;
  data: InboundPartnerMaterialItem[];
}

export interface InboundRecentSuppliersRequest {
  days?: number;
  limit?: number;
}

export interface InboundRecentSupplierItem {
  supplier_id: string;
  supplier_name: string;
  supplier_code?: string;
  default_tax_mode?: string;
  operating_entity_id?: string;
  operating_entity_name?: string;
  operating_entity_short_name?: string;
  receipt_count: number;
  last_created_at: number;
}

export interface InboundRecentSuppliersResponse {
  code: number;
  msg: string;
  data: InboundRecentSupplierItem[];
}

export interface InboundLatestPricesRequest {
  type: string;
  supplier_id?: string;
  customer_id?: string;
  material_ids: string[];
}

export interface InboundLatestPriceItem {
  material_id: string;
  price: number;
  tax_mode: TaxMode;
  source: string;
  last_date: number;
  avg_quantity: number;
  count: number;
}

export interface InboundLatestPricesResponse {
  code: number;
  msg: string;
  data: InboundLatestPriceItem[];
}

export interface InboundSummaryRequest {
  side?: 'supplier' | 'customer';
  supplier_id?: string;
  customer_id?: string;
  operating_entity_id?: string;
  type?: string;
  start_date: string;
  end_date: string;
}

export interface InboundSummaryRecord {
  code: string;
  type: string;
  partner_name: string;
  operating_entity_id?: string;
  operating_entity_name?: string;
  operating_entity_short_name?: string;
  receiving_date: number;
  material_id: string;
  index: number;
  name: string;
  model: string;
  specification: string;
  unit: string;
  quantity: number;
  price: number;
  tax_mode: TaxMode;
  billable_amount: number;
  remark: string;
}

export interface InboundSummaryResponse {
  code: number;
  msg: string;
  data: InboundSummaryRecord[];
}

export interface DocumentLockRequest {
  ids: string[];
  action: 'lock' | 'unlock';
  flags?: ('reconciled' | 'invoiced' | 'paid')[];
  remark?: string;
}
