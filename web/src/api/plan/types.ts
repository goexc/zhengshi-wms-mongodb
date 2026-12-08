export type PlanType = "采购计划" | "生产计划";
export type PlanStatus = "执行中" | "已完成";

export interface PlansRequest {
  page: number;
  size: number;
  status: string;
}

export interface Plan {
  id: string;
  type: PlanType;
  status: PlanStatus;
  customer_id: string;
  customer_name: string;
  supplier_id: string;
  supplier_name: string;
  material_id: string;
  material_name: string;
  material_model: string;
  material_image: string;
  material_unit: string;
  material_quantity: number;
  deadline: number;
}

export interface PlanPaginate {
  total: number;
  list: Plan[];
}

export interface PlansResponse {
  code: number;
  msg: string;
  data: PlanPaginate;
}

export interface PlanAddRequest {
  id: string;
  type: PlanType;
  customer_id: string;
  supplier_id: string;
  material_id: string;
  material_quantity: number;
  deadline: number;
}

export interface PlanUpdateRequest {
  id: string;
  material_quantity: number;
  deadline: number;
}

export interface PlanStatusRequest {
  id: string;
  status: PlanStatus;
}
