package ui

import (
	"testing"

	"zhengshi-wms-windowsapp/internal/api"
)

func TestHasButtonUsesExactPermission(t *testing.T) {
	buttons := []api.Button{{Name: "核价入账", Perms: "inbound:receipt:finance_approve"}}
	if !hasButton(buttons, "inbound:receipt:finance_approve") {
		t.Fatal("expected finance_approve permission")
	}
	if hasButton(buttons, "inbound:receipt:delete") {
		t.Fatal("unexpected delete permission")
	}
}

func TestCanViewInboundPriceMatrix(t *testing.T) {
	if canViewInboundPrice([]api.Button{{Perms: "inbound:receipt:list"}, {Perms: "inbound:receipt:add"}}) {
		t.Fatal("warehouse actor without price permission must not view inbound prices")
	}
	for _, perm := range []string{"inbound:price:view", "inbound:receipt:finance_approve", "inbound:receipt:revise", "inbound:receipt:fast"} {
		if !canViewInboundPrice([]api.Button{{Perms: perm}}) {
			t.Fatalf("permission %q should allow viewing inbound prices", perm)
		}
	}
}

func TestParseNonNegativeNumberAllowsExistingOptionalCostContract(t *testing.T) {
	if value, err := parseNonNegativeNumber("", "运费"); err != nil || value != 0 {
		t.Fatalf("empty value = %v, %v", value, err)
	}
	if value, err := parseNonNegativeNumber("12.5", "运费"); err != nil || value != 12.5 {
		t.Fatalf("value = %v, %v", value, err)
	}
	if _, err := parseNonNegativeNumber("-1", "运费"); err == nil {
		t.Fatal("expected non-negative validation error")
	}
}

func TestInboundLifecycleStatusMatrixMatchesSimplifiedRules(t *testing.T) {
	pending := api.InboundReceipt{Type: "采购入库", Status: "已入库", FinanceStatus: "pending_review"}
	approved := api.InboundReceipt{Type: "采购入库", Status: "已入库", FinanceStatus: "approved"}
	locked := api.InboundReceipt{Type: "采购入库", Status: "已入库", FinanceStatus: "approved", LockFlags: []string{"reconciled"}}
	legacy := api.InboundReceipt{Type: "采购入库", Status: "入库完成", FinanceStatus: "approved", HasLegacyRecords: true}
	prod := api.InboundReceipt{Type: "生产入库", Status: "入库完成", FinanceStatus: "approved"}

	if !canEditInbound(pending) || !canApproveInbound(pending) || canReviseInbound(pending) || !canDeleteInbound(pending) {
		t.Fatalf("unexpected pending permissions: %+v", pending)
	}
	if canEditInbound(approved) || canApproveInbound(approved) || !canReviseInbound(approved) || !canDeleteInbound(approved) {
		t.Fatalf("unexpected approved permissions: %+v", approved)
	}
	if canEditInbound(locked) || canApproveInbound(locked) || canReviseInbound(locked) || canDeleteInbound(locked) {
		t.Fatalf("locked receipt must disable edit/approve/revise/delete: %+v", locked)
	}
	if canDeleteInbound(legacy) {
		t.Fatal("legacy multi-batch receipt must not allow direct delete")
	}
	if canApproveInbound(prod) || canReviseInbound(prod) {
		t.Fatal("legacy production inbound receipt must not allow approve/revise")
	}
}

func TestParsePositiveInboundNumber(t *testing.T) {
	if got, err := parsePositiveInboundNumber("0", "单价", true); err != nil || got != 0 {
		t.Fatalf("price = %v, %v", got, err)
	}
	if got, err := parsePositiveInboundNumber("1.25", "数量", false); err != nil || got != 1.25 {
		t.Fatalf("quantity = %v, %v", got, err)
	}
	if _, err := parsePositiveInboundNumber("0", "数量", false); err == nil {
		t.Fatal("zero quantity must fail")
	}
}

func TestInboundMaterialDetailRowsPreserveIndexAndPriceIsolation(t *testing.T) {
	receipt := api.InboundReceipt{
		Materials: []api.InboundMaterial{
			{Index: 1, Name: "钢板", Model: "Q235", Unit: "吨", Quantity: 4, Price: 100, TaxMode: "tax_included"},
			{Index: 2, Name: "角钢", Model: "L50", Unit: "根", ActualQuantity: 5, Price: 0, TaxMode: "tax_excluded"},
			{Index: 0, Name: "旧数据物料", Model: "OLD", Unit: "件", EstimatedQuantity: 2, Price: 10},
		},
	}
	rows := inboundMaterialDetailRowsWithPrice(receipt, true)
	if len(rows) != 3 {
		t.Fatalf("len(rows) = %d, want 3", len(rows))
	}
	if rows[0].Index != "1" || rows[1].Index != "2" || rows[2].Index != "3" {
		t.Fatalf("indexes = [%s, %s, %s], want [1, 2, 3]", rows[0].Index, rows[1].Index, rows[2].Index)
	}
	if rows[0].Subtotal != "400.00" || rows[1].Price != "未定价" {
		t.Fatalf("unexpected priced rows: %#v", rows)
	}

	hidden := inboundMaterialDetailRowsWithPrice(receipt, false)
	if hidden[0].Price != "—" || hidden[0].Subtotal != "—" {
		t.Fatalf("hidden price rows leaked values: %#v", hidden[0])
	}
}
