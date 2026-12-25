package receipt

import (
	"api/internal/types"
	"context"
	"net/http"
	"testing"
)

func TestMergeInboundPriceHistory_DeduplicatesSortsAndPrioritizesQuote(t *testing.T) {
	items := []types.InboundPriceHistoryItem{
		{Price: 0, Since: 500, SourceType: "supplier_history"},
		{Price: -3.5, Since: 600, SourceType: "supplier_history"},
		{Price: 12.500, Since: 100, PartnerName: "供应商A", SourceType: "supplier_history", OrderCode: "I-2601-001"},
		{Price: 12.50004, Since: 300, PartnerName: "供应商A", SourceType: "supplier_history", OrderCode: "I-2603-002"},
		{Price: 15.0, Since: 200, PartnerName: "客户B", SourceType: "outbound", CanDelete: true},
		{Price: 15.0, Since: 150, PartnerName: "客户B", SourceType: "material_quote", CanDelete: false},
		{Price: 18.2, Since: 300, PartnerName: "客户B", SourceType: "material_quote", CanDelete: false},
	}

	got := mergeInboundPriceHistory(items, 20)
	if len(got) != 3 {
		t.Fatalf("expected 3 deduplicated items, got %d: %+v", len(got), got)
	}
	// Since=300 tie: material_quote comes before supplier_history
	if got[0].Price != 18.2 || got[0].SourceType != "material_quote" {
		t.Fatalf("unexpected first item: %+v", got[0])
	}
	// Duplicate 12.5 keeps newest Since=300 (I-2603-002)
	if got[1].OrderCode != "I-2603-002" || got[1].Since != 300 {
		t.Fatalf("expected newest duplicate kept, got %+v", got[1])
	}
	// Duplicate 15.0 prefers material_quote over outbound
	if got[2].Price != 15.0 || got[2].SourceType != "material_quote" || got[2].CanDelete {
		t.Fatalf("expected material_quote priority on duplicate price, got %+v", got[2])
	}
}

func TestMergeInboundPriceHistory_AppliesLimit(t *testing.T) {
	items := make([]types.InboundPriceHistoryItem, 0, 25)
	for i := 1; i <= 25; i++ {
		items = append(items, types.InboundPriceHistoryItem{
			Price:      float64(i),
			Since:      int64(i * 10),
			SourceType: "supplier_history",
		})
	}
	got := mergeInboundPriceHistory(items, maxInboundPriceHistoryItems)
	if len(got) != maxInboundPriceHistoryItems {
		t.Fatalf("expected %d items, got %d", maxInboundPriceHistoryItems, len(got))
	}
	if got[0].Since != 250 || got[len(got)-1].Since != 60 {
		t.Fatalf("unexpected sort range: first=%+v last=%+v", got[0], got[len(got)-1])
	}
}

func TestPriceHistory_ValidationAndEmptyPartner(t *testing.T) {
	logic := NewPriceHistoryLogic(context.Background(), nil)

	resp, err := logic.PriceHistory(&types.InboundPriceHistoryRequest{
		Type:       "采购入库",
		MaterialId: "bad-id",
	})
	if err != nil || resp.Code != http.StatusBadRequest {
		t.Fatalf("expected 400 for invalid material_id, got code=%d err=%v", resp.Code, err)
	}

	validMat := "65f000000000000000000001"
	resp, err = logic.PriceHistory(&types.InboundPriceHistoryRequest{
		Type:       "采购入库",
		MaterialId: validMat,
		SupplierId: "",
	})
	if err != nil || resp.Code != http.StatusOK || len(resp.Data) != 0 {
		t.Fatalf("expected empty 200 when supplier_id empty, got code=%d len=%d err=%v", resp.Code, len(resp.Data), err)
	}

	resp, err = logic.PriceHistory(&types.InboundPriceHistoryRequest{
		Type:       "采购入库",
		MaterialId: validMat,
		SupplierId: "not-hex",
	})
	if err != nil || resp.Code != http.StatusBadRequest {
		t.Fatalf("expected 400 for invalid supplier_id, got code=%d err=%v", resp.Code, err)
	}

	resp, err = logic.PriceHistory(&types.InboundPriceHistoryRequest{
		Type:       "退货入库",
		MaterialId: validMat,
		CustomerId: "not-hex",
	})
	if err != nil || resp.Code != http.StatusBadRequest {
		t.Fatalf("expected 400 for invalid customer_id, got code=%d err=%v", resp.Code, err)
	}
}
