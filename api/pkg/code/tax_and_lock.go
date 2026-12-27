package code

import (
	"fmt"
	"strings"
	"time"

	"github.com/shopspring/decimal"
)

const (
	// 二态单据计税口径（已核价/入账单据严格二态）：
	// tax_included: 含税（需开票），计入应收/应付，同时计入开票池
	// tax_excluded: 未税/无税（不开票，按未税价结算），计入应收/应付，剔除出开票池
	// 往来单位默认计税方式（四态）：
	// tax_unset:    未设置（新建往来单位与历史空值档案默认，财务录单/核价时需显性选择并二次确认）
	// tax_included: 默认含税（录单自动预选含税，仍可按单/按行切换）
	// tax_excluded: 默认未税（录单自动预选未税，仍可按单/按行切换）
	// tax_mixed:    混合（按单确认，录单不预设默认值，每次显性选择并核对确认）
	TaxModeUnset    = "tax_unset"
	TaxModeIncluded = "tax_included"
	TaxModeExcluded = "tax_excluded"
	TaxModeMixed    = "tax_mixed"

	// 单据人工锁标记
	LockFlagReconciled = "reconciled"
	LockFlagInvoiced   = "invoiced"
	LockFlagPaid       = "paid"

	// 单据修正审计类型
	RevisionDocOutbound = "outbound_order"
	RevisionDocInbound  = "inbound_receipt"

	RevisionActionCorrect        = "correct"
	RevisionActionRevise         = "revise"
	RevisionActionLock           = "lock"
	RevisionActionUnlock         = "unlock"
	RevisionActionDispatch       = "dispatch"
	RevisionActionReceipt        = "receipt"
	RevisionActionFinanceApprove = "finance_approve"
	RevisionActionFinanceReject  = "finance_reject"

	// 发票对账方向
	ReconcileSideSupplier = "supplier"
	ReconcileSideCustomer = "customer"

	// 历史自动补入库单号前缀
	AutoInboundCodePrefix = "AUTO_IN_"
)

var beijingZone = time.FixedZone("CST", 8*3600)

// NormalizeTaxMode 缺省或空字符串统一视为含税（兼容历史单据数据）。
func NormalizeTaxMode(mode string) (string, bool) {
	switch strings.TrimSpace(mode) {
	case "", TaxModeIncluded:
		return TaxModeIncluded, true
	case TaxModeExcluded:
		return TaxModeExcluded, true
	default:
		return "", false
	}
}

// ParseExplicitTaxMode 严格解析单据实际计税方式，仅接受 tax_included / tax_excluded。
func ParseExplicitTaxMode(mode string) (string, bool) {
	switch strings.TrimSpace(mode) {
	case TaxModeIncluded:
		return TaxModeIncluded, true
	case TaxModeExcluded:
		return TaxModeExcluded, true
	default:
		return "", false
	}
}

// EffectiveTaxMode 读历史已入账单据时使用，空值视同含税。
func EffectiveTaxMode(mode string) string {
	if strings.TrimSpace(mode) == TaxModeExcluded {
		return TaxModeExcluded
	}
	return TaxModeIncluded
}

// NormalizePartnerDefaultTaxMode 校验并归一化往来单位默认计税方式（四态；空值归为 tax_unset）。
func NormalizePartnerDefaultTaxMode(mode string) (string, bool) {
	switch strings.TrimSpace(mode) {
	case "", TaxModeUnset:
		return TaxModeUnset, true
	case TaxModeIncluded:
		return TaxModeIncluded, true
	case TaxModeExcluded:
		return TaxModeExcluded, true
	case TaxModeMixed:
		return TaxModeMixed, true
	default:
		return "", false
	}
}

// EffectivePartnerDefaultTaxMode 读取往来单位档案默认计税方式时使用，空值视同 tax_unset。
func EffectivePartnerDefaultTaxMode(mode string) string {
	switch strings.TrimSpace(mode) {
	case TaxModeIncluded:
		return TaxModeIncluded
	case TaxModeExcluded:
		return TaxModeExcluded
	case TaxModeMixed:
		return TaxModeMixed
	default:
		return TaxModeUnset
	}
}

// PartnerRequiresExplicitTaxConfirm 判断该往来单位在财务带价录单/核价时是否必须显性选择并二次确认含税/未税。
func PartnerRequiresExplicitTaxConfirm(mode string) bool {
	eff := EffectivePartnerDefaultTaxMode(mode)
	return eff == TaxModeUnset || eff == TaxModeMixed
}

// PartnerDefaultTaxModeLabel 返回往来单位默认计税方式中文标签。
func PartnerDefaultTaxModeLabel(mode string) string {
	switch EffectivePartnerDefaultTaxMode(mode) {
	case TaxModeIncluded:
		return "默认含税"
	case TaxModeExcluded:
		return "默认未税"
	case TaxModeMixed:
		return "混合（按单确认）"
	default:
		return "未设置"
	}
}

// ResolveDraftDocumentTaxMode 为仓库无价草稿单（待财务核价）派生初始计税方式：
// 仅当往来单位明确设置了含税/未税时带出，未设置/混合时留空待财务核价确定。
func ResolveDraftDocumentTaxMode(partnerDefault string) string {
	switch EffectivePartnerDefaultTaxMode(partnerDefault) {
	case TaxModeIncluded:
		return TaxModeIncluded
	case TaxModeExcluded:
		return TaxModeExcluded
	default:
		return ""
	}
}

// ResolvePricedDocumentTaxMode 为财务带价录单或核价审核解析单据表头计税方式（严格二态）。
// requiresTaxConfirm 为 false（例如不记应收不入票池的赠品出库）时不阻断。
func ResolvePricedDocumentTaxMode(reqTaxMode, partnerDefault string, requiresTaxConfirm bool) (string, string) {
	if strings.TrimSpace(reqTaxMode) != "" {
		norm, ok := ParseExplicitTaxMode(reqTaxMode)
		if !ok {
			return "", "计税方式不合法，仅支持含税或未税"
		}
		return norm, ""
	}
	if !requiresTaxConfirm {
		return EffectiveTaxMode(partnerDefault), ""
	}
	switch EffectivePartnerDefaultTaxMode(partnerDefault) {
	case TaxModeIncluded:
		return TaxModeIncluded, ""
	case TaxModeExcluded:
		return TaxModeExcluded, ""
	case TaxModeMixed:
		return "", "该往来单位为混合计税（按单确认），请明确选择本单含税或未税"
	default:
		return "", "该往来单位尚未设置默认计税方式，请明确选择本单含税或未税"
	}
}

// ResolveCorrectDocumentTaxMode 为单据售后修正解析表头计税方式。
// 更换了往来单位且请求未显式传 tax_mode 时，按新伙伴默认计税规则校验；未换伙伴时沿用原单据计税方式。
func ResolveCorrectDocumentTaxMode(reqTaxMode, existingDocTaxMode, nextPartnerDefault string, partnerChanged, requiresTaxConfirm bool) (string, string) {
	if strings.TrimSpace(reqTaxMode) != "" {
		norm, ok := ParseExplicitTaxMode(reqTaxMode)
		if !ok {
			return "", "计税方式不合法，仅支持含税或未税"
		}
		return norm, ""
	}
	if partnerChanged && requiresTaxConfirm {
		return ResolvePricedDocumentTaxMode("", nextPartnerDefault, true)
	}
	return EffectiveTaxMode(existingDocTaxMode), ""
}

// TaxModeLabel 返回单据计税方式中文标签。
func TaxModeLabel(mode string) string {
	if EffectiveTaxMode(mode) == TaxModeExcluded {
		return "未税（不开票）"
	}
	return "含税（需开票）"
}

// NormalizeLockFlags 校验并去重单据锁定标记。
func NormalizeLockFlags(flags []string) ([]string, error) {
	seen := make(map[string]bool, len(flags))
	out := make([]string, 0, len(flags))
	for _, raw := range flags {
		f := strings.TrimSpace(raw)
		if f == "" {
			continue
		}
		switch f {
		case LockFlagReconciled, LockFlagInvoiced, LockFlagPaid:
			if !seen[f] {
				seen[f] = true
				out = append(out, f)
			}
		default:
			return nil, fmt.Errorf("不支持的锁定标记: %s", f)
		}
	}
	return out, nil
}

// LockFlagLabel 返回锁定标记中文标签。
func LockFlagLabel(flag string) string {
	switch strings.TrimSpace(flag) {
	case LockFlagReconciled:
		return "已对账"
	case LockFlagInvoiced:
		return "已开票"
	case LockFlagPaid:
		return "已回款"
	default:
		return flag
	}
}

// MoneyToMinor 使用 decimal 将元金额四舍五入为整数分（避免浮点误差）。
func MoneyToMinor(amount float64) int64 {
	return decimal.NewFromFloat(amount).Shift(2).Round(0).IntPart()
}

// DecimalToMinor 将 decimal 元金额四舍五入为整数分。
func DecimalToMinor(amount decimal.Decimal) int64 {
	return amount.Shift(2).Round(0).IntPart()
}

// MinorToMoney 将整数分转换回 float64 元（仅在返回/展示边界使用）。
func MinorToMoney(minor int64) float64 {
	return decimal.NewFromInt(minor).Shift(-2).InexactFloat64()
}

// BillableLineAmountMinor 计算单行应纳入开票池的整数分金额。
// 未税/无税行固定返回 0。
func BillableLineAmountMinor(taxMode string, qty, price float64) int64 {
	if EffectiveTaxMode(taxMode) == TaxModeExcluded {
		return 0
	}
	line := decimal.NewFromFloat(qty).Mul(decimal.NewFromFloat(price))
	return DecimalToMinor(line)
}

// NormalizeRelatedCodes 清洗、去重关联单号备注列表。
func NormalizeRelatedCodes(codes []string) []string {
	seen := make(map[string]bool, len(codes))
	out := make([]string, 0, len(codes))
	for _, raw := range codes {
		c := strings.TrimSpace(raw)
		if c == "" || seen[c] {
			continue
		}
		seen[c] = true
		out = append(out, c)
	}
	return out
}

// BeijingDayKey 将 Unix 秒转换为北京时间自然日键 YYYYMMDD（便于按日比较截点）。
func BeijingDayKey(unixSec int64) int {
	if unixSec <= 0 {
		return 0
	}
	t := time.Unix(unixSec, 0).In(beijingZone)
	return t.Year()*10000 + int(t.Month())*100 + t.Day()
}

// BeijingMonthKey 将 Unix 秒转换为北京时间月份键 YYYY-MM。
func BeijingMonthKey(unixSec int64) string {
	if unixSec <= 0 {
		return ""
	}
	return time.Unix(unixSec, 0).In(beijingZone).Format("2006-01")
}

// IsOnOrBeforeBeijingDay 判断 bizTime 是否处于 cutoffTime 所在北京时间自然日及之前。
func IsOnOrBeforeBeijingDay(bizTime, cutoffTime int64) bool {
	if cutoffTime <= 0 || bizTime <= 0 {
		return false
	}
	return BeijingDayKey(bizTime) <= BeijingDayKey(cutoffTime)
}

// IsAutoInboundCode 判断是否为历史极速出库自动伪造的补入库单号。
func IsAutoInboundCode(code string) bool {
	return strings.HasPrefix(strings.TrimSpace(code), AutoInboundCodePrefix)
}
