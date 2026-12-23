package outbound

import (
	"api/internal/types"
	financeCode "api/pkg/code"
	"context"
	"testing"
	"time"

	"go.mongodb.org/mongo-driver/bson/primitive"
)

func TestPrepareFastDepartureSupportsTaxModesAndNoStockFields(t *testing.T) {
	ctx := context.WithValue(context.WithValue(context.Background(), "uid", primitive.NewObjectID().Hex()), "name", "测试员")
	logic := NewFastDepartureLogic(ctx, nil)
	now := time.Now().Unix()

	in, rejected := logic.prepareFastDeparture(&types.FastOutboundRequest{
		Code:          "O-FAST-TAX-1",
		Type:          "销售出库",
		CustomerId:    primitive.NewObjectID().Hex(),
		DepartureTime: now - 10,
		ReceiptTime:   now - 5,
		TaxMode:       financeCode.TaxModeExcluded,
		Materials: []types.FastOutboundMaterial{
			{MaterialId: primitive.NewObjectID().Hex(), Price: 100, Quantity: 2},
			{MaterialId: primitive.NewObjectID().Hex(), Price: 50, Quantity: 3, TaxMode: financeCode.TaxModeIncluded},
		},
	})
	if rejected != nil {
		t.Fatalf("unexpected rejection: %+v", rejected)
	}
	if in.TaxMode != financeCode.TaxModeExcluded {
		t.Fatalf("header tax mode = %q, want %q", in.TaxMode, financeCode.TaxModeExcluded)
	}
	if in.Lines[0].TaxMode != "" || in.Lines[1].TaxMode != financeCode.TaxModeIncluded {
		t.Fatalf("unexpected line tax modes: %+v", in.Lines)
	}

	_, rejected = logic.prepareFastDeparture(&types.FastOutboundRequest{
		Code:          "O-FAST-TAX-BAD",
		Type:          "销售出库",
		CustomerId:    primitive.NewObjectID().Hex(),
		DepartureTime: now - 10,
		TaxMode:       "invalid_mode",
		Materials: []types.FastOutboundMaterial{
			{MaterialId: primitive.NewObjectID().Hex(), Price: 10, Quantity: 1},
		},
	})
	if rejected == nil || rejected.Code != 400 {
		t.Fatalf("expected 400 for invalid tax mode, got %+v", rejected)
	}
}
