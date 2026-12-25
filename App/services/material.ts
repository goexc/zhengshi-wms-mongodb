import { parse, parseToObject, request } from "@/.cool";
import type {
	Material, MaterialPage,
	MaterialPagePayload, MaterialPageRequest, MaterialPrice,
	MaterialRequest
} from "@/types/material";

function stringField(row: UTSJSONObject, key: string): string {
	const value = row[key];
	return typeof value == "string" ? (value as string) : "";
}

function numberField(row: UTSJSONObject, key: string): number {
	const value = row[key];
	return typeof value == "number" && Number.isFinite(value as number) ? (value as number) : 0;
}

function boolField(row: UTSJSONObject, key: string, fallback: boolean = true): boolean {
	const value = row[key];
	return typeof value == "boolean" ? (value as boolean) : fallback;
}

function normalizeMaterialPrices(raw: any | null): MaterialPrice[] {
	if (!Array.isArray(raw)) return [] as MaterialPrice[];
	return (raw as any[]).map((entry: any): MaterialPrice => {
		const row = parseToObject(entry);
		return {
			price: numberField(row, "price"),
			since: numberField(row, "since"),
			customer_id: stringField(row, "customer_id"),
			customer_name: stringField(row, "customer_name"),
			source_type: stringField(row, "source_type"),
			source_quote_id: stringField(row, "source_quote_id"),
			source_delivery_id: stringField(row, "source_delivery_id"),
			source_valid: boolField(row, "source_valid", true),
			source_invalid_reason: stringField(row, "source_invalid_reason")
		};
	});
}

// WMS info omits prices; list responses include customer prices.
function normalizeMaterial(item: Material): Material {
	item.id = item.id ?? "";
	item.image = item.image ?? "";
	item.name = item.name ?? "";
	item.material = item.material ?? "";
	item.specification = item.specification ?? "";
	item.model = item.model ?? "";
	item.surface_treatment = item.surface_treatment ?? "";
	item.strength_grade = item.strength_grade ?? "";
	item.unit = item.unit ?? "";
	item.remark = item.remark ?? "";
	item.prices = item.prices ?? [];
	item.creator_name = item.creator_name ?? "";
	return item;
}

export function parseMaterialSnapshot(value: any | null): Material | null {
	if (value == null) return null;
	const row = parseToObject(value);
	const id = stringField(row, "id");
	const model = stringField(row, "model");
	const name = stringField(row, "name");
	if (id == "" && model == "" && name == "") return null;
	return {
		id,
		image: stringField(row, "image"),
		name,
		material: stringField(row, "material"),
		specification: stringField(row, "specification"),
		model,
		surface_treatment: stringField(row, "surface_treatment"),
		strength_grade: stringField(row, "strength_grade"),
		quantity: numberField(row, "quantity"),
		unit: stringField(row, "unit"),
		remark: stringField(row, "remark"),
		prices: normalizeMaterialPrices(row["prices"]),
		creator: stringField(row, "creator"),
		creator_name: stringField(row, "creator_name"),
		created_at: numberField(row, "created_at"),
		updated_at: numberField(row, "updated_at")
	};
}

export async function getMaterials(query: MaterialPageRequest): Promise<MaterialPage> {
	const raw = await request({ url: "/material", method: "GET", data: parseToObject(query) });
	const result = parse<MaterialPagePayload>(raw);
	if (result == null) throw new Error("物料列表响应为空，请重试");
	const list = (result.list ?? []).map((item: Material): Material => normalizeMaterial(item));
	return { total: result.total ?? 0, list } as MaterialPage;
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

export function extractScanMaterialModel(raw: string): string {
	const text = cleanScannedText(raw);
	if (text == "") return "";

	// 1. JSON 负载：{"model":"RGV2201350894"} / {"material_model":"..."} / {"materialModel":"..."}
	if (text.startsWith("{") && text.endsWith("}")) {
		let parsedJsonObject = false;
		try {
			const parsed = JSON.parse(text);
			if (parsed != null && typeof parsed == "object" && !Array.isArray(parsed)) {
				parsedJsonObject = true;
				const obj = parseToObject(parsed);
				const keys: string[] = ["model", "material_model", "materialModel", "code"];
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

	// 2. URL 或查询参数：?model=... / &material_model=... / #materialModel=...
	const queryMatch = text.match(/(?:^|[?&#])(?:material_?model|model)=([^&#\s]+)/i);
	if (queryMatch != null && queryMatch.length > 1) {
		const decoded = decodeUriPart(queryMatch[1] ?? "");
		if (decoded != "") return decoded;
	}

	// 3. 过滤不含型号参数的普通链接或支付/Wi-Fi 等无关码，避免误查后端
	if (isUnsupportedScanScheme(text)) {
		return "";
	}

	// 4. 带中文/英文标签的单行或多行文本（如 "物料型号：RGV2201350894\n名称：连杆"）
	const labelMatch = text.match(
		/(?:物料型号|物料编号|型号|图号|料号|material_?model|model)\s*[:：=]\s*([^\s,，;；"'`<>]+)/i
	);
	if (labelMatch != null && labelMatch.length > 1) {
		const labeled = (labelMatch[1] ?? "").trim();
		if (labeled != "") return labeled;
	}

	// 5. 多行纯文本取首个非空行；Web 端生成的纯型号二维码/条码直接返回
	const lines = text.split(/\r?\n/);
	for (let i = 0; i < lines.length; i++) {
		const line = lines[i].trim();
		if (line != "") return line;
	}
	return "";
}

// 与 Web MaterialModelRemoteSelect 一致：模糊发现编号，去重后由用户选择完整编号。
export async function findMaterialModels(keyword: string): Promise<string[]> {
	const query = keyword.trim();
	if (query == "") return [];
	const result = await getMaterials({ page: 1, size: 10, model: query });
	const models: string[] = [];
	result.list.forEach((item: Material) => {
		const model = item.model.trim();
		if (model != "" && !models.includes(model) && models.length < 10) models.push(model);
	});
	return models;
}

export async function getMaterial(id: string): Promise<Material> {
	const raw = await request({ url: "/material/info", method: "GET", data: { id } });
	const result = parse<Material>(raw);
	if (result == null || (result.id ?? "").length == 0) throw new Error("未找到物料资料");
	return normalizeMaterial(result);
}

export async function updateMaterial(form: MaterialRequest): Promise<void> {
	await request({ url: "/material", method: "PUT", data: parseToObject(form) });
}
