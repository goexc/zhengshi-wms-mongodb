package code

import "strings"

const (
	// 出库单核心业务状态（精简为两态：已出库 -> 已签收）
	OutboundStatusDispatched = "已出库"
	OutboundStatusSigned     = "已签收"

	// 出库单财务核验状态（驱动待核价工作台）
	OutboundFinanceStatusPendingReview = "pending_review"
	OutboundFinanceStatusApproved      = "approved"
)

// OutboundStatusRange 出库单状态转范围列表
func OutboundStatusRange(status string) []string {
	switch strings.TrimSpace(status) {
	case OutboundStatusDispatched:
		return []string{OutboundStatusDispatched}
	case OutboundStatusSigned:
		return []string{OutboundStatusSigned}
	default:
		return nil
	}
}

// EffectiveOutboundFinanceStatus 读取历史或新单财务审核状态（空值兼容历史老单视为已核验）
func EffectiveOutboundFinanceStatus(status string) string {
	if strings.TrimSpace(status) == OutboundFinanceStatusPendingReview {
		return OutboundFinanceStatusPendingReview
	}
	return OutboundFinanceStatusApproved
}
