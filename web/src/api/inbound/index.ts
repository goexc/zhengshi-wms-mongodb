//统一管理入库单相关接口

import request from "@/utils/request.ts";
import {
  InboundReceiptCheckRequest, InboundReceiptMaterialRequest, InboundReceiptReceiveRequest,
  InboundReceiptRequest,
  InboundReceiptsRequest,
  InboundReceiptsResponse, InboundReceivedRecordsRequest, InboundReceivedRecordsResponse,
  InboundReceiptReviseRequest, DocumentLockRequest
} from "@/api/inbound/types.ts";
import {baseResponse} from "@/api/types.ts";

enum API {
  //获取入库单列表接口
  INBOUND_LIST_URL = "/inbound/receipt/list",
  
  //添加入库单、修改入库单、获取入库单分页接口、删除入库单
  INBOUND_URL = '/inbound/receipt',

  //审核入库单
  INBOUND_CHECK_URL='/inbound/receipt/check',

  //修改物料信息
  INBOUND_MATERIAL_URL='/inbound/receipt/material',

  //批次入库
  INBOUND_RECEIVE_URL='/inbound/receipt/receive',
  INBOUND_REVISE_URL='/inbound/receipt/revise',
  INBOUND_LOCK_URL='/inbound/receipt/lock',
}

//获取入库单列表接口
export const reqInboundReceiptList = () =>
  request.get<any, InboundReceiptsResponse>(API.INBOUND_LIST_URL, { params: {} });

//获取入库单分页接口
export const reqInboundReceipts = (req:InboundReceiptsRequest) => {
  return request.get<any, InboundReceiptsResponse>(API.INBOUND_URL, {
    params: req,
  });
}

//添加与修改入库单的接口方法
export const reqAddOrUpdateInboundReceipt = (data: InboundReceiptRequest) => {
  if (data.id.trim().length === 0) {
    //添加
    return request.post<any, baseResponse>(API.INBOUND_URL, data);
  } else {
    //修改
    return request.put<any, baseResponse>(API.INBOUND_URL, data);
  }
};

//删除入库单
export const reqRemoveInboundReceipt = (id:string) =>
  request.delete<any, baseResponse>(API.INBOUND_URL, {params: {id:id}});

//审核入库单
export const reqCheckInboundReceipt = (data:InboundReceiptCheckRequest)=>
    request.patch<any, baseResponse>(API.INBOUND_CHECK_URL, data)

//修改物料信息
export const reqUpdateInboundReceiptMaterial = (data:InboundReceiptMaterialRequest) =>
    request.patch<any, baseResponse>(API.INBOUND_MATERIAL_URL,data)

//添加批次入库
export const reqInboundReceiptReceive = (req:InboundReceiptReceiveRequest) =>
  request.post<any, baseResponse>(API.INBOUND_RECEIVE_URL, req)

//批次入库记录
export const reqInboundReceiptRecords = (req:InboundReceivedRecordsRequest) =>
  request.get<any, InboundReceivedRecordsResponse>(API.INBOUND_RECEIVE_URL, { params: req });

export const reqReviseInboundReceipt = (data: InboundReceiptReviseRequest) =>
  request.patch<any, baseResponse>(API.INBOUND_REVISE_URL, data);

export const reqLockInboundReceipts = (data: DocumentLockRequest) =>
  request.patch<any, baseResponse>(API.INBOUND_LOCK_URL, data);
