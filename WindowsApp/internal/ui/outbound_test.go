package ui

import (
	"testing"
	"time"

	"zhengshi-wms-windowsapp/internal/api"
)

func TestOutboundStageMappingsMatchTwoStateWorkflow(t *testing.T) {
	want := []outboundStage{
		{Label: "待签收（已出库）", Status: "已出库", PendingFinance: 0},
		{Label: "待核价", Status: "已签收", PendingFinance: 1},
		{Label: "已签收", Status: "已签收", PendingFinance: 0},
		{Label: "全部队列", Status: "", PendingFinance: 0},
	}
	if len(outboundStages) != len(want) {
		t.Fatalf("outboundStages = %#v, want %#v", outboundStages, want)
	}
	for i := range want {
		if outboundStages[i] != want[i] {
			t.Fatalf("stage[%d] = %#v, want %#v", i, outboundStages[i], want[i])
		}
	}
}

func TestOutboundActionAvailabilityAndPriceVisibility(t *testing.T) {
	if !canReceiptOutbound(api.OutboundOrder{Status: "已出库"}) {
		t.Fatal("dispatched order should allow receipt")
	}
	if canReceiptOutbound(api.OutboundOrder{Status: "已签收"}) {
		t.Fatal("signed order should not allow receipt")
	}
	if !canFinanceApproveOutbound(api.OutboundOrder{Status: "已签收"}) {
		t.Fatal("signed order should allow finance approval")
	}
	if canFinanceApproveOutbound(api.OutboundOrder{Status: "已出库"}) {
		t.Fatal("dispatched order should not allow finance approval")
	}

	warehouseButtons := []api.Button{{Perms: "outbound:order:list"}, {Perms: "outbound:order:dispatch"}, {Perms: "outbound:order:receipt"}}
	if canViewOutboundPrice(warehouseButtons) {
		t.Fatal("warehouse role without price/finance button must not see outbound prices")
	}
	if !canViewOutboundPrice([]api.Button{{Perms: "outbound:price:view"}}) {
		t.Fatal("outbound:price:view must grant price visibility")
	}
	if !canViewOutboundPrice([]api.Button{{Perms: "outbound:order:finance_approve"}}) {
		t.Fatal("outbound:order:finance_approve must grant price visibility")
	}
	if !canEditUnsignedOutboundButton([]api.Button{{Perms: "outbound:order:receipt"}}) {
		t.Fatal("delivery role with outbound:order:receipt must be allowed to edit unsigned outbound orders")
	}
	if !canEditUnsignedOutboundButton([]api.Button{{Perms: "outbound:order:dispatch"}}) {
		t.Fatal("warehouse role with outbound:order:dispatch must be allowed to edit unsigned outbound orders")
	}

	if got := outboundProgress(api.OutboundOrder{Status: "已出库", RejectReason: "少一张附件"}); got != "待签收 / 财务退回" {
		t.Fatalf("outboundProgress rejected = %q", got)
	}
	if got := outboundProgress(api.OutboundOrder{Status: "已签收", FinanceStatus: "pending_review", DeliveryHasMark: true}); got != "待核价 / 纸单涂改" {
		t.Fatalf("outboundProgress pending review = %q", got)
	}
	if got := outboundProgress(api.OutboundOrder{Status: "已签收", FinanceStatus: "approved", UnpricedLineCount: 2, Type: "销售出库"}); got != "待补价(2)" {
		t.Fatalf("outboundProgress unpriced = %q", got)
	}
}

func TestOutboundDateParsingUsesLocalDayBoundaries(t *testing.T) {
	start, err := parseOutboundFilterDate("2026-07-30", false)
	if err != nil {
		t.Fatal(err)
	}
	end, err := parseOutboundFilterDate("2026-07-30", true)
	if err != nil {
		t.Fatal(err)
	}
	if end-start != int64(24*time.Hour/time.Second)-1 {
		t.Fatalf("range = %d", end-start)
	}
	if _, err := parseOperationTime("2026-07-30 12:34:56"); err != nil {
		t.Fatal(err)
	}
}
