package outbound

import (
	"api/internal/types"
	"api/model"
	financeCode "api/pkg/code"
	"api/pkg/timex"
	"net/http"
	"testing"
	"time"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
)

func fastDepartureRequestForTest(f removalIntegrationFixture, quantity float64) *types.FastOutboundRequest {
	return &types.FastOutboundRequest{
		Code: "O-FAST-" + primitive.NewObjectID().Hex(), Type: "销售出库", CustomerId: f.Customer.Id.Hex(),
		DepartureTime: timex.FormatDate(time.Now().Unix()),
		Materials:     []types.FastOutboundMaterial{{MaterialId: f.Material.MaterialId, Quantity: quantity, Price: 10}},
	}
}

// 极速出库已与库存彻底解耦：不查库存、不扣库存、不伪造 AUTO_IN_ 入库单，且照常写入应收与开票池。
func TestFastDepartureIntegrationDecoupledFromInventory(t *testing.T) {
	s, ctx := newRemovalIntegrationService(t)
	f := seedRemovalIntegrationFixture(t, s, "待拣货")

	req := fastDepartureRequestForTest(f, 999)
	req.TaxMode = financeCode.TaxModeExcluded
	response, err := NewFastDepartureLogic(ctx, s).FastDeparture(req)
	lifecycleResponse(t, response, err, http.StatusOK)

	// 原有库存批次完全不受影响
	lifecycleStock(t, ctx, s, f.Inventory.Id, 10, 2)
	// 不得产生任何自动补入库单或新库存批次
	if n, _ := s.InboundReceiptModel.CountDocuments(ctx, bson.M{}); n != 0 {
		t.Fatalf("decoupled fast departure must not create inbound receipt, got %d", n)
	}
	if n, _ := s.InventoryModel.CountDocuments(ctx, bson.M{"_id": bson.M{"$ne": f.Inventory.Id}}); n != 0 {
		t.Fatalf("decoupled fast departure must not create inventory lots, got %d", n)
	}

	var order model.OutboundOrder
	if err = s.OutboundOrderModel.FindOne(ctx, bson.M{"code": req.Code}).Decode(&order); err != nil {
		t.Fatal(err)
	}
	if order.InventoryDeducted {
		t.Fatalf("expected inventory_deducted=false")
	}
	if order.TaxMode != financeCode.TaxModeExcluded || order.TaxableAmountMinor != 0 {
		t.Fatalf("tax_excluded order must stay out of invoice pool, got mode=%s taxable=%d", order.TaxMode, order.TaxableAmountMinor)
	}
	if order.TotalAmount != 9990 || order.ArStatus != financeCode.OutboundARStatusPosted {
		t.Fatalf("tax_excluded order must still post receivable, got total=%v ar=%s", order.TotalAmount, order.ArStatus)
	}
}
