import request from '@/utils/request.ts';
import type {
  SupplierInvoice,
  SupplierInvoicePage,
  SupplierInvoiceQuery,
  SupplierInvoiceResponse,
  SupplierInvoiceSaveRequest,
  SupplierInvoiceVoidRequest,
  InvoiceOpeningItem,
  InvoiceOpeningSaveRequest,
  InvoiceReconciliationData,
  InvoiceReconciliationQuery,
} from './types';

export const getSupplierInvoices = (query: SupplierInvoiceQuery) =>
  request.get<unknown, SupplierInvoiceResponse<SupplierInvoicePage>>('/supplier/invoice', { params: query });

export const getSupplierInvoice = (id: string) =>
  request.get<unknown, SupplierInvoiceResponse<SupplierInvoice>>('/supplier/invoice/detail', { params: { id } });

export const saveSupplierInvoice = (data: SupplierInvoiceSaveRequest) =>
  data.id
    ? request.put<unknown, SupplierInvoiceResponse<SupplierInvoice>>('/supplier/invoice', data)
    : request.post<unknown, SupplierInvoiceResponse<SupplierInvoice>>('/supplier/invoice', data);

export const voidSupplierInvoice = (data: SupplierInvoiceVoidRequest) =>
  request.post<unknown, SupplierInvoiceResponse<SupplierInvoice>>('/supplier/invoice/void', data);

export const getInvoiceOpenings = (partner_type: 'supplier' | 'customer', partner_id?: string) =>
  request.get<unknown, SupplierInvoiceResponse<InvoiceOpeningItem[]>>('/finance/invoice/opening', {
    params: { partner_type, partner_id },
  });

export const saveInvoiceOpening = (data: InvoiceOpeningSaveRequest) =>
  request.put<unknown, SupplierInvoiceResponse<InvoiceOpeningItem>>('/finance/invoice/opening', data);

export const getInvoiceReconciliation = (query: InvoiceReconciliationQuery) =>
  request.get<unknown, SupplierInvoiceResponse<InvoiceReconciliationData>>('/finance/invoice/reconciliation', {
    params: query,
  });
