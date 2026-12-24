package receipt

import (
	customerfinance "api/internal/logic/customer/finance"
	financeinvoice "api/internal/logic/finance/invoice"
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
	"api/pkg/timex"
	"context"
	"net/http"
	"net/url"
	"os"
	"strings"
	"testing"
	"time"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
)

func newInboundIntegrationService(t *testing.T) (*svc.ServiceContext, context.Context) {
	t.Helper()
	uri := os.Getenv("WMS_TEST_MONGO_URI")
	if uri == "" {
		t.Skip("set WMS_TEST_MONGO_URI to an isolated loopback MongoDB replica set")
	}
	parsed, err := url.Parse(uri)
	if err != nil || parsed.Scheme != "mongodb" || parsed.User != nil ||
		(parsed.Hostname() != "127.0.0.1" && parsed.Hostname() != "localhost" && parsed.Hostname() != "::1") ||
		strings.Contains(parsed.Host, ",") {
		t.Fatal("integration tests require a credential-free loopback MongoDB URI")
	}
	ctx, cancel := context.WithTimeout(context.Background(), 45*time.Second)
	ctx = context.WithValue(ctx, "uid", primitive.NewObjectID().Hex())
	ctx = context.WithValue(ctx, "name", "入库集成测试")

	dbName := "wms_inbound_test_" + primitive.NewObjectID().Hex()
	client, err := mongo.Connect(ctx, options.Client().ApplyURI(uri).SetAppName(dbName).SetServerSelectionTimeout(5*time.Second))
	if err != nil {
		cancel()
		t.Fatal(err)
	}
	db := client.Database(dbName)
	cols := []string{
		"inbound_receipt", "inbound_receipt_receive",
		"outbound_order", "outbound_material",
		"supplier", "supplier_transaction", "supplier_invoice",
		"customer", "customer_transaction", "customer_invoice",
		"carrier", "material", "material_price",
		"invoice_opening_balance", "order_revision_log",
	}
	for _, name := range cols {
		if err = db.CreateCollection(ctx, name); err != nil {
			t.Fatal(err)
		}
	}
	t.Cleanup(func() {
		cleanCtx, done := context.WithTimeout(context.Background(), 10*time.Second)
		defer done()
		_ = db.Drop(cleanCtx)
		_ = client.Disconnect(cleanCtx)
		cancel()
	})

	s := &svc.ServiceContext{
		DBClient:                   client,
		InboundReceiptModel:        db.Collection("inbound_receipt"),
		InboundReceiptReceiveModel: db.Collection("inbound_receipt_receive"),
		OutboundOrderModel:         db.Collection("outbound_order"),
		OutboundMaterialModel:      db.Collection("outbound_material"),
		SupplierModel:              db.Collection("supplier"),
		SupplierTransactionModel:   db.Collection("supplier_transaction"),
		SupplierInvoiceModel:       db.Collection("supplier_invoice"),
		CustomerModel:              db.Collection("customer"),
		CustomerTransactionModel:   db.Collection("customer_transaction"),
		CustomerInvoiceModel:       db.Collection("customer_invoice"),
		CarrierModel:               db.Collection("carrier"),
		MaterialModel:              db.Collection("material"),
		MaterialPriceModel:         db.Collection("material_price"),
		InvoiceOpeningBalanceModel: db.Collection("invoice_opening_balance"),
		OrderRevisionLogModel:      db.Collection("order_revision_log"),
	}
	_, _ = s.InboundReceiptModel.Indexes().CreateOne(ctx, mongo.IndexModel{
		Keys:    bson.M{"code": 1},
		Options: options.Index().SetUnique(true),
	})
	_, _ = s.SupplierTransactionModel.Indexes().CreateOne(ctx, mongo.IndexModel{
		Keys: bson.M{"idempotency_key": 1},
		Options: options.Index().SetUnique(true).
			SetPartialFilterExpression(bson.M{"idempotency_key": bson.M{"$exists": true}}),
	})
	_, _ = s.CustomerTransactionModel.Indexes().CreateOne(ctx, mongo.IndexModel{
		Keys: bson.M{"idempotency_key": 1},
		Options: options.Index().SetUnique(true).
			SetPartialFilterExpression(bson.M{"idempotency_key": bson.M{"$type": "string", "$gt": ""}}),
	})
	return s, ctx
}

func TestSupplierInboundLifecycleAndPayableLedger(t *testing.T) {
	s, ctx := newInboundIntegrationService(t)
	now := time.Now().Unix()

	sup1 := model.Supplier{Id: primitive.NewObjectID(), Name: "华东钢厂", Code: "SUP001", Status: "活动", DefaultTaxMode: code.TaxModeIncluded}
	sup2 := model.Supplier{Id: primitive.NewObjectID(), Name: "华南特钢", Code: "SUP002", Status: "活动", DefaultTaxMode: code.TaxModeExcluded}
	mat1 := model.Material{Id: primitive.NewObjectID(), Name: "碳钢圆棒", Model: "45#-30", Specification: "Φ30", Unit: "吨"}
	if _, err := s.SupplierModel.InsertMany(ctx, []interface{}{sup1, sup2}); err != nil {
		t.Fatal(err)
	}
	if _, err := s.MaterialModel.InsertOne(ctx, mat1); err != nil {
		t.Fatal(err)
	}

	// 1. 仓管无价一步入库（拒绝生产入库）
	todayStr := timex.FormatDate(now)
	badResp, _ := NewAddLogic(ctx, s).Add(&types.InboundReceiptAddRequest{
		Type:          "生产入库",
		ReceivingDate: todayStr,
		Materials:     []types.InboundSimpleMaterial{{MaterialId: mat1.Id.Hex(), Quantity: 2}},
	})
	if badResp.Code != http.StatusBadRequest {
		t.Fatalf("expected production inbound rejected, got %+v", badResp)
	}

	addResp, err := NewAddLogic(ctx, s).Add(&types.InboundReceiptAddRequest{
		Type:          "采购入库",
		SupplierId:    sup1.Id.Hex(),
		ReceivingDate: todayStr,
		Materials:     []types.InboundSimpleMaterial{{MaterialId: mat1.Id.Hex(), Quantity: 2}},
		Annex:         []string{"inbound/receipt/2026/12/slip1.jpg"},
		Remark:        "首车到货",
	})
	if err != nil || addResp.Code != http.StatusOK || addResp.Data.Id == "" {
		t.Fatalf("add failed: %+v %v", addResp, err)
	}
	wantAddCode := "I-" + time.Unix(now, 0).In(inboundBeijingZone).Format("0601") + "-001"
	if addResp.Data.Code != wantAddCode {
		t.Fatalf("expected generated inbound code %q, got %q", wantAddCode, addResp.Data.Code)
	}
	receiptID := addResp.Data.Id

	// 待核价期间不产生供应商应付，不进入进项发票对账池
	if cnt, _ := s.SupplierTransactionModel.CountDocuments(ctx, bson.M{}); cnt != 0 {
		t.Fatalf("pending_review receipt must not post supplier transaction, got %d", cnt)
	}
	recBefore, _ := financeinvoice.NewReconciliationLogic(ctx, s).Reconciliation(&types.InvoiceReconciliationRequest{
		Side:      code.ReconcileSideSupplier,
		PartnerId: sup1.Id.Hex(),
	})
	if recBefore.Code != http.StatusOK || len(recBefore.Data.List) != 1 || recBefore.Data.List[0].PeriodBusinessAmount != 0 {
		t.Fatalf("pending_review receipt must not enter invoice reconciliation pool: %+v", recBefore)
	}

	// 2. 财务退回待修改 -> 仓管修改（清除 reject_reason）
	rejResp, err := NewFinanceRejectLogic(ctx, s).FinanceReject(&types.InboundFinanceRejectRequest{
		Id:         receiptID,
		RevisionNo: 1,
		Reason:     "送货单数量模糊请复核",
	})
	if err != nil || rejResp.Code != http.StatusOK {
		t.Fatalf("reject failed: %+v %v", rejResp, err)
	}
	updResp, err := NewUpdateLogic(ctx, s).Update(&types.InboundReceiptUpdateRequest{
		Id:            receiptID,
		RevisionNo:    2,
		Type:          "采购入库",
		SupplierId:    sup1.Id.Hex(),
		ReceivingDate: todayStr,
		Materials:     []types.InboundSimpleMaterial{{MaterialId: mat1.Id.Hex(), Quantity: 3}},
		Annex:         []string{"inbound/receipt/2026/12/slip1.jpg"},
	})
	if err != nil || updResp.Code != http.StatusOK {
		t.Fatalf("update failed: %+v %v", updResp, err)
	}

	// 3. 财务核价入账（运费 150 不计入供应商应付，仅物料 3*1000=3000 计入应付）
	appResp, err := NewFinanceApproveLogic(ctx, s).FinanceApprove(&types.InboundFinanceApproveRequest{
		Id:          receiptID,
		RevisionNo:  3,
		TaxMode:     code.TaxModeIncluded,
		CarrierCost: 150,
		OtherCost:   50,
		Materials:   []types.InboundPricedMaterial{{MaterialId: mat1.Id.Hex(), Quantity: 3, Price: 1000, TaxMode: code.TaxModeIncluded}},
	})
	if err != nil || appResp.Code != http.StatusOK {
		t.Fatalf("approve failed: %+v %v", appResp, err)
	}

	var sup1After model.Supplier
	_ = s.SupplierModel.FindOne(ctx, bson.M{"_id": sup1.Id}).Decode(&sup1After)
	if sup1After.PayableBalance != 3000 || sup1After.PrepaidBalance != 0 {
		t.Fatalf("expected supplier payable=3000 (excluding carrier/other cost), got payable=%v prepaid=%v", sup1After.PayableBalance, sup1After.PrepaidBalance)
	}

	// 已核验新单进入双轨进项发票对账池
	recAfter, _ := financeinvoice.NewReconciliationLogic(ctx, s).Reconciliation(&types.InvoiceReconciliationRequest{
		Side:      code.ReconcileSideSupplier,
		PartnerId: sup1.Id.Hex(),
	})
	if recAfter.Code != http.StatusOK || recAfter.Data.List[0].PeriodBusinessAmount != 3000 {
		t.Fatalf("approved single-doc receipt should enter invoice pool as 3000, got %+v", recAfter.Data.List)
	}

	// 4. 手工登记一笔付款 1000 -> 应付降为 2000
	payResp, err := customerfinance.PostPartnerTransaction(ctx, s, customerfinance.SupplierLedgerSpec(s), customerfinance.PartnerPostInput{
		PartnerId:       sup1.Id.Hex(),
		TransactionType: code.PartnerTxTypePayment,
		IdempotencyKey:  "manual-pay-1",
		Amount:          1000,
		Time:            now,
		Remark:          "对公转账",
	})
	if err != nil || payResp.Code != http.StatusOK {
		t.Fatalf("manual payment failed: %+v %v", payResp, err)
	}

	// 5. 调价 revise（1000 -> 1200，总价 3600，生成 +600 ap_adjustment，应付变为 2600）
	revResp, err := NewReviseLogic(ctx, s).Revise(&types.InboundReceiptReviseRequest{
		Id:         receiptID,
		RevisionNo: 4,
		Reason:     "钢厂调价",
		Materials:  []types.InboundReviseMaterial{{Index: 1, Id: mat1.Id.Hex(), Price: 1200, TaxMode: code.TaxModeIncluded}},
	})
	if err != nil || revResp.Code != http.StatusOK {
		t.Fatalf("revise failed: %+v %v", revResp, err)
	}
	_ = s.SupplierModel.FindOne(ctx, bson.M{"_id": sup1.Id}).Decode(&sup1After)
	if sup1After.PayableBalance != 2600 {
		t.Fatalf("expected supplier payable=2600 after revise +600, got %v", sup1After.PayableBalance)
	}

	// 6. 原单修正 correct 更换供应商 sup1 -> sup2（数量改为 4，单价 500，总价 2000）
	// sup1 撤销 3600 应付但保留 1000 手工付款 -> sup1 prepaid=1000；sup2 新增 2000 应付
	corrResp, err := NewCorrectLogic(ctx, s).Correct(&types.InboundReceiptCorrectRequest{
		Id:         receiptID,
		RevisionNo: 5,
		Type:       "外协入库",
		SupplierId: sup2.Id.Hex(),
		TaxMode:    code.TaxModeExcluded,
		Reason:     "录错供应商",
		Materials:  []types.InboundPricedMaterial{{MaterialId: mat1.Id.Hex(), Quantity: 4, Price: 500, TaxMode: code.TaxModeExcluded}},
	})
	if err != nil || corrResp.Code != http.StatusOK {
		t.Fatalf("correct failed: %+v %v", corrResp, err)
	}
	_ = s.SupplierModel.FindOne(ctx, bson.M{"_id": sup1.Id}).Decode(&sup1After)
	var sup2After model.Supplier
	_ = s.SupplierModel.FindOne(ctx, bson.M{"_id": sup2.Id}).Decode(&sup2After)
	if sup1After.PayableBalance != 0 || sup1After.PrepaidBalance != 1000 {
		t.Fatalf("expected sup1 payable=0 prepaid=1000 (manual payment preserved), got %v / %v", sup1After.PayableBalance, sup1After.PrepaidBalance)
	}
	if sup2After.PayableBalance != 2000 {
		t.Fatalf("expected sup2 payable=2000, got %v", sup2After.PayableBalance)
	}

	// 7. 预览删除 + 安全删除 sup2 单据 -> sup2 余额归零
	prevResp, err := NewRemovePreviewLogic(ctx, s).RemovePreview(&types.InboundReceiptIdRequest{Id: receiptID})
	if err != nil || prevResp.Code != http.StatusOK || !prevResp.Data.Allowed || prevResp.Data.BalanceBefore != 2000 || prevResp.Data.BalanceAfter != 0 {
		t.Fatalf("remove preview mismatch: %+v %v", prevResp, err)
	}
	delResp, err := NewRemoveLogic(ctx, s).Remove(&types.InboundReceiptRemoveRequest{Id: receiptID, PreviewToken: prevResp.Data.PreviewToken})
	if err != nil || delResp.Code != http.StatusOK {
		t.Fatalf("remove failed: %+v %v", delResp, err)
	}
	_ = s.SupplierModel.FindOne(ctx, bson.M{"_id": sup2.Id}).Decode(&sup2After)
	if sup2After.PayableBalance != 0 {
		t.Fatalf("expected sup2 payable=0 after delete, got %v", sup2After.PayableBalance)
	}
}

func TestReturnInboundAndLegacyReviseGuard(t *testing.T) {
	s, ctx := newInboundIntegrationService(t)
	now := time.Now().Unix()

	cust := model.Customer{Id: primitive.NewObjectID(), Name: "正时客户A", Code: "C001", Status: "活动", ReceivableBalance: 5000}
	sup := model.Supplier{Id: primitive.NewObjectID(), Name: "历史供应商", Code: "S999", Status: "活动"}
	mat := model.Material{Id: primitive.NewObjectID(), Name: "法兰", Model: "FL-10", Unit: "件"}
	_, _ = s.CustomerModel.InsertOne(ctx, cust)
	_, _ = s.SupplierModel.InsertOne(ctx, sup)
	_, _ = s.MaterialModel.InsertOne(ctx, mat)
	// 期初客户应收 5000
	_, err := customerfinance.PostTransaction(ctx, s, customerfinance.PostTransactionRequest{
		TransactionType: code.TransactionTypeOpeningAR,
		Status:          code.TransactionStatusConfirmed,
		Code:            code.NextCustomerTransactionCode(),
		SourceType:      code.SourceTypeOpening,
		IdempotencyKey:  "opening-c1",
		CustomerId:      cust.Id.Hex(),
		CustomerName:    cust.Name,
		Amount:          5000,
		Time:            now - 86400,
		CreatedAt:       now - 86400,
	})
	if err != nil {
		t.Fatal(err)
	}

	// 1. 退货入库：一步带价录单冲减客户应收 800 -> 余额 4200
	fastResp, err := NewFastAddLogic(ctx, s).FastAdd(&types.InboundFastRequest{
		Type:          "退货入库",
		CustomerId:    cust.Id.Hex(),
		ReceivingDate: timex.FormatDate(now),
		TaxMode:       code.TaxModeIncluded,
		Materials:     []types.InboundPricedMaterial{{MaterialId: mat.Id.Hex(), Quantity: 4, Price: 200, TaxMode: code.TaxModeIncluded}},
	})
	if err != nil || fastResp.Code != http.StatusOK {
		t.Fatalf("fast return add failed: %+v %v", fastResp, err)
	}
	wantFastCode := "I-" + time.Unix(now, 0).In(inboundBeijingZone).Format("0601") + "-001"
	if fastResp.Data.Code != wantFastCode {
		t.Fatalf("expected generated fast inbound code %q, got %q", wantFastCode, fastResp.Data.Code)
	}
	var custAfter model.Customer
	_ = s.CustomerModel.FindOne(ctx, bson.M{"_id": cust.Id}).Decode(&custAfter)
	if custAfter.ReceivableBalance != 4200 {
		t.Fatalf("expected customer receivable=4200, got %v", custAfter.ReceivableBalance)
	}

	// 删除退货单 -> 余额恢复 5000
	prev, _ := NewRemovePreviewLogic(ctx, s).RemovePreview(&types.InboundReceiptIdRequest{Id: fastResp.Data.Id})
	if !prev.Data.Allowed || prev.Data.BalanceBefore != 4200 || prev.Data.BalanceAfter != 5000 {
		t.Fatalf("unexpected return remove preview: %+v", prev.Data)
	}
	del, _ := NewRemoveLogic(ctx, s).Remove(&types.InboundReceiptRemoveRequest{Id: fastResp.Data.Id, PreviewToken: prev.Data.PreviewToken})
	if del.Code != http.StatusOK {
		t.Fatalf("delete return failed: %+v", del)
	}
	_ = s.CustomerModel.FindOne(ctx, bson.M{"_id": cust.Id}).Decode(&custAfter)
	if custAfter.ReceivableBalance != 5000 {
		t.Fatalf("expected customer receivable restored to 5000, got %v", custAfter.ReceivableBalance)
	}

	// 2. 历史采购旧单（无 ledger_status / 无 finance_status）调价时绝不补发历史应付
	legacyReceipt := model.InboundReceipt{
		Id:            primitive.NewObjectID(),
		Status:        "入库完成",
		Type:          "采购入库",
		Code:          "I-LEGACY-001",
		SupplierId:    sup.Id.Hex(),
		SupplierName:  sup.Name,
		ReceivingDate: now - 86400*10,
		TotalAmount:   1000,
		Materials: []model.InboundMaterial{
			{Id: mat.Id.Hex(), Index: 1, Name: mat.Name, Model: mat.Model, Unit: mat.Unit, EstimatedQuantity: 10, ActualQuantity: 10, Price: 100, Status: "入库完成"},
		},
	}
	_, _ = s.InboundReceiptModel.InsertOne(ctx, legacyReceipt)
	revLegacy, err := NewReviseLogic(ctx, s).Revise(&types.InboundReceiptReviseRequest{
		Id:        legacyReceipt.Id.Hex(),
		Reason:    "补录历史单价",
		Materials: []types.InboundReviseMaterial{{Index: 1, Id: mat.Id.Hex(), Price: 120, TaxMode: code.TaxModeIncluded}},
	})
	if err != nil || revLegacy.Code != http.StatusOK {
		t.Fatalf("legacy revise failed: %+v %v", revLegacy, err)
	}
	if cnt, _ := s.SupplierTransactionModel.CountDocuments(ctx, bson.M{"partner_id": sup.Id.Hex()}); cnt != 0 {
		t.Fatalf("legacy purchase receipt revise must NOT backfill supplier_transaction, got %d", cnt)
	}
}
