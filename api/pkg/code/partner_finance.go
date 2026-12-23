package code

import (
	"fmt"
	"strings"
	"sync/atomic"
	"time"
)

const (
	PartnerKindSupplier = "supplier"
	PartnerKindCarrier  = "carrier"

	PartnerTxTypeOpeningAP        = "opening_ap"
	PartnerTxTypePurchaseAP       = "purchase_ap"
	PartnerTxTypeAPAdjustment     = "ap_adjustment"
	PartnerTxTypeFreightAP        = "freight_ap"
	PartnerTxTypePayment          = "payment"
	PartnerTxTypeReturnDebit      = "return_debit"
	PartnerTxTypeManualAdjustment = "manual_adjustment"

	PartnerSourceTypeManual         = "manual"
	PartnerSourceTypeInboundReceipt = "inbound_receipt"

	PartnerDirectionPayableIncrease = "payable_increase"
	PartnerDirectionPayableDecrease = "payable_decrease"

	PartnerTxStatusConfirmed = "confirmed"
	PartnerTxStatusReversed  = "reversed"
	PartnerTxStatusVoided    = "voided"
)

var partnerTxSeq uint64

func NextPartnerTransactionCode(kind string) string {
	now := time.Now()
	seq := atomic.AddUint64(&partnerTxSeq, 1) % 1000
	prefix := "PT"
	switch strings.ToLower(strings.TrimSpace(kind)) {
	case PartnerKindSupplier:
		prefix = "ST"
	case PartnerKindCarrier:
		prefix = "FT"
	}
	return fmt.Sprintf("%s-%s-%03d-%03d", prefix, now.Format("20060102-150405"), now.Nanosecond()/1e6, seq)
}

func ResolvePartnerTransactionDirection(txType, requestedDirection string) (direction string, ok bool) {
	switch strings.TrimSpace(txType) {
	case PartnerTxTypeOpeningAP, PartnerTxTypePurchaseAP, PartnerTxTypeFreightAP:
		return PartnerDirectionPayableIncrease, true
	case PartnerTxTypePayment, PartnerTxTypeReturnDebit:
		return PartnerDirectionPayableDecrease, true
	case PartnerTxTypeManualAdjustment, PartnerTxTypeAPAdjustment:
		switch strings.TrimSpace(requestedDirection) {
		case PartnerDirectionPayableIncrease, PartnerDirectionPayableDecrease:
			return strings.TrimSpace(requestedDirection), true
		default:
			return "", false
		}
	default:
		return "", false
	}
}

func PartnerTransactionLabel(txType string) string {
	switch strings.TrimSpace(txType) {
	case PartnerTxTypeOpeningAP:
		return "期初应付"
	case PartnerTxTypePurchaseAP:
		return "采购应付"
	case PartnerTxTypeAPAdjustment:
		return "应付调差"
	case PartnerTxTypeFreightAP:
		return "运费应付"
	case PartnerTxTypePayment:
		return "付款结算"
	case PartnerTxTypeReturnDebit:
		return "退货/扣款冲减"
	case PartnerTxTypeManualAdjustment:
		return "手工调账"
	default:
		return txType
	}
}
