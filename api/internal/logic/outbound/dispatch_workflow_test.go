package outbound

import (
	"api/model"
	"api/pkg/attachmentx"
	financeCode "api/pkg/code"
	"api/pkg/permissionx"
	"net/http"
	"testing"
)

func TestOutboundStatusRangeTwoStateOnly(t *testing.T) {
	if got := financeCode.OutboundStatusRange("已出库"); len(got) != 1 || got[0] != "已出库" {
		t.Fatalf("expected [已出库], got %v", got)
	}
	if got := financeCode.OutboundStatusRange("已签收"); len(got) != 1 || got[0] != "已签收" {
		t.Fatalf("expected [已签收], got %v", got)
	}
	for _, legacy := range []string{"", "预发货", "待拣货", "已拣货", "待打包", "已打包", "待称重", "已称重", "待出库"} {
		if got := financeCode.OutboundStatusRange(legacy); got != nil {
			t.Fatalf("retired status %q should return nil range, got %v", legacy, got)
		}
	}
	if got := financeCode.EffectiveOutboundFinanceStatus(""); got != financeCode.OutboundFinanceStatusApproved {
		t.Fatalf("empty legacy finance_status should default to approved, got %q", got)
	}
	if got := financeCode.EffectiveOutboundFinanceStatus(financeCode.OutboundFinanceStatusPendingReview); got != financeCode.OutboundFinanceStatusPendingReview {
		t.Fatalf("pending_review must be preserved, got %q", got)
	}
}

func TestHasDispatchDiff(t *testing.T) {
	base := []model.OutboundDispatchSnapshot{
		{Index: 1, MaterialId: "m1", Quantity: 10},
		{Index: 2, MaterialId: "m2", Quantity: 5.5},
	}
	same := []model.OutboundOrderMaterial{
		{MaterialId: "m2", Quantity: 5.5},
		{MaterialId: "m1", Quantity: 10},
	}
	if hasDispatchDiff(base, same) {
		t.Fatal("reordered identical lines should not report diff")
	}
	qtyChanged := []model.OutboundOrderMaterial{
		{MaterialId: "m1", Quantity: 8},
		{MaterialId: "m2", Quantity: 5.5},
	}
	if !hasDispatchDiff(base, qtyChanged) {
		t.Fatal("quantity change must report diff")
	}
	added := append(same, model.OutboundOrderMaterial{MaterialId: "m3", Quantity: 1})
	if !hasDispatchDiff(base, added) {
		t.Fatal("added material must report diff")
	}
	removed := []model.OutboundOrderMaterial{{MaterialId: "m1", Quantity: 10}}
	if !hasDispatchDiff(base, removed) {
		t.Fatal("removed material must report diff")
	}
}

func TestOutboundReceiptAttachmentScopeAndPermissionTargets(t *testing.T) {
	prefix, err := attachmentx.Prefix("outbound_receipt")
	if err != nil || prefix != "outbound/receipt/" {
		t.Fatalf("unexpected outbound_receipt prefix: %q err=%v", prefix, err)
	}
	if got := attachmentx.Scope("outbound/receipt/2026/12/a.jpg"); got != "outbound_receipt" {
		t.Fatalf("unexpected scope detection: %q", got)
	}
	if path, method := permissionx.Target("/outbound/customer-materials", http.MethodGet); path != "/material" || method != http.MethodGet {
		t.Fatalf("unexpected target for customer-materials: %s %s", method, path)
	}
	if path, method := permissionx.Target("/material/price/latest", http.MethodPost); path != "/material/price" || method != http.MethodGet {
		t.Fatalf("unexpected target for material/price/latest: %s %s", method, path)
	}
}
