package code

import "strings"

const (
	// 入库单新版精简核心业务状态（取消计划单与分批收货，一步直达已入库）
	InboundStatusReceived = "已入库"

	// 入库单财务核验状态（驱动待核价工作台）
	InboundFinanceStatusPendingReview = "pending_review"
	InboundFinanceStatusApproved      = "approved"

	// 入库单类型编码（新单取消生产入库，仅保留采购/外协/退货）
	InboundTypeCodePurchase    = "purchase_inbound"
	InboundTypeCodeOutsourcing = "outsourcing_inbound"
	InboundTypeCodeReturn      = "return_inbound"
	InboundTypeCodeProduction  = "production_inbound" // 仅用于兼容历史单据只读识别

	// 入库单账务入账状态（采购/外协对应供应商应付，退货对应客户应收冲减）
	InboundLedgerStatusPending       = "pending"
	InboundLedgerStatusPosted        = "posted"
	InboundLedgerStatusAdjusted      = "adjusted"
	InboundLedgerStatusNotApplicable = "not_applicable"
)

// InboundTypeCodeFromLabel 将中文入库类型或编码规范为 ASCII 类型编码。
func InboundTypeCodeFromLabel(label string) string {
	switch strings.TrimSpace(label) {
	case "采购入库", InboundTypeCodePurchase:
		return InboundTypeCodePurchase
	case "外协入库", InboundTypeCodeOutsourcing:
		return InboundTypeCodeOutsourcing
	case "退货入库", InboundTypeCodeReturn:
		return InboundTypeCodeReturn
	case "生产入库", InboundTypeCodeProduction:
		return InboundTypeCodeProduction
	default:
		return ""
	}
}

// InboundTypeLabel 返回入库类型中文展示文案。
func InboundTypeLabel(typeCode, legacyType string) string {
	switch strings.TrimSpace(typeCode) {
	case InboundTypeCodePurchase:
		return "采购入库"
	case InboundTypeCodeOutsourcing:
		return "外协入库"
	case InboundTypeCodeReturn:
		return "退货入库"
	case InboundTypeCodeProduction:
		return "生产入库"
	default:
		return strings.TrimSpace(legacyType)
	}
}

// IsAllowedNewInboundType 判断是否为允许新建/编辑的入库单类型（已取消生产入库）。
func IsAllowedNewInboundType(label string) bool {
	switch InboundTypeCodeFromLabel(label) {
	case InboundTypeCodePurchase, InboundTypeCodeOutsourcing, InboundTypeCodeReturn:
		return true
	default:
		return false
	}
}

// IsSupplierPayableInboundType 判断是否为驱动供应商应付（supplier_transaction）的入库类型。
func IsSupplierPayableInboundType(typeCodeOrLabel string) bool {
	switch InboundTypeCodeFromLabel(typeCodeOrLabel) {
	case InboundTypeCodePurchase, InboundTypeCodeOutsourcing:
		return true
	default:
		return false
	}
}

// IsCustomerReturnInboundType 判断是否为驱动客户退货冲减应收（customer_transaction）的入库类型。
func IsCustomerReturnInboundType(typeCodeOrLabel string) bool {
	return InboundTypeCodeFromLabel(typeCodeOrLabel) == InboundTypeCodeReturn
}

// EffectiveInboundFinanceStatus 读取入库单财务核验状态（空值兼容历史老单视为已核验）。
func EffectiveInboundFinanceStatus(status string) string {
	if strings.TrimSpace(status) == InboundFinanceStatusPendingReview {
		return InboundFinanceStatusPendingReview
	}
	return InboundFinanceStatusApproved
}

// ComputeInboundPriceStatus 根据定价明细统计推导定价状态（与出库口径一致）。
func ComputeInboundPriceStatus(totalLines, unpricedLines int) string {
	if totalLines <= 0 || unpricedLines >= totalLines {
		return OutboundPriceStatusUnpriced
	}
	if unpricedLines > 0 {
		return OutboundPriceStatusPartialPriced
	}
	return OutboundPriceStatusFullyPriced
}

// 1.入库单状态值转换明文（兼容历史旧单展示）
func InboundReceiptStatusText(status int) (text string) {
	switch status {
	case 10:
		text = "待审核"
	case 20:
		text = "审核不通过"
	case 30:
		text = "审核通过"
	case 40:
		text = "未发货"
	case 60:
		text = "部分入库"
	case 70:
		text = "作废"
	case 80:
		text = "入库完成"
	default:
		text = "未知状态"
	}
	return
}

// 2.入库单状态明文转换值（兼容历史旧单）
func InboundReceiptStatusCode(text string) (code int) {
	switch text {
	case "待审核":
		code = 10
	case "审核不通过":
		code = 20
	case "审核通过":
		code = 30
	case "未发货":
		code = 40
	case "部分入库":
		code = 60
	case "作废":
		code = 70
	case "入库完成":
		code = 80
	default:
		code = 0
	}
	return
}

// 3.根据物料状态判断入库单状态（兼容历史单元测试）
func Material2InboundReceiptStatus(statuses map[string]int) (status string) {
	if len(statuses) == 0 {
		return ""
	}

	var hasCompleted, hasPartial, hasUnshipped, hasInTransit, hasVoid bool
	var fallback string
	activeDistinct := 0
	for k, c := range statuses {
		if c <= 0 {
			continue
		}
		if fallback == "" {
			fallback = k
		}
		switch k {
		case "作废":
			hasVoid = true
		case "入库完成":
			hasCompleted = true
			activeDistinct++
		case "部分入库":
			hasPartial = true
			activeDistinct++
		case "未发货":
			hasUnshipped = true
			activeDistinct++
		case "在途":
			hasInTransit = true
			activeDistinct++
		default:
			activeDistinct++
		}
	}

	if activeDistinct == 0 {
		if hasVoid {
			return "作废"
		}
		return ""
	}
	if hasPartial {
		return "部分入库"
	}
	if hasCompleted {
		if hasUnshipped || hasInTransit || activeDistinct > 1 {
			return "部分入库"
		}
		return "入库完成"
	}
	if hasUnshipped || hasInTransit {
		return "未发货"
	}
	return fallback
}
