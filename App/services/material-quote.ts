import { parseToObject, request } from "@/.cool";
import type {
	MaterialQuote,
	MaterialQuoteCostGroup,
	MaterialQuoteCostItem,
	NewCustomerMaterialItem,
	NewCustomerMaterialPage,
	NewCustomerMaterialRequest
} from "@/types/material-quote";

const BEIJING_OFFSET_SECONDS = 8 * 3600;
const OBJECT_ID_PATTERN = /^[a-fA-F0-9]{24}$/;

type CostSectionMeta = {
	code: string;
	name: string;
};

const COST_SECTION_ORDER: CostSectionMeta[] = [
	{ code: "material", name: "材料成本" },
	{ code: "process", name: "加工工序成本" },
	{ code: "labor_equipment", name: "人工/设备成本" },
	{ code: "quality", name: "质量成本" },
	{ code: "packing_logistics", name: "包装/物流成本" },
	{ code: "management", name: "管理成本" },
	{ code: "tooling", name: "模具/治具摊销" },
	{ code: "loss", name: "损耗成本" },
	{ code: "other", name: "其他成本" }
];

function stringField(row: UTSJSONObject, key: string): string {
	const value = row[key];
	return typeof value == "string" ? (value as string) : "";
}

function numberField(row: UTSJSONObject, key: string): number {
	const value = row[key];
	return typeof value == "number" && isFinite(value as number) ? (value as number) : 0;
}

function booleanField(row: UTSJSONObject, key: string, fallback: boolean = false): boolean {
	const value = row[key];
	return typeof value == "boolean" ? (value as boolean) : fallback;
}

export function isValidObjectId(value: string): boolean {
	return OBJECT_ID_PATTERN.test(value.trim());
}

export function beijingDateStartTimestamp(value: string): number {
	const parts = value.trim().split("-");
	if (parts.length != 3) return 0;
	const year = parseInt(parts[0], 10);
	const month = parseInt(parts[1], 10);
	const day = parseInt(parts[2], 10);
	if (isNaN(year) || isNaN(month) || isNaN(day) || month < 1 || month > 12 || day < 1 || day > 31) {
		return 0;
	}
	const utcMs = Date.UTC(year, month - 1, day, 0, 0, 0);
	const check = new Date(utcMs);
	if (
		isNaN(check.getTime()) ||
		check.getUTCFullYear() != year ||
		check.getUTCMonth() != month - 1 ||
		check.getUTCDate() != day
	) {
		return 0;
	}
	return Math.floor(utcMs / 1000) - BEIJING_OFFSET_SECONDS;
}

export function beijingDateEndTimestamp(value: string): number {
	const start = beijingDateStartTimestamp(value);
	return start > 0 ? start + 86399 : 0;
}

export function deliveryQuoteStatusLabel(status: string): string {
	const value = status.trim();
	if (value == "unquoted") return "未报价";
	if (value == "quoting") return "报价中";
	if (value == "quoted") return "已报价";
	if (value == "priced") return "已定价";
	return value != "" ? value : "—";
}

export function deliveryQuoteStatusTone(status: string): string {
	const value = status.trim();
	if (value == "priced") return "success";
	if (value == "quoted") return "info";
	if (value == "quoting") return "warn";
	return "muted";
}

export function materialQuoteStatusLabel(status: string): string {
	const value = status.trim();
	if (value == "draft") return "草稿";
	if (value == "submitted") return "已提交";
	if (value == "quoted") return "已报价";
	if (value == "priced") return "已定价";
	if (value == "void") return "已作废";
	return value != "" ? value : "—";
}

export function materialQuoteStatusTone(status: string): string {
	const value = status.trim();
	if (value == "priced") return "success";
	if (value == "quoted" || value == "submitted") return "info";
	if (value == "draft") return "warn";
	if (value == "void") return "danger";
	return "muted";
}

export function quoteModeLabel(mode: string): string {
	const value = mode.trim();
	if (value == "simple") return "简单报价";
	if (value == "detailed") return "详细报价";
	return value != "" ? value : "—";
}

export function quotePriceText(value: number): string {
	return Number.isFinite(value) && value > 0 ? value.toFixed(3) : "—";
}

export function quotePercentText(value: number): string {
	if (!Number.isFinite(value)) return "—";
	return `${parseFloat((value * 100).toFixed(3))}%`;
}

export function quoteCurrencyPrefix(currency: string): string {
	const value = currency.trim().toUpperCase();
	if (value == "" || value == "CNY" || value == "RMB") return "¥";
	return `${value} `;
}

function normalizeCostCategoryCode(code: string): string {
	const value = code.trim();
	if (value == "packing" || value == "logistics") return "packing_logistics";
	if (value == "tax") return "other";
	return value != "" ? value : "other";
}

function costSectionName(code: string, fallback: string): string {
	for (let i = 0; i < COST_SECTION_ORDER.length; i++) {
		if (COST_SECTION_ORDER[i].code == code) return COST_SECTION_ORDER[i].name;
	}
	const trimmed = fallback.trim();
	return trimmed != "" ? trimmed : "其他成本";
}

export function normalizeCostItem(value: any): MaterialQuoteCostItem {
	const row = parseToObject(value);
	return {
		index: numberField(row, "index"),
		category_code: stringField(row, "category_code"),
		category_name: stringField(row, "category_name"),
		name: stringField(row, "name"),
		enabled: booleanField(row, "enabled", false),
		custom: booleanField(row, "custom", false),
		amount: numberField(row, "amount"),
		remark: stringField(row, "remark")
	};
}

export function normalizeNewCustomerMaterialItem(value: any): NewCustomerMaterialItem {
	const row = parseToObject(value);
	return {
		id: stringField(row, "id"),
		customer_id: stringField(row, "customer_id"),
		customer_name: stringField(row, "customer_name"),
		material_id: stringField(row, "material_id"),
		material_name: stringField(row, "material_name"),
		material_model: stringField(row, "material_model"),
		material_specification: stringField(row, "material_specification"),
		material_unit: stringField(row, "material_unit"),
		first_delivery_time: numberField(row, "first_delivery_time"),
		first_delivery_order_code: stringField(row, "first_delivery_order_code"),
		first_delivery_quantity: numberField(row, "first_delivery_quantity"),
		first_delivery_price: numberField(row, "first_delivery_price"),
		quote_status: stringField(row, "quote_status"),
		latest_quote_id: stringField(row, "latest_quote_id"),
		latest_quote_no: stringField(row, "latest_quote_no"),
		latest_price: numberField(row, "latest_price")
	};
}

export function normalizeMaterialQuote(value: any): MaterialQuote {
	const row = parseToObject(value);
	const rawCostItems = row["cost_items"];
	const costItems = Array.isArray(rawCostItems)
		? (rawCostItems as any[]).map((item: any): MaterialQuoteCostItem => normalizeCostItem(item))
		: ([] as MaterialQuoteCostItem[]);
	const invalidReason = stringField(row, "source_invalid_reason");
	return {
		id: stringField(row, "id"),
		quote_no: stringField(row, "quote_no"),
		customer_id: stringField(row, "customer_id"),
		customer_name: stringField(row, "customer_name"),
		material_id: stringField(row, "material_id"),
		material_name: stringField(row, "material_name"),
		material_model: stringField(row, "material_model"),
		material_specification: stringField(row, "material_specification"),
		material_unit: stringField(row, "material_unit"),
		delivery_id: stringField(row, "delivery_id"),
		source_order_code: stringField(row, "source_order_code"),
		quote_mode: stringField(row, "quote_mode"),
		status: stringField(row, "status"),
		currency: stringField(row, "currency"),
		cost_items: costItems,
		simple_price: numberField(row, "simple_price"),
		total_cost: numberField(row, "total_cost"),
		profit_rate: numberField(row, "profit_rate"),
		profit_amount: numberField(row, "profit_amount"),
		tax_rate: numberField(row, "tax_rate"),
		tax_amount: numberField(row, "tax_amount"),
		final_price: numberField(row, "final_price"),
		total_amount: numberField(row, "total_amount"),
		valid_from: numberField(row, "valid_from"),
		valid_to: numberField(row, "valid_to"),
		remark: stringField(row, "remark"),
		source_valid: booleanField(row, "source_valid", invalidReason.trim() == ""),
		source_invalid_reason: invalidReason,
		creator_id: stringField(row, "creator_id"),
		creator_name: stringField(row, "creator_name"),
		created_at: numberField(row, "created_at"),
		updated_at: numberField(row, "updated_at")
	};
}

export function groupEnabledQuoteCostItems(items: MaterialQuoteCostItem[]): MaterialQuoteCostGroup[] {
	const enabledItems = items.filter((item: MaterialQuoteCostItem): boolean => item.enabled);
	if (enabledItems.length == 0) return [] as MaterialQuoteCostGroup[];

	const groups: MaterialQuoteCostGroup[] = [];
	const pushItem = (code: string, name: string, item: MaterialQuoteCostItem) => {
		let target: MaterialQuoteCostGroup | null = null;
		for (let i = 0; i < groups.length; i++) {
			if (groups[i].code == code) {
				target = groups[i];
				break;
			}
		}
		if (target == null) {
			target = {
				code,
				name,
				subtotal: 0,
				items: [] as MaterialQuoteCostItem[]
			};
			groups.push(target);
		}
		target.items.push(item);
		target.subtotal = parseFloat((target.subtotal + item.amount).toFixed(3));
	};

	for (let i = 0; i < COST_SECTION_ORDER.length; i++) {
		const section = COST_SECTION_ORDER[i];
		const matched = enabledItems
			.filter(
				(item: MaterialQuoteCostItem): boolean =>
					normalizeCostCategoryCode(item.category_code) == section.code
			)
			.sort((a: MaterialQuoteCostItem, b: MaterialQuoteCostItem): number => a.index - b.index);
		matched.forEach((item: MaterialQuoteCostItem) => {
			pushItem(section.code, section.name, item);
		});
	}

	const knownCodes = COST_SECTION_ORDER.map((item: CostSectionMeta): string => item.code);
	const extra = enabledItems
		.filter(
			(item: MaterialQuoteCostItem): boolean =>
				!knownCodes.includes(normalizeCostCategoryCode(item.category_code))
		)
		.sort((a: MaterialQuoteCostItem, b: MaterialQuoteCostItem): number => a.index - b.index);
	extra.forEach((item: MaterialQuoteCostItem) => {
		const code = normalizeCostCategoryCode(item.category_code);
		pushItem(code, costSectionName(code, item.category_name), item);
	});

	return groups;
}

export async function fetchNewCustomerMaterials(
	query: NewCustomerMaterialRequest
): Promise<NewCustomerMaterialPage> {
	const customerId = query.customer_id.trim();
	if (customerId == "") throw new Error("请先选择客户");
	if (!isValidObjectId(customerId)) throw new Error("客户标识无效，请重新选择");
	const startTime = query.start_time.trim();
	const endTime = query.end_time.trim();
	const startTs = beijingDateStartTimestamp(startTime);
	const endTs = beijingDateEndTimestamp(endTime);
	if (startTs <= 0 || endTs <= 0 || endTs < startTs) {
		throw new Error("请选择有效的首次交付日期范围，截止日期不能早于起始日期");
	}
	const page = query.page >= 1 ? Math.floor(query.page) : 1;
	const size = query.size >= 5 && query.size <= 100 ? Math.floor(query.size) : 20;
	const payload = {
		page,
		size,
		customer_id: customerId,
		start_time: startTime,
		end_time: endTime,
		quote_status: query.quote_status.trim(),
		material_name: query.material_name.trim(),
		material_model: query.material_model.trim()
	};
	const raw = await request({ url: "/material/new_delivery", method: "GET", data: payload });
	if (raw == null || typeof raw != "object" || Array.isArray(raw)) {
		throw new Error("客户新增物料报价响应为空，请重试");
	}
	const body = parseToObject(raw);
	const rawList = body["list"];
	if (rawList != null && !Array.isArray(rawList)) {
		throw new Error("客户新增物料报价列表格式异常");
	}
	const list = ((rawList ?? ([] as any[])) as any[]).map(
		(row: any): NewCustomerMaterialItem => normalizeNewCustomerMaterialItem(row)
	);
	return {
		total: numberField(body, "total"),
		list
	};
}

export async function fetchMaterialQuoteInfo(id: string): Promise<MaterialQuote> {
	const trimmed = id.trim();
	if (!isValidObjectId(trimmed)) throw new Error("报价单标识无效，请返回列表重新选择");
	const raw = await request({ url: "/material/quote/info", method: "GET", data: { id: trimmed } });
	if (raw == null || typeof raw != "object" || Array.isArray(raw)) {
		throw new Error("报价单详情响应为空，请重试");
	}
	return normalizeMaterialQuote(raw);
}
