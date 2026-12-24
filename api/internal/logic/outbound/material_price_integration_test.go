package outbound

import (
	materialprice "api/internal/logic/material/price"
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	financeCode "api/pkg/code"
	"api/pkg/timex"
	"context"
	"net/http"
	"testing"
	"time"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
)

// Exercise all outbound paths against the disposable loopback replica-set
// fixture. A reused price is the same historical record, even when its latest
// source metadata is refreshed by an outbound operation.
func TestMaterialPriceIntegrationCreatedAt(t *testing.T) {
	entries := []struct {
		name string
		run  func(context.Context, *svc.ServiceContext, removalIntegrationFixture, float64) (*types.BaseResponse, error)
	}{
		{
			name: "finance_approve",
			run: func(ctx context.Context, s *svc.ServiceContext, f removalIntegrationFixture, price float64) (*types.BaseResponse, error) {
				return NewFinanceApproveLogic(ctx, s).FinanceApprove(&types.OutboundFinanceApproveRequest{
					Code: f.Order.Code,
					Materials: []types.OutboundCorrectMaterial{{MaterialId: f.Material.MaterialId, Price: price, Quantity: f.Material.Quantity}},
				})
			},
		},
		{
			name: "fast_departure",
			run: func(ctx context.Context, s *svc.ServiceContext, f removalIntegrationFixture, price float64) (*types.BaseResponse, error) {
				return NewFastDepartureLogic(ctx, s).FastDeparture(&types.FastOutboundRequest{
					Code: "O-PRICE-FAST-" + primitive.NewObjectID().Hex(), Type: "销售出库", CustomerId: f.Customer.Id.Hex(),
					DepartureTime: timex.FormatDate(time.Now().Unix()),
					Materials:     []types.FastOutboundMaterial{{MaterialId: f.Material.MaterialId, Price: price, Quantity: 2}},
				})
			},
		},
		{
			name: "revise",
			run: func(ctx context.Context, s *svc.ServiceContext, f removalIntegrationFixture, price float64) (*types.BaseResponse, error) {
				return NewReviseLogic(ctx, s).Revise(&types.OutboundOrderReviseRequest{
					Code: f.Order.Code, CustomerId: f.Customer.Id.Hex(),
					MaterialsPrice: []types.OutboundMaterialPrice{{MaterialId: f.Material.MaterialId, Price: price}},
				})
			},
		},
	}

	for _, entry := range entries {
		t.Run(entry.name, func(t *testing.T) {
			t.Run("existing_price_preserves_creation_time_and_identity", func(t *testing.T) {
				s, ctx := newRemovalIntegrationService(t)
				f := seedRemovalIntegrationFixture(t, s, "已签收")
				original := model.MaterialPrice{
					Id: primitive.NewObjectID(), Material: f.Material.MaterialId, CustomerId: f.Customer.Id.Hex(),
					CustomerName: f.Customer.Name, Price: 1, CreatedAt: time.Date(2025, 1, 1, 0, 0, 0, 0, time.UTC).Unix(),
					SourceType: financeCode.MaterialPriceSourceMaterialQuote, SourceQuoteId: primitive.NewObjectID().Hex(),
					SourceDeliveryId: primitive.NewObjectID().Hex(), SourceValid: false, SourceInvalidReason: "旧报价已失效",
				}
				if _, err := s.MaterialPriceModel.InsertOne(ctx, original); err != nil {
					t.Fatal(err)
				}

				// Each part of the material/customer/price identity must remain isolated.
				neighbors := []model.MaterialPrice{original, original, original}
				neighbors[0].CustomerId = primitive.NewObjectID().Hex()
				neighbors[1].Material = primitive.NewObjectID().Hex()
				neighbors[2].Price = 2
				neighbors[2].CreatedAt = original.CreatedAt + 86400
				neighbors[2].SourceValid = true
				neighbors[2].SourceInvalidReason = ""
				before := make([]bson.M, len(neighbors))
				for i := range neighbors {
					neighbors[i].Id = primitive.NewObjectID()
					if _, err := s.MaterialPriceModel.InsertOne(ctx, neighbors[i]); err != nil {
						t.Fatal(err)
					}
					before[i] = lifecycleDocument(t, ctx, s.MaterialPriceModel, neighbors[i].Id)
				}

				response, err := entry.run(ctx, s, f, original.Price)
				lifecycleResponse(t, response, err, http.StatusOK)
				stored := materialPriceHistoryForTest(t, ctx, s, f, original.Price)
				if stored.Id != original.Id || stored.CreatedAt != original.CreatedAt {
					t.Fatalf("reused price lost its original identity or creation time: before=%+v after=%+v", original, stored)
				}
				if stored.SourceType != financeCode.MaterialPriceSourceOutbound || !stored.SourceValid || stored.SourceQuoteId != "" || stored.SourceDeliveryId != "" || stored.SourceInvalidReason != "" {
					t.Fatalf("outbound source metadata was not refreshed: %+v", stored)
				}
				lifecycleCount(t, ctx, s.MaterialPriceModel, 4)
				for i := range neighbors {
					lifecycleUnchanged(t, ctx, s.MaterialPriceModel, neighbors[i].Id, before[i])
				}
				listed, err := materialprice.NewListLogic(ctx, s).List(&types.MaterialPricesRequest{
					MaterialId: f.Material.MaterialId, CustomerId: f.Customer.Id.Hex(),
				})
				if err != nil || listed == nil || listed.Code != http.StatusOK || len(listed.Data) != 2 {
					t.Fatalf("price history list: response=%+v error=%v", listed, err)
				}
				if listed.Data[0].Price != neighbors[2].Price || listed.Data[0].Since != neighbors[2].CreatedAt || listed.Data[1].Price != original.Price || listed.Data[1].Since != original.CreatedAt {
					t.Fatalf("reusing an older price changed its displayed date or chronology: %+v", listed.Data)
				}
			})

			t.Run("new_price_sets_creation_time_once", func(t *testing.T) {
				s, ctx := newRemovalIntegrationService(t)
				f := seedRemovalIntegrationFixture(t, s, "已签收")
				const price = 2.97
				startedAt := time.Now().Unix()
				response, err := entry.run(ctx, s, f, price)
				lifecycleResponse(t, response, err, http.StatusOK)
				inserted := materialPriceHistoryForTest(t, ctx, s, f, price)
				if inserted.Id.IsZero() || inserted.CreatedAt < startedAt || inserted.CreatedAt > time.Now().Unix() {
					t.Fatalf("new price does not have its insertion time: %+v", inserted)
				}

				// Timestamps have one-second precision. Reuse in a different second so
				// overwriting the timestamp cannot accidentally satisfy this assertion.
				timer := time.NewTimer(time.Until(time.Unix(inserted.CreatedAt+1, 0)))
				defer timer.Stop()
				select {
				case <-timer.C:
				case <-ctx.Done():
					t.Fatal(ctx.Err())
				}
				response, err = entry.run(ctx, s, f, price)
				lifecycleResponse(t, response, err, http.StatusOK)
				reused := materialPriceHistoryForTest(t, ctx, s, f, price)
				if reused.Id != inserted.Id || reused.CreatedAt != inserted.CreatedAt {
					t.Fatalf("first reuse changed the price creation time or identity: inserted=%+v reused=%+v", inserted, reused)
				}
				lifecycleCount(t, ctx, s.MaterialPriceModel, 1)
			})

			t.Run("zero_price_does_not_create_history", func(t *testing.T) {
				s, ctx := newRemovalIntegrationService(t)
				f := seedRemovalIntegrationFixture(t, s, "已签收")
				response, err := entry.run(ctx, s, f, 0)
				lifecycleResponse(t, response, err, http.StatusOK)
				lifecycleCount(t, ctx, s.MaterialPriceModel, 0)
			})
		})
	}
}

func materialPriceHistoryForTest(t *testing.T, ctx context.Context, s *svc.ServiceContext, f removalIntegrationFixture, price float64) model.MaterialPrice {
	t.Helper()
	var stored model.MaterialPrice
	if err := s.MaterialPriceModel.FindOne(ctx, bson.M{
		"material": f.Material.MaterialId, "customer_id": f.Customer.Id.Hex(), "price": price,
	}).Decode(&stored); err != nil {
		t.Fatal(err)
	}
	return stored
}
