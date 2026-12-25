export type OutboundQuery = {
	page: number; size: number; code: string; customer_id: string; model: string;
	status: string; type: string; pending_finance: number; operating_entity_id?: string;
};

export type OutboundDispatchSnapshot = {
	index: number;
	material_id: string;
	name: string;
	model: string;
	specification: string;
	unit: string;
	quantity: number;
};

export type OutboundOrder = {
	id: string; code: string; status: string; type: string;
	customer_id: string; customer_name: string; supplier_id: string; supplier_name: string;
	operating_entity_id: string; operating_entity_name: string; operating_entity_short_name: string;
	carrier_name: string; carrier_cost: number | null; other_cost: number | null;
	total_amount: number | null; departure_time: number; receipt_time: number;
	finance_status: string; price_status: string; ar_status: string;
	unpriced_line_count: number; revision_no: number; inventory_deducted: boolean;
	delivery_changed: boolean; delivery_has_mark: boolean; delivery_remark: string;
	reject_reason: string; annex: string[];
	dispatch_materials: OutboundDispatchSnapshot[];
	remark: string;
};

export type OutboundPage = { total: number; list: OutboundOrder[] };

export type OutboundMaterial = {
	id: string; order_code: string; material_id: string; index: number;
	name: string; model: string; specification: string; unit: string;
	price: number | null; quantity: number | null; weight: number | null;
	departure_date: number; receipt_date: number;
};

export type OutboundCustomerMaterial = {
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
};

export type OutboundReceiptMaterialItem = {
	material_id: string;
	quantity: number;
};

export type OutboundReceiptPayload = {
	code: string;
	revision_no: number;
	receipt_time: number;
	annex: string[];
	materials: OutboundReceiptMaterialItem[];
	delivery_has_mark: boolean;
	delivery_remark: string;
};

export type OutboundDispatchUpdatePayload = {
	code: string;
	revision_no: number;
	type: string;
	customer_id: string;
	operating_entity_id?: string;
	departure_time: string;
	remark: string;
	materials: OutboundReceiptMaterialItem[];
};

export type ReceiptEditLine = {
	key: string;
	material_id: string;
	name: string;
	model: string;
	specification: string;
	unit: string;
	original_quantity: number | null;
	quantity: number;
	quantity_text: string;
};

export type OutboundStatusTab = {
	label: string;
	status: string;
};

export type OutboundDetailOpenEvent = {
	order: OutboundOrder;
	highlightModel: string;
	orders: OutboundOrder[];
	index: number;
};

export type OutboundUnitTotal = { unit: string; quantity: number };
export type OutboundTotals = {
	orderCount: number; lineCount: number; amount: number | null;
	units: OutboundUnitTotal[]; hasMissingQuantity: boolean;
};

export type CustomerChoice = {
	id: string;
	name: string;
	code: string;
	operating_entity_id?: string;
	operating_entity_name?: string;
	operating_entity_short_name?: string;
};
