// 统一管理入库单相关接口（精简版：单表闭环 + 财务核价 + 应付联动）

import request from "@/utils/request.ts";
import type {
  DocumentLockRequest,
  InboundFastRequest,
  InboundFinanceApproveRequest,
  InboundFinanceRejectRequest,
  InboundLatestPricesRequest,
  InboundLatestPricesResponse,
  InboundPartnerMaterialsRequest,
  InboundPartnerMaterialsResponse,
  InboundRecentSuppliersRequest,
  InboundRecentSuppliersResponse,
  InboundReceiptAddRequest,
  InboundReceiptCorrectRequest,
  InboundReceiptCreateResponse,
  InboundReceiptReviseRequest,
  InboundReceiptUpdateRequest,
  InboundReceiptsRequest,
  InboundReceiptsResponse,
  InboundReceivedRecordsRequest,
  InboundReceivedRecordsResponse,
  InboundRemovePreviewResponse,
  InboundSummaryRequest,
  InboundSummaryResponse,
} from "@/api/inbound/types.ts";
import type { baseResponse } from "@/api/types.ts";

enum API {
  INBOUND_URL = "/inbound/receipt",
  INBOUND_FAST_URL = "/inbound/receipt/fast",
  INBOUND_FINANCE_APPROVE_URL = "/inbound/receipt/finance-approve",
  INBOUND_FINANCE_REJECT_URL = "/inbound/receipt/finance-reject",
  INBOUND_REMOVE_PREVIEW_URL = "/inbound/receipt/remove-preview",
  INBOUND_RECEIVE_URL = "/inbound/receipt/receive",
  INBOUND_REVISE_URL = "/inbound/receipt/revise",
  INBOUND_CORRECT_URL = "/inbound/receipt/correct",
  INBOUND_LOCK_URL = "/inbound/receipt/lock",
  INBOUND_PARTNER_MATERIALS_URL = "/inbound/receipt/partner-materials",
  INBOUND_RECENT_SUPPLIERS_URL = "/inbound/receipt/recent-suppliers",
  INBOUND_LATEST_PRICES_URL = "/inbound/receipt/latest-prices",
  INBOUND_SUMMARY_URL = "/inbound/receipt/summary",
}

// 获取入库单分页
export const reqInboundReceipts = (req: InboundReceiptsRequest) =>
  request.get<any, InboundReceiptsResponse>(API.INBOUND_URL, { params: req });

// 仓管一步入库（无价，直达已入库/待核价）
export const reqAddInboundReceipt = (data: InboundReceiptAddRequest) =>
  request.post<any, InboundReceiptCreateResponse>(API.INBOUND_URL, data);

// 修改未核价入库单
export const reqUpdateInboundReceipt = (data: InboundReceiptUpdateRequest) =>
  request.put<any, baseResponse>(API.INBOUND_URL, data);

// 财务一步带价录单（直达已核验并入账）
export const reqFastInboundReceipt = (data: InboundFastRequest) =>
  request.post<any, InboundReceiptCreateResponse>(API.INBOUND_FAST_URL, data);

// 财务左图右表核价入账
export const reqFinanceApproveInboundReceipt = (data: InboundFinanceApproveRequest) =>
  request.post<any, baseResponse>(API.INBOUND_FINANCE_APPROVE_URL, data);

// 财务退回待修改
export const reqFinanceRejectInboundReceipt = (data: InboundFinanceRejectRequest) =>
  request.post<any, baseResponse>(API.INBOUND_FINANCE_REJECT_URL, data);

// 删除影响预览
export const reqInboundRemovePreview = (id: string) =>
  request.get<any, InboundRemovePreviewResponse>(API.INBOUND_REMOVE_PREVIEW_URL, {
    params: { id },
  });

// 安全删除入库单
export const reqRemoveInboundReceipt = (id: string, preview_token?: string) =>
  request.delete<any, baseResponse>(API.INBOUND_URL, {
    params: preview_token ? { id, preview_token } : { id },
  });

// 历史分批收货记录（只读兼容）
export const reqInboundReceiptRecords = (req: InboundReceivedRecordsRequest) =>
  request.get<any, InboundReceivedRecordsResponse>(API.INBOUND_RECEIVE_URL, {
    params: req,
  });

// 已核验单调价与计税修正
export const reqReviseInboundReceipt = (data: InboundReceiptReviseRequest) =>
  request.patch<any, baseResponse>(API.INBOUND_REVISE_URL, data);

// 已核验单原单修正
export const reqCorrectInboundReceipt = (data: InboundReceiptCorrectRequest) =>
  request.patch<any, baseResponse>(API.INBOUND_CORRECT_URL, data);

// 锁定/解锁入库单
export const reqLockInboundReceipts = (data: DocumentLockRequest) =>
  request.patch<any, baseResponse>(API.INBOUND_LOCK_URL, data);

// 往来单位历史常供/退货物料
export const reqInboundPartnerMaterials = (params: InboundPartnerMaterialsRequest) =>
  request.get<any, InboundPartnerMaterialsResponse>(API.INBOUND_PARTNER_MATERIALS_URL, {
    params,
  });

// 近 N 天高频录入供应商（全公司口径）
export const reqInboundRecentSuppliers = (params?: InboundRecentSuppliersRequest) =>
  request.get<any, InboundRecentSuppliersResponse>(API.INBOUND_RECENT_SUPPLIERS_URL, {
    params,
  });

// 批量查询入库参考单价
export const reqInboundLatestPrices = (data: InboundLatestPricesRequest) =>
  request.post<any, InboundLatestPricesResponse>(API.INBOUND_LATEST_PRICES_URL, data);

// 入库对账汇总报表
export const reqInboundSummary = (params: InboundSummaryRequest) =>
  request.get<any, InboundSummaryResponse>(API.INBOUND_SUMMARY_URL, { params });
