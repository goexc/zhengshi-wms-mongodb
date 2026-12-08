package outbound

import (
	"api/internal/types"
	"api/model"
	"net/http"
	"testing"
	"time"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
)

func fastDepartureRequestForTest(f removalIntegrationFixture, quantity float64) *types.FastOutboundRequest {
	return &types.FastOutboundRequest{
		Code: "O-FAST-" + primitive.NewObjectID().Hex(), Type: "赠品出库", CustomerId: f.Customer.Id.Hex(),
		DepartureTime: time.Now().Unix() - 1,
		Materials:     []types.FastOutboundMaterial{{MaterialId: f.Material.MaterialId, Quantity: quantity}},
	}
}

// 已被其他出库单锁定的库存不能被极速出库扣走：批次在库 10、锁定 2，可分配只有 8。
func TestFastDepartureIntegrationKeepsLockedStock(t *testing.T) {
	t.Run("within_allocatable", func(t *testing.T) {
		s, ctx := newRemovalIntegrationService(t)
		f := seedRemovalIntegrationFixture(t, s, "待拣货")

		response, err := NewFastDepartureLogic(ctx, s).FastDeparture(fastDepartureRequestForTest(f, 8))
		lifecycleResponse(t, response, err, http.StatusOK)
		lifecycleStock(t, ctx, s, f.Inventory.Id, 2, 2)
		if n, _ := s.InboundReceiptModel.CountDocuments(ctx, bson.M{}); n != 0 {
			t.Fatalf("enough allocatable stock must not create an automatic inbound receipt, got %d", n)
		}
	})

	t.Run("beyond_allocatable_replenishes_instead_of_taking_locked", func(t *testing.T) {
		s, ctx := newRemovalIntegrationService(t)
		f := seedRemovalIntegrationFixture(t, s, "待拣货")

		response, err := NewFastDepartureLogic(ctx, s).FastDeparture(fastDepartureRequestForTest(f, 9))
		lifecycleResponse(t, response, err, http.StatusOK)
		// 原批次只扣到等于锁定量，锁定量保持不变
		lifecycleStock(t, ctx, s, f.Inventory.Id, 2, 2)

		var lots []model.Inventory
		cur, err := s.InventoryModel.Find(ctx, bson.M{"_id": bson.M{"$ne": f.Inventory.Id}})
		if err != nil {
			t.Fatal(err)
		}
		if err = cur.All(ctx, &lots); err != nil {
			t.Fatal(err)
		}
		if len(lots) != 1 || lots[0].Quantity != fastReplenishQuantity(9) || lots[0].AvailableQuantity != fastReplenishQuantity(9)-1 {
			t.Fatalf("shortage of 1 must come from one replenished lot: %+v", lots)
		}
		if n, _ := s.InboundReceiptModel.CountDocuments(ctx, bson.M{}); n != 1 {
			t.Fatalf("expected one automatic inbound receipt, got %d", n)
		}
	})
}
