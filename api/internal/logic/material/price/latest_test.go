package price

import (
	"api/model"
	financeCode "api/pkg/code"
	"testing"

	"go.mongodb.org/mongo-driver/bson/primitive"
)

func TestPickBestCustomerMaterialPrice(t *testing.T) {
	if _, ok := pickBestCustomerMaterialPrice(nil); ok {
		t.Fatal("empty list should not return price")
	}
	olderQuote := model.MaterialPrice{
		Id:         primitive.NewObjectID(),
		Price:      12.5,
		CreatedAt:  100,
		SourceType: financeCode.MaterialPriceSourceMaterialQuote,
	}
	newerOutbound := model.MaterialPrice{
		Id:         primitive.NewObjectID(),
		Price:      11.0,
		CreatedAt:  200,
		SourceType: financeCode.MaterialPriceSourceOutbound,
	}
	newerQuote := model.MaterialPrice{
		Id:         primitive.NewObjectID(),
		Price:      13.8,
		CreatedAt:  150,
		SourceType: financeCode.MaterialPriceSourceMaterialQuote,
	}

	best, ok := pickBestCustomerMaterialPrice([]model.MaterialPrice{olderQuote, newerOutbound, newerQuote})
	if !ok || best.Price != 13.8 {
		t.Fatalf("expected newest valid quote price 13.8, got ok=%v price=%v", ok, best.Price)
	}

	best, ok = pickBestCustomerMaterialPrice([]model.MaterialPrice{newerOutbound})
	if !ok || best.Price != 11.0 {
		t.Fatalf("expected latest outbound price 11.0, got ok=%v price=%v", ok, best.Price)
	}
}
