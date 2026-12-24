import { parseToObject, request } from "@/.cool";
import type { OperatingEntityOption } from "@/types/operating-entity";

function stringField(row: UTSJSONObject, key: string): string {
	const value = row[key];
	return value == null ? "" : `${value}`.trim();
}

function boolField(row: UTSJSONObject, key: string): boolean {
	const value = row[key];
	return value == true || value == "true" || value == 1;
}

function numberField(row: UTSJSONObject, key: string): number {
	const value = row[key];
	if (typeof value == "number" && Number.isFinite(value)) return value as number;
	if (typeof value == "string" && (value as string).trim() != "") {
		const parsed = parseFloat(value as string);
		return Number.isFinite(parsed) ? parsed : 0;
	}
	return 0;
}

export function operatingEntityDisplayName(name: string, shortName: string): string {
	const s = shortName.trim();
	if (s != "") return s;
	return name.trim();
}

export async function fetchOperatingEntityOptions(
	status: string = "active"
): Promise<OperatingEntityOption[]> {
	const response = await request({
		url: "/operating-entity/options",
		method: "GET",
		data: { status: status.trim() != "" ? status.trim() : "active" }
	});
	if (response == null || !Array.isArray(response)) return [] as OperatingEntityOption[];
	const list: OperatingEntityOption[] = [];
	(response as any[]).forEach((raw: any) => {
		const row = parseToObject(raw);
		const id = stringField(row, "id");
		if (id != "") {
			list.push({
				id,
				code: stringField(row, "code"),
				name: stringField(row, "name"),
				short_name: stringField(row, "short_name"),
				taxpayer_type: stringField(row, "taxpayer_type"),
				is_default: boolField(row, "is_default"),
				status: stringField(row, "status"),
				sort_id: numberField(row, "sort_id")
			});
		}
	});
	return list;
}
