import { parseToObject, request } from "@/.cool";
import type { CustomerDocument, CustomerDocumentPage, DocumentHistory, DocumentSummary } from "@/types/customer-documents";
import { emptyDocumentSummary } from "@/types/customer-documents";
import { materialImageUrl, previewMaterialImage } from "@/utils/material-image";
import { openWeb } from "@/uni_modules/cool-open-web";

function stringField(row: UTSJSONObject, key: string): string {
	const value = row[key];
	return typeof value == "string" ? (value as string) : "";
}

function numberField(row: UTSJSONObject, key: string): number {
	const value = row[key];
	return typeof value == "number" && isFinite(value as number) ? (value as number) : 0;
}

function stringArrayField(row: UTSJSONObject, key: string): string[] {
	const value = row[key];
	if (!Array.isArray(value)) return [] as string[];
	const result: string[] = [];
	(value as any[]).forEach((item: any) => {
		if (typeof item == "string" && (item as string).trim() != "") result.push(item as string);
	});
	return result;
}

function historyField(row: UTSJSONObject, key: string): DocumentHistory[] {
	const value = row[key];
	if (!Array.isArray(value)) return [] as DocumentHistory[];
	return (value as any[]).map((item: any): DocumentHistory => {
		const entry = parseToObject(item);
		return {
			action: stringField(entry, "action"),
			remark: stringField(entry, "remark"),
			time: numberField(entry, "time"),
			operator_name: stringField(entry, "operator_name")
		};
	});
}

export function normalizeDocumentSummary(value: any | null): DocumentSummary {
	if (value == null || typeof value != "object" || Array.isArray(value)) return emptyDocumentSummary();
	const row = parseToObject(value);
	return {
		count: numberField(row, "count"),
		amount: numberField(row, "amount"),
		pending_amount: numberField(row, "pending_amount"),
		overdue_amount: numberField(row, "overdue_amount"),
		redeemed_amount: numberField(row, "redeemed_amount"),
		voided_amount: numberField(row, "voided_amount"),
		amount_excluding_tax: numberField(row, "amount_excluding_tax"),
		tax_amount: numberField(row, "tax_amount"),
		total_amount: numberField(row, "total_amount")
	};
}

export function normalizeCustomerDocument(value: any): CustomerDocument {
	const row = parseToObject(value);
	return {
		id: stringField(row, "id"),
		customer_id: stringField(row, "customer_id"),
		customer_name: stringField(row, "customer_name"),
		operating_entity_id: stringField(row, "operating_entity_id"),
		operating_entity_name: stringField(row, "operating_entity_name"),
		operating_entity_short_name: stringField(row, "operating_entity_short_name"),
		bill_number: stringField(row, "bill_number"),
		invoice_number: stringField(row, "invoice_number"),
		amount: numberField(row, "amount"),
		received_date: numberField(row, "received_date"),
		issue_date: numberField(row, "issue_date"),
		due_date: numberField(row, "due_date"),
		redemption_date: numberField(row, "redemption_date"),
		invoice_date: numberField(row, "invoice_date"),
		tax_rate: numberField(row, "tax_rate"),
		amount_excluding_tax: numberField(row, "amount_excluding_tax"),
		tax_amount: numberField(row, "tax_amount"),
		total_amount: numberField(row, "total_amount"),
		status: stringField(row, "status"),
		annex: stringArrayField(row, "annex"),
		redemption_annex: stringArrayField(row, "redemption_annex"),
		remark: stringField(row, "remark"),
		version: numberField(row, "version"),
		transaction_id: stringField(row, "transaction_id"),
		creator_name: stringField(row, "creator_name"),
		created_at: numberField(row, "created_at"),
		updated_at: numberField(row, "updated_at"),
		history: historyField(row, "history")
	};
}

export function documentKind(value: string): string { return value == "invoice" ? "invoice" : "acceptance"; }
export function documentTitle(kind: string): string { return kind == "invoice" ? "销售开票" : "客户承兑"; }
export function documentDate(value: number): string {
 if (!Number.isFinite(value) || value <= 0) return "—";
 const date = new Date((value + 8 * 3600) * 1000);
 const month = date.getUTCMonth() + 1; const day = date.getUTCDate();
 return `${date.getUTCFullYear()}-${month < 10 ? '0' : ''}${month}-${day < 10 ? '0' : ''}${day}`;
}
export function documentStatus(status: string, dueDate: number): string {
 if (status == "pending") return dueDate > 0 && Math.floor((Date.now() / 1000 + 8 * 3600) / 86400) > Math.floor((dueDate + 8 * 3600) / 86400) ? "待兑付 · 已到期" : "待兑付";
 if (status == "redeemed") return "已到账";
 if (status == "active") return "有效";
 if (status == "voided") return "已作废";
 return status;
}
export function documentHistoryAction(value: string): string {
 if (value == "create") return "新增";
 if (value == "update") return "修改";
 if (value == "redeem") return "兑付到账";
 if (value == "void") return "作废";
 if (value == "reverse") return "撤销到账";
 return value;
}
export async function fetchCustomerDocuments(kind: string, customerId: string, keyword: string, status: string, page: number): Promise<CustomerDocumentPage> {
 if (kind != "acceptance" && kind != "invoice") throw new Error("台账类型无效");
 if (customerId != "" && !/^[a-fA-F0-9]{24}$/.test(customerId)) throw new Error("客户信息无效，请返回客户列表重新选择");
 const data = await request({ url: `/customer/${kind}`, method: "GET", data: { customer_id: customerId, keyword: keyword.trim(), status, page, size: 20 } });
 if (data == null || typeof data != "object" || Array.isArray(data)) throw new Error("台账响应为空，请重试");
 const body = parseToObject(data);
 const rawList = body["list"];
 if (rawList != null && !Array.isArray(rawList)) throw new Error("台账列表响应格式异常");
 const list = ((rawList ?? ([] as any[])) as any[]).map((row: any): CustomerDocument => normalizeCustomerDocument(row));
 return {
 	total: numberField(body, "total"),
 	list,
 	summary: normalizeDocumentSummary(body["summary"] ?? null)
 };
}
export async function fetchCustomerDocument(kind: string, id: string): Promise<CustomerDocument> {
 if (kind != "acceptance" && kind != "invoice") throw new Error("台账类型无效");
 if (!/^[a-fA-F0-9]{24}$/.test(id)) throw new Error("记录标识无效，请返回列表重新选择");
 const data = await request({ url: `/customer/${kind}/detail`, method: "GET", data: { id } });
 if (data == null || typeof data != "object" || Array.isArray(data)) throw new Error("详情响应为空，请重试");
 return normalizeCustomerDocument(data);
}
export function documentAttachmentLabel(reference: string): string {
 if (/\.(png|jpe?g|gif|webp|bmp)([?#].*)?$/i.test(reference.trim())) return "预览图片";
 if (/\.pdf([?#].*)?$/i.test(reference.trim())) return "打开 PDF";
 return "打开 / 下载文件";
}
export function openDocumentAttachment(reference: string): void {
 const url = materialImageUrl(reference);
 if (!url.startsWith("https://") && !url.startsWith("http://")) { uni.showToast({ title: "附件地址无效", icon: "none" }); return; }
 if (/\.(png|jpe?g|gif|webp|bmp)([?#].*)?$/i.test(reference.trim())) { previewMaterialImage(url); return; }
 if (!openWeb(url)) uni.showToast({ title: "无法打开，请检查系统浏览器", icon: "none" });
}
