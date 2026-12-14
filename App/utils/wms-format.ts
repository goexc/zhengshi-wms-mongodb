const BEIJING_OFFSET_SECONDS = 8 * 3600;

export type BeijingDateParts = {
	year: number;
	month: number;
	day: number;
	hours: number;
	minutes: number;
	seconds: number;
};

export function toBeijingDateParts(unixSeconds: number): BeijingDateParts {
	const d = new Date((unixSeconds + BEIJING_OFFSET_SECONDS) * 1000);
	return {
		year: d.getUTCFullYear(),
		month: d.getUTCMonth() + 1,
		day: d.getUTCDate(),
		hours: d.getUTCHours(),
		minutes: d.getUTCMinutes(),
		seconds: d.getUTCSeconds()
	};
}

export function beijingTodayParts(nowMs: number = Date.now()): BeijingDateParts {
	return toBeijingDateParts(Math.floor(nowMs / 1000));
}

export function formatMoney(value: number | null, digits: number = 3): string {
	if (value == null || !Number.isFinite(value)) return "—";
	return value.toFixed(digits);
}

export function formatQuantity(value: number): string {
	return Number.isFinite(value) ? `${parseFloat(value.toFixed(6))}` : "—";
}

export function formatDate(value: number): string {
	if (value <= 0 || !Number.isFinite(value)) return "—";
	const p = toBeijingDateParts(value);
	return `${p.year}-${`${p.month}`.padStart(2, "0")}-${`${p.day}`.padStart(2, "0")}`;
}

export function formatDateTime(value: number): string {
	if (value <= 0 || !Number.isFinite(value)) return "—";
	const p = toBeijingDateParts(value);
	return `${p.year}-${`${p.month}`.padStart(2, "0")}-${`${p.day}`.padStart(2, "0")} ${`${p.hours}`.padStart(2, "0")}:${`${p.minutes}`.padStart(2, "0")}:${`${p.seconds}`.padStart(2, "0")}`;
}

export function companyName(value: string): string {
	return value.replace(/有限责任公司|有限公司/g, "");
}

// 沿用 Appx/name_encrypt 的去词顺序，仅用于客户价格中的名称展示。
export function materialPriceCustomerName(value: string | null): string {
	const name = (value ?? "").trim();
	if (name == "") return "未指定客户";
	const shortened = name
		.replace(/有限责任公司/g, "")
		.replace(/有限公司/g, "")
		.replace(/股份/g, "")
		.replace(/科技/g, "")
		.replace(/机械/g, "")
		.replace(/制造/g, "")
		.replace(/部件/g, "")
		.replace(/汽车/g, "")
		.replace(/农业/g, "")
		.replace(/装备/g, "")
		.replace(/工贸/g, "")
		.replace(/山东省/g, "")
		.replace(/山东/g, "")
		.replace(/潍坊市/g, "")
		.replace(/潍坊/g, "")
		.replace(/诸城市/g, "")
		.replace(/诸城/g, "")
		.trim();
	return shortened == "" ? name : shortened;
}
