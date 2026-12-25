import { request, parseToObject } from "@/.cool";
import type {
	OutboundQuery,
	OutboundOrder,
	OutboundPage,
	OutboundMaterial,
	OutboundDispatchSnapshot,
	OutboundDispatchUpdatePayload,
	OutboundCustomerMaterial,
	OutboundReceiptPayload,
	OutboundTotals,
	OutboundUnitTotal
} from "@/types/outbound";

function stringField(row: UTSJSONObject, key: string): string {
	const value = row[key];
	return typeof value == "string" ? (value as string) : "";
}

function numberField(row: UTSJSONObject, key: string): number | null {
	const value = row[key];
	return typeof value == "number" && isFinite(value as number) ? (value as number) : null;
}

function boolField(row: UTSJSONObject, key: string): boolean {
	const value = row[key];
	return typeof value == "boolean" ? (value as boolean) : false;
}

function stringArrayField(row: UTSJSONObject, key: string): string[] {
	const value = row[key];
	if (!Array.isArray(value)) return [] as string[];
	const result: string[] = [];
	(value as any[]).forEach((item: any) => {
		if (typeof item == "string" && (item as string).trim() != "") {
			result.push((item as string).trim());
		}
	});
	return result;
}

function dispatchSnapshotsField(row: UTSJSONObject, key: string): OutboundDispatchSnapshot[] {
	const value = row[key];
	if (!Array.isArray(value)) return [] as OutboundDispatchSnapshot[];
	return (value as any[]).map((raw: any): OutboundDispatchSnapshot => {
		const item = parseToObject(raw);
		return {
			index: numberField(item, "index") ?? 0,
			material_id: stringField(item, "material_id"),
			name: stringField(item, "name"),
			model: stringField(item, "model"),
			specification: stringField(item, "specification"),
			unit: stringField(item, "unit"),
			quantity: numberField(item, "quantity") ?? 0
		};
	});
}

export function normalizeOutboundOrder(value: any): OutboundOrder {
	const row = parseToObject(value);
	return {
		id: stringField(row, "id"),
		code: stringField(row, "code"),
		status: stringField(row, "status"),
		type: stringField(row, "type"),
		customer_id: stringField(row, "customer_id"),
		customer_name: stringField(row, "customer_name"),
		supplier_id: stringField(row, "supplier_id"),
		supplier_name: stringField(row, "supplier_name"),
		operating_entity_id: stringField(row, "operating_entity_id"),
		operating_entity_name: stringField(row, "operating_entity_name"),
		operating_entity_short_name: stringField(row, "operating_entity_short_name"),
		carrier_name: stringField(row, "carrier_name"),
		carrier_cost: numberField(row, "carrier_cost"),
		other_cost: numberField(row, "other_cost"),
		total_amount: numberField(row, "total_amount"),
		departure_time: numberField(row, "departure_time") ?? 0,
		receipt_time: numberField(row, "receipt_time") ?? 0,
		finance_status: stringField(row, "finance_status"),
		price_status: stringField(row, "price_status"),
		ar_status: stringField(row, "ar_status"),
		unpriced_line_count: numberField(row, "unpriced_line_count") ?? 0,
		revision_no: numberField(row, "revision_no") ?? 0,
		inventory_deducted: boolField(row, "inventory_deducted"),
		delivery_changed: boolField(row, "delivery_changed"),
		delivery_has_mark: boolField(row, "delivery_has_mark"),
		delivery_remark: stringField(row, "delivery_remark"),
		reject_reason: stringField(row, "reject_reason"),
		annex: stringArrayField(row, "annex"),
		dispatch_materials: dispatchSnapshotsField(row, "dispatch_materials"),
		remark: stringField(row, "remark")
	};
}

export function normalizeOutboundMaterial(value: any): OutboundMaterial {
	const row = parseToObject(value);
	const code = stringField(row, "order_code");
	return {
		id: stringField(row, "id"),
		order_code: code != "" ? code : stringField(row, "code"),
		material_id: stringField(row, "material_id"),
		index: numberField(row, "index") ?? 0,
		name: stringField(row, "name"),
		model: stringField(row, "model"),
		specification: stringField(row, "specification"),
		unit: stringField(row, "unit"),
		price: numberField(row, "price"),
		quantity: numberField(row, "quantity"),
		weight: numberField(row, "weight"),
		departure_date: numberField(row, "departure_date") ?? 0,
		receipt_date: numberField(row, "receipt_date") ?? 0
	};
}

export function normalizeCustomerMaterial(value: any): OutboundCustomerMaterial {
	const row = parseToObject(value);
	return {
		material_id: stringField(row, "material_id"),
		name: stringField(row, "name"),
		model: stringField(row, "model"),
		specification: stringField(row, "specification"),
		unit: stringField(row, "unit"),
		material: stringField(row, "material"),
		surface_treatment: stringField(row, "surface_treatment"),
		strength_grade: stringField(row, "strength_grade"),
		last_delivery_time: numberField(row, "last_delivery_time") ?? 0,
		delivery_count: numberField(row, "delivery_count") ?? 0
	};
}

export function outboundQuery(page: number = 1): OutboundQuery {
	return { page, size: 20, code: "", customer_id: "", model: "", status: "", type: "", pending_finance: 0 };
}

function cleanScannedText(raw: string): string {
	return raw
		.replace(/[\uFEFF\u200B-\u200D\u0000-\u0008\u000B\u000C\u000E-\u001F\u007F]/g, "")
		.trim();
}

function decodeUriPart(raw: string): string {
	const value = raw.trim();
	if (value == "") return "";
	try {
		const decoded = decodeURIComponent(value);
		return (decoded ?? value).trim();
	} catch (_) {
		return value;
	}
}

function isUnsupportedScanScheme(text: string): boolean {
	const lower = text.toLowerCase();
	return (
		lower.startsWith("http://") ||
		lower.startsWith("https://") ||
		lower.startsWith("weixin://") ||
		lower.startsWith("wxp://") ||
		lower.startsWith("alipays://") ||
		lower.startsWith("wifi:") ||
		lower.startsWith("mailto:") ||
		lower.startsWith("tel:")
	);
}

export function extractScanOrderCode(raw: string): string {
	const text = cleanScannedText(raw);
	if (text == "") return "";

	// 1. JSON 负载：{"code":"D-20261223-001"} / {"order_code":"..."} / {"orderCode":"..."}
	if (text.startsWith("{") && text.endsWith("}")) {
		let parsedJsonObject = false;
		try {
			const parsed = JSON.parse(text);
			if (parsed != null && typeof parsed == "object" && !Array.isArray(parsed)) {
				parsedJsonObject = true;
				const obj = parsed as UTSJSONObject;
				const keys: string[] = ["code", "order_code", "orderCode"];
				for (let i = 0; i < keys.length; i++) {
					const value = stringField(obj, keys[i]).trim();
					if (value != "") return value;
				}
			}
		} catch (_) {
			// 非合法 JSON，继续走后续规则解析
		}
		if (parsedJsonObject) return "";
	}

	// 2. URL 或查询参数：?code=... / &order_code=... / #code=...
	const queryMatch = text.match(/(?:^|[?&#])(?:order_?code|code)=([^&#\s]+)/i);
	if (queryMatch != null && queryMatch.length > 1) {
		const decoded = decodeUriPart(queryMatch[1] ?? "");
		if (decoded != "") return decoded;
	}

	// 3. 过滤不含单号参数的普通链接或支付/Wi-Fi 等无关码，避免误查后端
	if (isUnsupportedScanScheme(text)) {
		return "";
	}

	// 4. 带中文/英文标签的单行或多行文本（如 "出库单号：D-20261223-001\n客户：XX"）
	const labelMatch = text.match(
		/(?:出库单号|送货单号|单据编号|单据号|单号|order_?code|code)\s*[:：=]\s*([^\s,，;；"'`<>]+)/i
	);
	if (labelMatch != null && labelMatch.length > 1) {
		const labeled = (labelMatch[1] ?? "").trim();
		if (labeled != "") return labeled;
	}

	// 5. 多行纯文本取首个非空行；单行纯单号直接返回
	const lines = text.split(/\r?\n/);
	for (let i = 0; i < lines.length; i++) {
		const line = lines[i].trim();
		if (line != "") return line;
	}
	return "";
}

export async function getOutboundPage(query: OutboundQuery): Promise<OutboundPage> {
	const data = await request({ url: "/outbound/page", method: "GET", data: parseToObject(query) });
	if (data == null) throw new Error("出库单响应为空，请重试");
	const body = parseToObject(data);
	const total = numberField(body, "total");
	if (total == null || total < 0) throw new Error("出库单数量响应不完整");
	const rawList = body["list"];
	if (rawList != null && !Array.isArray(rawList)) throw new Error("出库单列表响应格式异常");
	const list = ((rawList ?? ([] as any[])) as any[]).map((row: any): OutboundOrder => normalizeOutboundOrder(row));
	return { total, list };
}

export async function getExactOutboundOrder(code: string): Promise<OutboundOrder | null> {
	const target = code.trim();
	if (target == "") return null;
	const targetUpper = target.toUpperCase();
	const MAX_LOOKUP_PAGES = 20;
	const query = outboundQuery();
	query.code = target; query.size = 50;
	// The endpoint searches partial codes. Never use its first item as the selected order.
	let caseInsensitiveMatch: OutboundOrder | null = null;
	while (query.page <= MAX_LOOKUP_PAGES) {
		const result = await getOutboundPage(query);
		const found = result.list.find((row: OutboundOrder): boolean => row.code == target);
		if (found != null) return found;
		if (caseInsensitiveMatch == null) {
			const fallback = result.list.find(
				(row: OutboundOrder): boolean => row.code.toUpperCase() == targetUpper
			);
			if (fallback != null) caseInsensitiveMatch = fallback;
		}
		if (result.list.length == 0 || query.page * query.size >= result.total) {
			return caseInsensitiveMatch;
		}
		query.page += 1;
	}
	return caseInsensitiveMatch;
}

function materialRows(data: any | null): OutboundMaterial[] {
	if (data != null && !Array.isArray(data)) throw new Error("出库明细响应格式异常");
	return ((data ?? ([] as any[])) as any[]).map((row: any): OutboundMaterial => normalizeOutboundMaterial(row));
}

export async function getOutboundMaterials(code: string): Promise<OutboundMaterial[]> {
	const data = await request({ url: "/outbound/materials", method: "GET", data: { order_code: code } });
	return materialRows(data).sort((a: OutboundMaterial, b: OutboundMaterial): number => a.index - b.index);
}

export async function getOutboundCustomerMaterials(
	customerID: string,
	keyword: string = "",
	limit: number = 50
): Promise<OutboundCustomerMaterial[]> {
	if (customerID.trim() == "") return [] as OutboundCustomerMaterial[];
	const data = await request({
		url: "/outbound/customer-materials",
		method: "GET",
		data: { customer_id: customerID.trim(), keyword: keyword.trim(), limit }
	});
	if (data != null && !Array.isArray(data)) throw new Error("客户常购物料响应格式异常");
	return ((data ?? ([] as any[])) as any[]).map(
		(row: any): OutboundCustomerMaterial => normalizeCustomerMaterial(row)
	);
}

export async function queryMaterialsForReceipt(
	model: string,
	name: string,
	specification: string
): Promise<OutboundCustomerMaterial[]> {
	const params: UTSJSONObject = { page: 1, size: 30 };
	if (model.trim() != "") params["model"] = model.trim();
	if (name.trim() != "") params["name"] = name.trim();
	if (specification.trim() != "") params["specification"] = specification.trim();
	const raw = await request({
		url: "/material",
		method: "GET",
		data: params
	});
	const body = parseToObject(raw);
	const list = body["list"];
	if (!Array.isArray(list)) return [] as OutboundCustomerMaterial[];
	return (list as any[]).map((item: any): OutboundCustomerMaterial => {
		const row = parseToObject(item);
		return {
			material_id: stringField(row, "id"),
			name: stringField(row, "name"),
			model: stringField(row, "model"),
			specification: stringField(row, "specification"),
			unit: stringField(row, "unit"),
			material: stringField(row, "material"),
			surface_treatment: stringField(row, "surface_treatment"),
			strength_grade: stringField(row, "strength_grade"),
			last_delivery_time: 0,
			delivery_count: 0
		};
	});
}

export async function searchMaterialsForReceipt(keyword: string): Promise<OutboundCustomerMaterial[]> {
	const kw = keyword.trim();
	const raw = await request({
		url: "/material",
		method: "GET",
		data: kw != "" ? { page: 1, size: 20, model: kw } : { page: 1, size: 20 }
	});
	const body = parseToObject(raw);
	const list = body["list"];
	const byModel: OutboundCustomerMaterial[] = Array.isArray(list)
		? (list as any[]).map((item: any): OutboundCustomerMaterial => {
				const row = parseToObject(item);
				return {
					material_id: stringField(row, "id"),
					name: stringField(row, "name"),
					model: stringField(row, "model"),
					specification: stringField(row, "specification"),
					unit: stringField(row, "unit"),
					material: stringField(row, "material"),
					surface_treatment: stringField(row, "surface_treatment"),
					strength_grade: stringField(row, "strength_grade"),
					last_delivery_time: 0,
					delivery_count: 0
				};
		  })
		: ([] as OutboundCustomerMaterial[]);
	if (kw == "" || byModel.length >= 10) return byModel;
	const rawName = await request({
		url: "/material",
		method: "GET",
		data: { page: 1, size: 20, name: kw }
	});
	const nameBody = parseToObject(rawName);
	const nameList = nameBody["list"];
	if (!Array.isArray(nameList)) return byModel;
	const seen: string[] = byModel.map((item: OutboundCustomerMaterial): string => item.material_id);
	(nameList as any[]).forEach((item: any) => {
		const row = parseToObject(item);
		const id = stringField(row, "id");
		if (id != "" && !seen.includes(id)) {
			seen.push(id);
			byModel.push({
				material_id: id,
				name: stringField(row, "name"),
				model: stringField(row, "model"),
				specification: stringField(row, "specification"),
				unit: stringField(row, "unit"),
				material: stringField(row, "material"),
				surface_treatment: stringField(row, "surface_treatment"),
				strength_grade: stringField(row, "strength_grade"),
				last_delivery_time: 0,
				delivery_count: 0
			});
		}
	});
	return byModel;
}

export async function submitOutboundReceipt(payload: OutboundReceiptPayload): Promise<void> {
	await request({
		url: "/outbound/receipt",
		method: "PATCH",
		data: parseToObject(payload)
	});
}

export async function updateOutboundDispatch(payload: OutboundDispatchUpdatePayload): Promise<void> {
	await request({
		url: "/outbound/dispatch",
		method: "PATCH",
		data: parseToObject(payload)
	});
}

export async function getOutboundSummary(customerID: string, startDate: string, endDate: string): Promise<OutboundMaterial[]> {
	const data = await request({ url: "/outbound/summary", method: "GET", data: { customer_id: customerID, start_date: startDate.trim(), end_date: endDate.trim() } });
	return materialRows(data).sort((a: OutboundMaterial, b: OutboundMaterial): number => {
		if (a.receipt_date != b.receipt_date) return b.receipt_date - a.receipt_date;
		if (a.order_code != b.order_code) return a.order_code > b.order_code ? 1 : -1;
		return a.index - b.index;
	});
}

export function outboundLineAmount(row: OutboundMaterial): number | null {
	if (row.price == null || row.quantity == null) return null;
	return row.price * row.quantity;
}

export function summarizeOutbound(rows: OutboundMaterial[]): OutboundTotals {
	const codes: string[] = [];
	const units: OutboundUnitTotal[] = [];
	let amount = 0;
	let hasMissingAmount = false;
	let hasMissingQuantity = false;
	rows.forEach((row: OutboundMaterial) => {
		if (!codes.includes(row.order_code)) codes.push(row.order_code);
		const line = outboundLineAmount(row);
		if (line == null) hasMissingAmount = true;
		else amount += line;
		if (row.quantity == null) { hasMissingQuantity = true; return; }
		const rawUnit = row.unit.trim();
		const unit = rawUnit == "" || rawUnit == "-" || rawUnit == "—" ? "" : rawUnit;
		const target = units.find((item: OutboundUnitTotal): boolean => item.unit == unit);
		if (target == null) units.push({ unit, quantity: row.quantity });
		else target.quantity += row.quantity;
	});
	return { orderCount: codes.length, lineCount: rows.length, amount: hasMissingAmount ? null : amount, units, hasMissingQuantity };
}

export function outboundDateTimestamp(value: string): number {
	const parts = value.split("-");
	if (parts.length != 3) return 0;
	const year = parseInt(parts[0], 10), month = parseInt(parts[1], 10), day = parseInt(parts[2], 10);
	if (isNaN(year) || isNaN(month) || isNaN(day) || month < 1 || month > 12 || day < 1 || day > 31) return 0;
	const utcMs = Date.UTC(year, month - 1, day, 0, 0, 0);
	const check = new Date(utcMs);
	if (isNaN(check.getTime()) || check.getUTCFullYear() != year || check.getUTCMonth() != month - 1 || check.getUTCDate() != day) return 0;
	return Math.floor(utcMs / 1000) - 8 * 3600;
}
