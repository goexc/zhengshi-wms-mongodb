//统一管理供应商相关接口

import request from "@/utils/request.ts";
import {
  PartnerTransactionsResponse,
  SupplierOrdersRequest, SupplierOrdersResponse,
  SupplierRequest,
  SuppliersRequest,
  SuppliersResponse,
  SupplierStatusRequest,
  SupplierTransactionAddRequest,
  SupplierTransactionPageRequest,
} from "@/api/supplier/types.ts";
import type { PartnerDefaultTaxMode } from "@/enums/tax.ts";
import {baseResponse} from "@/api/types.ts";

enum API {
  //获取供应商列表接口
  SUPPLIER_LIST_URL = "/supplier/list",
  
  //添加供应商、修改供应商、获取供应商分页接口
  SUPPLIER_URL = '/supplier',

  //修改供应商状态/删除供应商
  SUPPLIER_STATUS_URL = '/supplier/status',

  //供应商订单分页
  SUPPLIER_ORDERS_URL = '/supplier/orders',

  //供应商财务流水
  SUPPLIER_TRANSACTION_URL = '/supplier/transaction',
  SUPPLIER_RECONCILED_DATE_URL = '/supplier/reconciled-date',
  SUPPLIER_DEFAULT_TAX_MODE_URL = '/supplier/default-tax-mode',
}

//获取供应商列表接口
export const reqSupplierList = () =>
  request.get<any, SuppliersResponse>(API.SUPPLIER_LIST_URL, { params: {} });

//获取供应商分页接口
export const reqSuppliers = (req:SuppliersRequest) => {
  return request.get<any, SuppliersResponse>(API.SUPPLIER_URL, {
    params: req,
  });
}

//添加与修改供应商的接口方法
export const reqAddOrUpdateSupplier = (data: SupplierRequest) => {
  if (data.id.trim().length === 0) {
    //添加
    return request.post<any, baseResponse>(API.SUPPLIER_URL, data);
  } else {
    //修改
    return request.put<any, baseResponse>(API.SUPPLIER_URL, data);
  }
};

//修改供应商状态[包括删除]
export const reqChangeSupplierStatus = (data: SupplierStatusRequest) =>
  request.patch<any, baseResponse>(API.SUPPLIER_STATUS_URL, data);

//供应商订单分页
export const reqSupplierOrders = (req: SupplierOrdersRequest) =>
  request.get<any, SupplierOrdersResponse>(API.SUPPLIER_ORDERS_URL, {
    params: req,
  });

//供应商订单删除
export const reqRemoveSupplierOrder = (id: string) =>
  request.delete<any, baseResponse>(API.SUPPLIER_ORDERS_URL , {params: {id:id}});

//供应商财务流水分页
export const reqSupplierTransactions = (req: SupplierTransactionPageRequest) =>
  request.get<any, PartnerTransactionsResponse>(API.SUPPLIER_TRANSACTION_URL, {
    params: req,
  });

//供应商财务流水记账
export const reqAddSupplierTransaction = (data: SupplierTransactionAddRequest) =>
  request.post<any, baseResponse>(API.SUPPLIER_TRANSACTION_URL, data);

export const reqSetSupplierReconciledDate = (data: { id: string; reconciled_until_date: string }) =>
  request.patch<any, baseResponse>(API.SUPPLIER_RECONCILED_DATE_URL, data);

export const reqSetSupplierDefaultTaxMode = (data: { id: string; default_tax_mode: PartnerDefaultTaxMode }) =>
  request.patch<any, baseResponse>(API.SUPPLIER_DEFAULT_TAX_MODE_URL, data);