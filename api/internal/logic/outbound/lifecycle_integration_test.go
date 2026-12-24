package outbound

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	financeCode "api/pkg/code"
	"api/pkg/timex"
	"context"
	"net/http"
	"reflect"
	"strings"
	"testing"
	"time"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
)

// Uses the isolated, loopback-only fixture in remove_integration_test.go.
// These cases exercise the streamlined 2-state outbound workflow against real replica-set transactions.
func TestLifecycleIntegrationReceiptFinanceFailureRollsBackOrderAndLedger(t *testing.T) {
	svcCtx, ctx := newRemovalIntegrationService(t)
	f := seedRemovalIntegrationFixture(t, svcCtx, "已出库")
	if _, err := svcCtx.CustomerModel.DeleteOne(ctx, bson.M{"_id": f.Customer.Id}); err != nil {
		t.Fatal(err)
	}
	orderBefore := lifecycleDocument(t, ctx, svcCtx.OutboundOrderModel, f.Order.Id)
	materialBefore := lifecycleDocument(t, ctx, svcCtx.OutboundMaterialModel, f.Material.Id)
	stockBefore := lifecycleDocument(t, ctx, svcCtx.InventoryModel, f.Inventory.Id)
	response, err := NewReceiptLogic(ctx, svcCtx).Receipt(&types.OutboundOrderReceiptRequest{
		Code: f.Order.Code, ReceiptTime: time.Now().Unix() - 1, Annex: []string{"test-image"},
	})
	lifecycleResponse(t, response, err, http.StatusBadRequest)
	lifecycleUnchanged(t, ctx, svcCtx.OutboundOrderModel, f.Order.Id, orderBefore)
	lifecycleUnchanged(t, ctx, svcCtx.OutboundMaterialModel, f.Material.Id, materialBefore)
	lifecycleUnchanged(t, ctx, svcCtx.InventoryModel, f.Inventory.Id, stockBefore)
	lifecycleCount(t, ctx, svcCtx.CustomerTransactionModel, 0)
}

func TestLifecycleIntegrationDeletedOrderRejectsAllStaleCommands(t *testing.T) {
	svcCtx, ctx := newRemovalIntegrationService(t)
	f := seedRemovalIntegrationFixture(t, svcCtx, "已出库")
	response, err := NewRemoveLogic(ctx, svcCtx).Remove(&types.OutboundOrderRemoveRequest{Id: f.Order.Id.Hex()})
	lifecycleResponse(t, response, err, http.StatusOK)
	stockBefore := lifecycleDocument(t, ctx, svcCtx.InventoryModel, f.Inventory.Id)
	customerBefore := lifecycleDocument(t, ctx, svcCtx.CustomerModel, f.Customer.Id)
	now := time.Now().Unix() - 1
	commands := []struct {
		name     string
		wantCode int
		call     func() (*types.BaseResponse, error)
	}{
		{"update_dispatch", http.StatusNotFound, func() (*types.BaseResponse, error) {
			return NewUpdateDispatchLogic(ctx, svcCtx).UpdateDispatch(&types.OutboundDispatchUpdateRequest{
				Code: f.Order.Code, Type: "销售出库", CustomerId: f.Customer.Id.Hex(),
				Materials: []types.OutboundDispatchMaterial{{MaterialId: f.Material.MaterialId, Quantity: 2}},
			})
		}},
		{"receipt", http.StatusBadRequest, func() (*types.BaseResponse, error) {
			return NewReceiptLogic(ctx, svcCtx).Receipt(&types.OutboundOrderReceiptRequest{Code: f.Order.Code, ReceiptTime: now})
		}},
		{"finance_approve", http.StatusNotFound, func() (*types.BaseResponse, error) {
			return NewFinanceApproveLogic(ctx, svcCtx).FinanceApprove(&types.OutboundFinanceApproveRequest{
				Code: f.Order.Code,
				Materials: []types.OutboundCorrectMaterial{{MaterialId: f.Material.MaterialId, Quantity: 2, Price: 10}},
			})
		}},
		{"finance_reject", http.StatusNotFound, func() (*types.BaseResponse, error) {
			return NewFinanceRejectLogic(ctx, svcCtx).FinanceReject(&types.OutboundFinanceRejectRequest{
				Code: f.Order.Code, Reason: "重签",
			})
		}},
	}
	for _, command := range commands {
		t.Run(command.name, func(t *testing.T) {
			response, err := command.call()
			lifecycleResponse(t, response, err, command.wantCode)
			lifecycleCount(t, ctx, svcCtx.OutboundOrderModel, 0)
			lifecycleCount(t, ctx, svcCtx.OutboundMaterialModel, 0)
			lifecycleCount(t, ctx, svcCtx.CustomerTransactionModel, 0)
			lifecycleCount(t, ctx, svcCtx.InventoryModel, 1)
			lifecycleUnchanged(t, ctx, svcCtx.InventoryModel, f.Inventory.Id, stockBefore)
			lifecycleUnchanged(t, ctx, svcCtx.CustomerModel, f.Customer.Id, customerBefore)
		})
	}
}

func TestLifecycleIntegrationDispatchReceiptRejectApproveFlow(t *testing.T) {
	svcCtx, ctx := newRemovalIntegrationService(t)
	f := seedRemovalIntegrationFixture(t, svcCtx, "已出库")
	now := time.Now().Unix() - 10

	// 1. 仓库极速开单（自动生成 D-YYYYMMDD-001，无价格、不扣库存、不记应收、不写首次交付）
	dispatchResp, err := NewDispatchLogic(ctx, svcCtx).Dispatch(&types.OutboundDispatchRequest{
		Type:          "销售出库",
		CustomerId:    f.Customer.Id.Hex(),
		DepartureTime: timex.FormatDate(now),
		Remark:        "测试极速开单",
		Materials:     []types.OutboundDispatchMaterial{{MaterialId: f.Material.MaterialId, Quantity: 10}},
	})
	if err != nil || dispatchResp == nil || dispatchResp.Code != http.StatusOK {
		t.Fatalf("dispatch failed: resp=%+v err=%v", dispatchResp, err)
	}
	orderCode := dispatchResp.Data.Code
	if !strings.HasPrefix(orderCode, "D-") {
		t.Fatalf("expected auto dispatch code prefix D-, got %s", orderCode)
	}
	lifecycleCount(t, ctx, svcCtx.CustomerMaterialDeliveryModel, 0)
	lifecycleCount(t, ctx, svcCtx.CustomerTransactionModel, 0)

	// 2. 出门前修改未签收单（数量 10 -> 12）
	updResp, err := NewUpdateDispatchLogic(ctx, svcCtx).UpdateDispatch(&types.OutboundDispatchUpdateRequest{
		Code:       orderCode,
		RevisionNo: 0,
		Type:       "销售出库",
		CustomerId: f.Customer.Id.Hex(),
		Remark:     "出门前改数",
		Materials:  []types.OutboundDispatchMaterial{{MaterialId: f.Material.MaterialId, Quantity: 12}},
	})
	lifecycleResponse(t, updResp, err, http.StatusOK)

	// 3. 现场签收（实交数量改为 8，传回单附件并勾涂改标记；进入待财务核价，不提前记应收）
	recResp, err := NewReceiptLogic(ctx, svcCtx).Receipt(&types.OutboundOrderReceiptRequest{
		Code:            orderCode,
		RevisionNo:      1,
		ReceiptTime:     now + 5,
		Annex:           []string{"outbound/receipt/2026/12/sign-1.jpg"},
		Materials:       []types.OutboundDispatchMaterial{{MaterialId: f.Material.MaterialId, Quantity: 8}},
		DeliveryHasMark: true,
		DeliveryRemark:  "客户现场少收4件",
	})
	lifecycleResponse(t, recResp, err, http.StatusOK)

	var signed model.OutboundOrder
	if err = svcCtx.OutboundOrderModel.FindOne(ctx, bson.M{"code": orderCode}).Decode(&signed); err != nil {
		t.Fatal(err)
	}
	if signed.Status != financeCode.OutboundStatusSigned || signed.FinanceStatus != financeCode.OutboundFinanceStatusPendingReview {
		t.Fatalf("expected signed + pending_review, got status=%s finance=%s", signed.Status, signed.FinanceStatus)
	}
	if !signed.DeliveryChanged || !signed.DeliveryHasMark {
		t.Fatalf("expected delivery_changed=true & delivery_has_mark=true, got %+v", signed)
	}
	if signed.ArStatus != financeCode.OutboundARStatusPending {
		t.Fatalf("expected ar_status=pending before finance approve, got %s", signed.ArStatus)
	}
	lifecycleCount(t, ctx, svcCtx.CustomerTransactionModel, 0)
	lifecycleCount(t, ctx, svcCtx.CustomerMaterialDeliveryModel, 1)

	// 4. 财务退回重签（回退到已出库并清理仅由本单触发的首次交付）
	rejResp, err := NewFinanceRejectLogic(ctx, svcCtx).FinanceReject(&types.OutboundFinanceRejectRequest{
		Code:       orderCode,
		RevisionNo: signed.RevisionNo,
		Reason:     "回单签字模糊，请重拍",
	})
	lifecycleResponse(t, rejResp, err, http.StatusOK)
	lifecycleCount(t, ctx, svcCtx.CustomerMaterialDeliveryModel, 0)

	// 5. 发货员重新签收
	reRecResp, err := NewReceiptLogic(ctx, svcCtx).Receipt(&types.OutboundOrderReceiptRequest{
		Code:        orderCode,
		ReceiptTime: now + 8,
		Annex:       []string{"outbound/receipt/2026/12/sign-2.jpg"},
		Materials:   []types.OutboundDispatchMaterial{{MaterialId: f.Material.MaterialId, Quantity: 8}},
	})
	lifecycleResponse(t, reRecResp, err, http.StatusOK)

	if err = svcCtx.OutboundOrderModel.FindOne(ctx, bson.M{"code": orderCode}).Decode(&signed); err != nil {
		t.Fatal(err)
	}

	// 6. 财务先按 0 元新物料审核通过（应收暂挂 pending，不产生应收流水）
	zeroApprove, err := NewFinanceApproveLogic(ctx, svcCtx).FinanceApprove(&types.OutboundFinanceApproveRequest{
		Code:       orderCode,
		RevisionNo: signed.RevisionNo,
		TaxMode:    financeCode.TaxModeIncluded,
		Materials:  []types.OutboundCorrectMaterial{{MaterialId: f.Material.MaterialId, Quantity: 8, Price: 0}},
	})
	lifecycleResponse(t, zeroApprove, err, http.StatusOK)
	lifecycleCount(t, ctx, svcCtx.CustomerTransactionModel, 0)

	// 过期 revision_no 并发提交应返回 409
	staleApprove, err := NewFinanceApproveLogic(ctx, svcCtx).FinanceApprove(&types.OutboundFinanceApproveRequest{
		Code:       orderCode,
		RevisionNo: signed.RevisionNo,
		Materials:  []types.OutboundCorrectMaterial{{MaterialId: f.Material.MaterialId, Quantity: 8, Price: 15}},
	})
	lifecycleResponse(t, staleApprove, err, http.StatusConflict)

	// 7. 补齐价格核价入账（生成 8 * 15 = 120 应收，并写回客户历史价）
	if err = svcCtx.OutboundOrderModel.FindOne(ctx, bson.M{"code": orderCode}).Decode(&signed); err != nil {
		t.Fatal(err)
	}
	fullApprove, err := NewFinanceApproveLogic(ctx, svcCtx).FinanceApprove(&types.OutboundFinanceApproveRequest{
		Code:       orderCode,
		RevisionNo: signed.RevisionNo,
		TaxMode:    financeCode.TaxModeIncluded,
		Materials:  []types.OutboundCorrectMaterial{{MaterialId: f.Material.MaterialId, Quantity: 8, Price: 15}},
	})
	lifecycleResponse(t, fullApprove, err, http.StatusOK)

	if err = svcCtx.OutboundOrderModel.FindOne(ctx, bson.M{"code": orderCode}).Decode(&signed); err != nil {
		t.Fatal(err)
	}
	if signed.TotalAmount != 120 || signed.ArStatus != financeCode.OutboundARStatusPosted || signed.FinanceStatus != financeCode.OutboundFinanceStatusApproved {
		t.Fatalf("unexpected final order state: total=%v ar=%s finance=%s", signed.TotalAmount, signed.ArStatus, signed.FinanceStatus)
	}
	lifecycleCount(t, ctx, svcCtx.CustomerTransactionModel, 1)
	lifecycleCount(t, ctx, svcCtx.MaterialPriceModel, 1)
}

func lifecycleResponse(t *testing.T, response *types.BaseResponse, err error, code int) {
	t.Helper()
	if err != nil || response == nil || response.Code != code {
		t.Fatalf("expected response code %d, got response=%+v error=%v", code, response, err)
	}
}

func lifecycleDocument(t *testing.T, ctx context.Context, collection *mongo.Collection, id primitive.ObjectID) bson.M {
	t.Helper()
	var document bson.M
	if err := collection.FindOne(ctx, bson.M{"_id": id}).Decode(&document); err != nil {
		t.Fatalf("read %s/%s: %v", collection.Name(), id.Hex(), err)
	}
	return document
}

func lifecycleUnchanged(t *testing.T, ctx context.Context, collection *mongo.Collection, id primitive.ObjectID, before bson.M) {
	t.Helper()
	after := lifecycleDocument(t, ctx, collection, id)
	if !reflect.DeepEqual(before, after) {
		t.Fatalf("%s/%s changed: before=%+v after=%+v", collection.Name(), id.Hex(), before, after)
	}
}

func lifecycleCount(t *testing.T, ctx context.Context, collection *mongo.Collection, expected int64) {
	t.Helper()
	count, err := collection.CountDocuments(ctx, bson.M{})
	if err != nil || count != expected {
		t.Fatalf("%s count: want=%d got=%d error=%v", collection.Name(), expected, count, err)
	}
}

func lifecycleStock(t *testing.T, ctx context.Context, svcCtx *svc.ServiceContext, id primitive.ObjectID, available, locked float64) {
	t.Helper()
	var inventory model.Inventory
	if err := svcCtx.InventoryModel.FindOne(ctx, bson.M{"_id": id}).Decode(&inventory); err != nil {
		t.Fatal(err)
	}
	if inventory.AvailableQuantity != available || inventory.LockedQuantity != locked || inventory.Quantity != 10 {
		t.Fatalf("stock expected available=%g locked=%g total=10, got %+v", available, locked, inventory)
	}
}
