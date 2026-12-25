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

export function formatUnit(value: string | null): string {
	const text = (value ?? "").trim();
	if (text == "" || text == "-" || text == "—") return "";
	return text;
}

export function formatDate(value: number): string {
	if (value <= 0 || !Number.isFinite(value)) return "—";
	const p = toBeijingDateParts(value);
	return `${p.year}-${`${p.month}`.padStart(2, "0")}-${`${p.day}`.padStart(2, "0")}`;
}

export function formatShortDate(value: number): string {
	if (value <= 0 || !Number.isFinite(value)) return "—";
	const p = toBeijingDateParts(value);
	return `${`${p.month}`.padStart(2, "0")}-${`${p.day}`.padStart(2, "0")}`;
}

export function formatDateTime(value: number): string {
	if (value <= 0 || !Number.isFinite(value)) return "—";
	const p = toBeijingDateParts(value);
	return `${p.year}-${`${p.month}`.padStart(2, "0")}-${`${p.day}`.padStart(2, "0")} ${`${p.hours}`.padStart(2, "0")}:${`${p.minutes}`.padStart(2, "0")}:${`${p.seconds}`.padStart(2, "0")}`;
}

const COMPANY_LEGAL_SUFFIXES: string[] = [
	"有限责任公司",
	"股份有限公司",
	"责任有限公司",
	"有限公司"
];

const COMPANY_COMPOUND_PREFIXES: string[] = [
	"机械科技",
	"机械制造",
	"机械设备",
	"机械配件",
	"机械加工",
	"机械装备",
	"智能科技",
	"智能制造",
	"智能装备",
	"智能设备",
	"电子科技",
	"信息科技",
	"网络科技",
	"环保科技",
	"农业科技",
	"新能源科技",
	"能源科技",
	"生物科技",
	"医疗科技",
	"光电科技",
	"自动化科技",
	"新材料科技",
	"材料科技",
	"食品科技",
	"高科技",
	"科技发展",
	"实业发展",
	"贸易发展",
	"农业装备",
	"农业机械",
	"农牧机械",
	"食品机械",
	"工程机械",
	"通用机械",
	"专用机械",
	"重工机械",
	"重型机械",
	"液压机械",
	"包装机械",
	"工业装备",
	"汽车零部件",
	"汽车零配件",
	"汽车部件",
	"汽车配件",
	"零部件",
	"零配件",
	"金属制品",
	"五金制品",
	"塑料制品",
	"橡胶制品",
	"机电设备",
	"自动化设备",
	"环保设备",
	"食品设备",
	"电力设备",
	"五金机电",
	"五金交电",
	"装备制造",
	"设备制造",
	"模具制造",
	"金属材料",
	"包装材料",
	"建筑材料",
	"新材料",
	"建筑工程",
	"建设工程",
	"安装工程",
	"环保工程",
	"机电工程",
	"进出口贸易",
	"国际贸易",
	"供应链管理",
	"供应链",
	"仓储物流",
	"物流科技",
	"实业集团",
	"科技集团",
	"机械集团",
	"控股集团",
	"科技",
	"机械",
	"制造",
	"工贸",
	"商贸",
	"经贸",
	"贸易",
	"实业",
	"机电",
	"五金",
	"物流",
	"货运",
	"运输",
	"装备",
	"设备",
	"工程",
	"包装",
	"汽车",
	"农业",
	"集团"
];

const COMPANY_STANDALONE_SUFFIXES: string[] = [
	"集团股份有限公司",
	"集团有限责任公司",
	"集团有限公司",
	"（集团）股份有限公司",
	"(集团)股份有限公司",
	"（集团）有限责任公司",
	"(集团)有限责任公司",
	"（集团）有限公司",
	"(集团)有限公司",
	"股份有限公司",
	"有限责任公司",
	"责任有限公司",
	"有限公司",
	"股份公司",
	"（有限合伙）",
	"(有限合伙)",
	"（普通合伙）",
	"(普通合伙)",
	"（个人独资）",
	"(个人独资)"
];

const MATERIAL_PRICE_EXTRA_KEYWORDS: string[] = [
	"零部件",
	"零配件",
	"股份",
	"科技",
	"机械",
	"制造",
	"部件",
	"汽车",
	"农业",
	"装备",
	"工贸",
	"山东省",
	"山东",
	"潍坊市",
	"潍坊",
	"诸城市",
	"诸城"
];

export function sortKeywordsLongestFirst(keywords: string[]): string[] {
	const unique: string[] = [];
	for (let i = 0; i < keywords.length; i++) {
		const word = keywords[i].trim();
		if (word != "" && unique.indexOf(word) < 0) {
			unique.push(word);
		}
	}
	unique.sort((a: string, b: string): number => b.length - a.length);
	return unique;
}

function applyOrderedKeywords(value: string, orderedKeywords: string[]): string {
	let result = value;
	for (let i = 0; i < orderedKeywords.length; i++) {
		const keyword = orderedKeywords[i];
		if (result.indexOf(keyword) >= 0) {
			result = result.split(keyword).join("");
		}
	}
	return result.trim();
}

export function stripKeywordsLongestFirst(value: string, keywords: string[]): string {
	const text = value.trim();
	if (text == "") return "";
	return applyOrderedKeywords(text, sortKeywordsLongestFirst(keywords));
}

function buildCompanyNameKeywords(): string[] {
	const raw: string[] = [];
	for (let i = 0; i < COMPANY_STANDALONE_SUFFIXES.length; i++) {
		raw.push(COMPANY_STANDALONE_SUFFIXES[i]);
	}
	for (let i = 0; i < COMPANY_COMPOUND_PREFIXES.length; i++) {
		const prefix = COMPANY_COMPOUND_PREFIXES[i];
		for (let j = 0; j < COMPANY_LEGAL_SUFFIXES.length; j++) {
			raw.push(prefix + COMPANY_LEGAL_SUFFIXES[j]);
		}
	}
	return sortKeywordsLongestFirst(raw);
}

function buildMaterialPriceCustomerKeywords(baseKeywords: string[]): string[] {
	const raw: string[] = [];
	for (let i = 0; i < baseKeywords.length; i++) {
		raw.push(baseKeywords[i]);
	}
	for (let i = 0; i < MATERIAL_PRICE_EXTRA_KEYWORDS.length; i++) {
		raw.push(MATERIAL_PRICE_EXTRA_KEYWORDS[i]);
	}
	return sortKeywordsLongestFirst(raw);
}

const COMPANY_NAME_KEYWORDS: string[] = buildCompanyNameKeywords();
const MATERIAL_PRICE_CUSTOMER_KEYWORDS: string[] =
	buildMaterialPriceCustomerKeywords(COMPANY_NAME_KEYWORDS);

export function companyName(value: string): string {
	const name = value.trim();
	if (name == "") return "";
	if (name.indexOf("公司") < 0 && name.indexOf("合伙") < 0 && name.indexOf("独资") < 0) {
		return name;
	}
	const shortened = applyOrderedKeywords(name, COMPANY_NAME_KEYWORDS);
	return shortened == "" ? name : shortened;
}

// 保留物料历史报价的行业与地域精简规则，并统一按关键词长度降序优先裁剪长词。
export function materialPriceCustomerName(value: string | null): string {
	const name = (value ?? "").trim();
	if (name == "") return "未指定客户";
	const shortened = applyOrderedKeywords(name, MATERIAL_PRICE_CUSTOMER_KEYWORDS);
	return shortened == "" ? name : shortened;
}
