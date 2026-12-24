export type OperatingEntityStatus = "active" | "disabled";
export type OperatingEntityTaxpayerType =
  | "general_taxpayer"
  | "small_scale"
  | "individual"
  | "other"
  | "";

export interface OperatingEntity {
  id: string;
  code: string;
  name: string;
  short_name: string;
  taxpayer_type: OperatingEntityTaxpayerType;
  taxpayer_type_label: string;
  unified_social_credit_identifier: string;
  legal_representative: string;
  address: string;
  contact: string;
  bank_name: string;
  bank_account: string;
  is_default: boolean;
  status: OperatingEntityStatus;
  status_label: string;
  sort_id: number;
  remark: string;
  creator_name?: string;
  created_at?: number;
  updated_at?: number;
}

export interface OperatingEntityOption {
  id: string;
  code: string;
  name: string;
  short_name: string;
  taxpayer_type: OperatingEntityTaxpayerType;
  is_default: boolean;
  status: OperatingEntityStatus;
  sort_id: number;
}

export interface OperatingEntityPageRequest {
  page: number;
  size: number;
  keyword?: string;
  status?: "" | OperatingEntityStatus;
  taxpayer_type?: OperatingEntityTaxpayerType;
}

export interface OperatingEntityPaginate {
  total: number;
  list: OperatingEntity[];
}

export interface OperatingEntityPageResponse {
  code: number;
  msg: string;
  data: OperatingEntityPaginate;
}

export interface OperatingEntityOptionsRequest {
  status?: "" | "active" | "disabled" | "all";
}

export interface OperatingEntityOptionsResponse {
  code: number;
  msg: string;
  data: OperatingEntityOption[];
}

export interface OperatingEntitySaveRequest {
  id?: string;
  code?: string;
  name: string;
  short_name?: string;
  taxpayer_type?: OperatingEntityTaxpayerType;
  unified_social_credit_identifier?: string;
  legal_representative?: string;
  address?: string;
  contact?: string;
  bank_name?: string;
  bank_account?: string;
  is_default?: boolean;
  sort_id?: number;
  remark?: string;
}

export interface OperatingEntitySaveResponse {
  code: number;
  msg: string;
  data?: OperatingEntity;
}

export interface OperatingEntityStatusRequest {
  id: string;
  status: OperatingEntityStatus;
}

export interface OperatingEntityDefaultRequest {
  id: string;
}

export interface OperatingEntityRemoveRequest {
  id: string;
}
