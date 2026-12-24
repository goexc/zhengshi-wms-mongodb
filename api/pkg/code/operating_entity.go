package code

import (
	"crypto/sha256"
	"encoding/hex"
	"strings"
	"unicode"
)

const (
	// 经营主体状态（ASCII code）
	OperatingEntityStatusActive   = "active"
	OperatingEntityStatusDisabled = "disabled"

	// 纳税人类型（ASCII code）
	TaxpayerTypeGeneral    = "general_taxpayer"
	TaxpayerTypeSmallScale = "small_scale"
	TaxpayerTypeIndividual = "individual"
	TaxpayerTypeOther      = "other"
)

// NormalizeOperatingEntityStatus 校验并归一化经营主体状态。
func NormalizeOperatingEntityStatus(raw string) (string, bool) {
	switch strings.ToLower(strings.TrimSpace(raw)) {
	case OperatingEntityStatusActive, "启用":
		return OperatingEntityStatusActive, true
	case OperatingEntityStatusDisabled, "停用":
		return OperatingEntityStatusDisabled, true
	default:
		return "", false
	}
}

// OperatingEntityStatusLabel 返回经营主体状态中文展示文案。
func OperatingEntityStatusLabel(status string) string {
	switch strings.ToLower(strings.TrimSpace(status)) {
	case OperatingEntityStatusDisabled:
		return "停用"
	default:
		return "启用"
	}
}

// NormalizeTaxpayerType 校验并归一化纳税人类型（空值允许）。
func NormalizeTaxpayerType(raw string) (string, bool) {
	switch strings.ToLower(strings.TrimSpace(raw)) {
	case "":
		return "", true
	case TaxpayerTypeGeneral, "一般纳税人":
		return TaxpayerTypeGeneral, true
	case TaxpayerTypeSmallScale, "小规模纳税人":
		return TaxpayerTypeSmallScale, true
	case TaxpayerTypeIndividual, "个体工商户":
		return TaxpayerTypeIndividual, true
	case TaxpayerTypeOther, "其他":
		return TaxpayerTypeOther, true
	default:
		return "", false
	}
}

// TaxpayerTypeLabel 返回纳税人类型中文展示文案。
func TaxpayerTypeLabel(taxpayerType string) string {
	switch strings.ToLower(strings.TrimSpace(taxpayerType)) {
	case TaxpayerTypeGeneral:
		return "一般纳税人"
	case TaxpayerTypeSmallScale:
		return "小规模纳税人"
	case TaxpayerTypeIndividual:
		return "个体工商户"
	case TaxpayerTypeOther:
		return "其他"
	default:
		return ""
	}
}

// OperatingEntityDisplayName 列表/卡片紧凑展示名称（优先简称，缺省用全称）。
func OperatingEntityDisplayName(fullName, shortName string) string {
	if s := strings.TrimSpace(shortName); s != "" {
		return s
	}
	return strings.TrimSpace(fullName)
}

// OperatingEntityPrintTitle 送货单/对账单抬头名称（优先全称，缺省用简称）。
func OperatingEntityPrintTitle(fullName, shortName string) string {
	if f := strings.TrimSpace(fullName); f != "" {
		return f
	}
	return strings.TrimSpace(shortName)
}

// ResolveDeliveryPrintTitle 解析送货单打印抬头：
// 单据主体全称快照 -> 单据主体简称快照 -> 客户默认主体全称 -> 系统默认企业名称。
func ResolveDeliveryPrintTitle(orderEntityName, orderEntityShortName, partnerEntityName, systemCompanyName string) string {
	for _, candidate := range []string{
		orderEntityName,
		orderEntityShortName,
		partnerEntityName,
		systemCompanyName,
	} {
		if trimmed := strings.TrimSpace(candidate); trimmed != "" {
			return trimmed
		}
	}
	return ""
}

// OperatingEntityNameFingerprint 生成经营主体名称归一化指纹，避免全角/空格差异产生重复主体。
func OperatingEntityNameFingerprint(name string) string {
	var b strings.Builder
	for _, r := range strings.TrimSpace(name) {
		if unicode.IsSpace(r) {
			continue
		}
		b.WriteRune(unicode.ToLower(r))
	}
	sum := sha256.Sum256([]byte("operating_entity:" + b.String()))
	return hex.EncodeToString(sum[:])
}
