import type { DocumentHistory, DocumentSummary, DocumentVoidRequest, DocumentResponse } from '@/api/customer_documents/types';

export interface SupplierInvoice {
  id: string;
  supplier_id: string;
  supplier_name: string;
  operating_entity_id?: string;
  operating_entity_name?: string;
  operating_entity_short_name?: string;
  invoice_number: string;
  invoice_date: number;
  tax_rate: number;
  amount_excluding_tax: number;
  tax_amount: number;
  total_amount: number;
  annex: string[];
  related_codes?: string[];
  remark: string;
  status: string;
  version: number;
  created_at: number;
  updated_at: number;
  creator_name: string;
  history: DocumentHistory[];
}

export interface SupplierInvoiceQuery {
  page: number;
  size: number;
  supplier_id?: string;
  operating_entity_id?: string;
  keyword?: string;
  status?: string;
  date_start?: string;
  date_end?: string;
  tax_rate?: string;
}

export interface SupplierInvoiceSaveRequest {
  id?: string;
  version?: number;
  idempotency_key?: string;
  supplier_id: string;
  operating_entity_id?: string;
  invoice_number: string;
  invoice_date: string;
  tax_rate: number;
  amount_excluding_tax: number;
  tax_amount: number;
  total_amount: number;
  annex: string[];
  related_codes?: string[];
  remark: string;
}

export interface SupplierInvoicePage {
  total: number;
  list: SupplierInvoice[];
  summary: DocumentSummary;
}

export interface InvoiceOpeningItem {
  id: string;
  partner_type: 'supplier' | 'customer';
  partner_id: string;
  partner_name: string;
  as_of_date: number;
  amount: number;
  remark: string;
  version: number;
  updated_at: number;
}

export interface InvoiceOpeningSaveRequest {
  partner_type: 'supplier' | 'customer';
  partner_id: string;
  as_of_date: string;
  amount: number;
  remark?: string;
  version?: number;
}

export interface InvoiceReconciliationQuery {
  side: 'supplier' | 'customer';
  partner_id?: string;
  operating_entity_id?: string;
  keyword?: string;
  date_start?: string;
  date_end?: string;
  only_nonzero?: boolean;
}

export interface InvoiceReconciliationMonth {
  month: string;
  business_amount: number;
  invoice_amount: number;
  delta_amount: number;
  cumulative_gap: number;
  unpriced_count: number;
}

export interface InvoiceReconciliationPartner {
  partner_id: string;
  partner_name: string;
  operating_entity_id?: string;
  operating_entity_name?: string;
  operating_entity_short_name?: string;
  default_tax_mode: string;
  reconciled_until_date: number;
  opening_as_of_date: number;
  opening_balance: number;
  opening_version: number;
  range_start_balance: number;
  period_business_amount: number;
  period_invoice_amount: number;
  closing_gap: number;
  unpriced_count: number;
  monthly: InvoiceReconciliationMonth[];
}

export interface InvoiceReconciliationData {
  side: 'supplier' | 'customer';
  summary: {
    partner_count: number;
    total_opening_balance: number;
    total_business_amount: number;
    total_invoice_amount: number;
    total_closing_gap: number;
    total_unpriced_count: number;
  };
  list: InvoiceReconciliationPartner[];
}

export type SupplierInvoiceResponse<T> = DocumentResponse<T>;
export type SupplierInvoiceVoidRequest = DocumentVoidRequest;
