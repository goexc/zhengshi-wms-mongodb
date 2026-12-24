// 统一管理出库单相关接口

import request from "@/utils/request.ts";
import {
  FastOutboundRequest,
  OutboundCustomerMaterialsRequest,
  OutboundCustomerMaterialsResponse,
  OutboundDispatchRequest,
  OutboundDispatchResponse,
  OutboundDispatchUpdateRequest,
  OutboundFinanceApproveRequest,
  OutboundFinanceRejectRequest,
  OutboundOrderCorrectRequest,
  OutboundOrderMaterialRevise,
  OutboundOrderMaterialsRequest,
  OutboundOrderMaterialsResponse,
  OutboundOrderReceiptRequest,
  OutboundOrdersRequest,
  OutboundOrdersResponse,
  OutboundOrderSummaryRequest,
  OutboundOrderSummaryResponse,
  OutboundRecentCustomersRequest,
  OutboundRecentCustomersResponse,
  OutboundRemovePreviewResponse,
} from "@/api/outbound/types.ts";
import { DocumentLockRequest } from "@/api/inbound/types.ts";
import { baseResponse } from "@/api/types.ts";

enum API {
  OUTBOUND_PAGE_URL = '/outbound/page',
  OUTBOUND_PAGE2_URL = '/outbound/page2',
  OUTBOUND_URL = '/outbound',
  OUTBOUND_REMOVE_PREVIEW_URL = '/outbound/remove-preview',
  OUTBOUND_MATERIALS_URL = '/outbound/materials',
  OUTBOUND_CUSTOMER_MATERIALS_URL = '/outbound/customer-materials',
  OUTBOUND_RECENT_CUSTOMERS_URL = '/outbound/recent-customers',
  OUTBOUND_DISPATCH_URL = '/outbound/dispatch',
  OUTBOUND_RECEIPT_URL = '/outbound/receipt',
  OUTBOUND_FINANCE_APPROVE_URL = '/outbound/finance-approve',
  OUTBOUND_FINANCE_REJECT_URL = '/outbound/finance-reject',
  OUTBOUND_REVISE_URL = '/outbound/revise',
  OUTBOUND_CORRECT_URL = '/outbound/correct',
  OUTBOUND_LOCK_URL = '/outbound/lock',
  OUTBOUND_SUMMARY_URL = '/outbound/summary',
  OUTBOUND_FAST_DEPARTURE_URL = '/outbound/fast_departure',
}

export const reqOutboundOrders = (req: OutboundOrdersRequest) =>
  request.get<any, OutboundOrdersResponse>(API.OUTBOUND_PAGE_URL, { params: req });

export const reqOutboundOrders2 = (req: OutboundOrdersRequest) =>
  request.get<any, OutboundOrdersResponse>(API.OUTBOUND_PAGE2_URL, { params: req });

export const reqOutboundOrderMaterials = (req: OutboundOrderMaterialsRequest) =>
  request.get<any, OutboundOrderMaterialsResponse>(API.OUTBOUND_MATERIALS_URL, { params: req });

export const reqOutboundCustomerMaterials = (req: OutboundCustomerMaterialsRequest) =>
  request.get<any, OutboundCustomerMaterialsResponse>(API.OUTBOUND_CUSTOMER_MATERIALS_URL, { params: req });

export const reqOutboundRecentCustomers = (req?: OutboundRecentCustomersRequest) =>
  request.get<any, OutboundRecentCustomersResponse>(API.OUTBOUND_RECENT_CUSTOMERS_URL, { params: req });

export const reqDispatchOutboundOrder = (data: OutboundDispatchRequest) =>
  request.post<any, OutboundDispatchResponse>(API.OUTBOUND_DISPATCH_URL, data);

export const reqUpdateDispatchOutboundOrder = (data: OutboundDispatchUpdateRequest) =>
  request.patch<any, baseResponse>(API.OUTBOUND_DISPATCH_URL, data);

export const reqOutboundRemovePreview = (id: string) =>
  request.get<any, OutboundRemovePreviewResponse>(API.OUTBOUND_REMOVE_PREVIEW_URL, { params: { id } });

export const reqRemoveOutboundOrder = (id: string, previewToken: string) =>
  request.delete<any, baseResponse>(API.OUTBOUND_URL, { params: { id, preview_token: previewToken } });

export const reqReceiptOutboundOrder = (req: OutboundOrderReceiptRequest) =>
  request.patch<any, baseResponse>(API.OUTBOUND_RECEIPT_URL, req);

export const reqFinanceApproveOutboundOrder = (data: OutboundFinanceApproveRequest) =>
  request.post<any, baseResponse>(API.OUTBOUND_FINANCE_APPROVE_URL, data);

export const reqFinanceRejectOutboundOrder = (data: OutboundFinanceRejectRequest) =>
  request.post<any, baseResponse>(API.OUTBOUND_FINANCE_REJECT_URL, data);

export const reqReviseOutboundOrder = (data: OutboundOrderMaterialRevise) =>
  request.patch<any, baseResponse>(API.OUTBOUND_REVISE_URL, data);

export const reqCorrectOutboundOrder = (data: OutboundOrderCorrectRequest) =>
  request.patch<any, baseResponse>(API.OUTBOUND_CORRECT_URL, data);

export const reqLockOutboundOrders = (data: DocumentLockRequest) =>
  request.patch<any, baseResponse>(API.OUTBOUND_LOCK_URL, data);

export const reqOutboundOrderSummary = (req: OutboundOrderSummaryRequest) =>
  request.get<any, OutboundOrderSummaryResponse>(API.OUTBOUND_SUMMARY_URL, { params: req });

export const reqFastDepartureOutboundOrder = (data: FastOutboundRequest) =>
  request.post<any, baseResponse>(API.OUTBOUND_FAST_DEPARTURE_URL, data);
