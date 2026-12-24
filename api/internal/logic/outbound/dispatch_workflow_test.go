package outbound

import (
	"api/model"
	"api/pkg/attachmentx"
	financeCode "api/pkg/code"
	"api/pkg/permissionx"
	"api/pkg/timex"
	"net/http"
	"testing"
	"time"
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
	if path, method := permissionx.Target("/outbound/recent-customers", http.MethodGet); path != "/customer/list" || method != http.MethodGet {
		t.Fatalf("unexpected target for recent-customers: %s %s", method, path)
	}
	if path, method := permissionx.Target("/material/price/latest", http.MethodPost); path != "/material/price" || method != http.MethodGet {
		t.Fatalf("unexpected target for material/price/latest: %s %s", method, path)
	}
}

func TestBeijingStartOfDayAndDispatchDepartureValidation(t *testing.T) {
	bjMidnight := time.Date(2026, 12, 24, 0, 0, 0, 0, timex.BeijingZone).Unix()
	bjNoon := time.Date(2026, 12, 24, 12, 30, 45, 0, timex.BeijingZone).Unix()

	// 极速开单：留空默认北京时间当日零时
	if got, msg := resolveDispatchDepartureTime("", bjNoon); msg != "" || got != bjMidnight {
		t.Fatalf("empty dispatch departure_time: got=(%d, %q), want=(%d, \"\")", got, msg, bjMidnight)
	}
	// 极速开单：合法 YYYY-MM-DD 转为北京时间当日零时
	if got, msg := resolveDispatchDepartureTime("2026-12-23", bjNoon); msg != "" || got != bjMidnight-86400 {
		t.Fatalf("valid yesterday date: got=(%d, %q)", got, msg)
	}
	// 极速开单：带时分秒/非法日历/时间戳字符串一律拒绝
	for _, invalid := range []string{"2026-12-24 12:30:45", "2026-02-30", "1735000000", "2026/12/24"} {
		if _, msg := resolveDispatchDepartureTime(invalid, bjNoon+10); msg == "" {
			t.Fatalf("expected invalid departure_time %q to be rejected", invalid)
		}
	}
	// 极速开单：未来日期拒绝
	if _, msg := resolveDispatchDepartureTime("2026-12-25", bjNoon); msg == "" {
		t.Fatal("expected future dispatch departure_time to be rejected")
	}

	// 极速开单修改：留空沿用原值（兼容老单非零时值），改非法串/未来日期拒绝，改合法 YYYY-MM-DD 转为北京时间零时
	legacyNonMidnight := bjMidnight - 86400 + 3600
	if got, msg := resolveUpdateDispatchDepartureTime("", legacyNonMidnight, bjNoon); msg != "" || got != legacyNonMidnight {
		t.Fatalf("update empty departure_time should preserve existing: got=(%d, %q)", got, msg)
	}
	if _, msg := resolveUpdateDispatchDepartureTime("2026-12-24 00:02:00", legacyNonMidnight, bjNoon); msg == "" {
		t.Fatal("expected datetime string departure_time to be rejected")
	}
	if _, msg := resolveUpdateDispatchDepartureTime("2026-12-25", legacyNonMidnight, bjNoon); msg == "" {
		t.Fatal("expected future departure_time to be rejected")
	}
	if got, msg := resolveUpdateDispatchDepartureTime("2026-12-24", legacyNonMidnight, bjNoon); msg != "" || got != bjMidnight {
		t.Fatalf("update to valid YYYY-MM-DD should pass: got=(%d, %q)", got, msg)
	}

	// 报表/列表日期区间：2026-11-30 13:00:00 签收单必须被 2026-11-01 ~ 2026-11-30 覆盖
	startUnix, endUnix, err := timex.ParseDateRange("2026-11-01", "2026-11-30", true)
	if err != nil {
		t.Fatalf("unexpected ParseDateRange error: %v", err)
	}
	afternoonReceipt := time.Date(2026, 11, 30, 13, 0, 0, 0, timex.BeijingZone).Unix()
	if afternoonReceipt < startUnix || afternoonReceipt > endUnix {
		t.Fatalf("expected 2026-11-30 13:00:00 (%d) inside [%d, %d]", afternoonReceipt, startUnix, endUnix)
	}
}
