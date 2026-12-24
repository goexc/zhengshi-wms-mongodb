export type NewCustomerMaterialRequest = {
	page: number;
	size: number;
	customer_id: string;
	start_time: string;
	end_time: string;
	quote_status: string;
	material_name: string;
	material_model: string;
};

export type NewCustomerMaterialItem = {
	id: string;
	customer_id: string;
	customer_name: string;
	material_id: string;
	material_name: string;
	material_model: string;
	material_specification: string;
	material_unit: string;
	first_delivery_time: number;
	first_delivery_order_code: string;
	first_delivery_quantity: number;
	first_delivery_price: number;
	quote_status: string;
	latest_quote_id: string;
	latest_quote_no: string;
	latest_price: number;
};

export type NewCustomerMaterialPage = {
	total: number;
	list: NewCustomerMaterialItem[];
};

export type MaterialQuoteCostItem = {
	index: number;
	category_code: string;
	category_name: string;
	name: string;
	enabled: boolean;
	custom: boolean;
	amount: number;
	remark: string;
};

export type MaterialQuoteCostGroup = {
	code: string;
	name: string;
	subtotal: number;
	items: MaterialQuoteCostItem[];
};

export type MaterialQuote = {
	id: string;
	quote_no: string;
	customer_id: string;
	customer_name: string;
	material_id: string;
	material_name: string;
	material_model: string;
	material_specification: string;
	material_unit: string;
	delivery_id: string;
	source_order_code: string;
	quote_mode: string;
	status: string;
	currency: string;
	cost_items: MaterialQuoteCostItem[];
	simple_price: number;
	total_cost: number;
	profit_rate: number;
	profit_amount: number;
	tax_rate: number;
	tax_amount: number;
	final_price: number;
	total_amount: number;
	valid_from: number;
	valid_to: number;
	remark: string;
	source_valid: boolean;
	source_invalid_reason: string;
	creator_id: string;
	creator_name: string;
	created_at: number;
	updated_at: number;
};

export function emptyMaterialQuote(): MaterialQuote {
	return {
		id: "",
		quote_no: "",
		customer_id: "",
		customer_name: "",
		material_id: "",
		material_name: "",
		material_model: "",
		material_specification: "",
		material_unit: "",
		delivery_id: "",
		source_order_code: "",
		quote_mode: "detailed",
		status: "",
		currency: "CNY",
		cost_items: [] as MaterialQuoteCostItem[],
		simple_price: 0,
		total_cost: 0,
		profit_rate: 0,
		profit_amount: 0,
		tax_rate: 0,
		tax_amount: 0,
		final_price: 0,
		total_amount: 0,
		valid_from: 0,
		valid_to: 0,
		remark: "",
		source_valid: true,
		source_invalid_reason: "",
		creator_id: "",
		creator_name: "",
		created_at: 0,
		updated_at: 0
	};
}
