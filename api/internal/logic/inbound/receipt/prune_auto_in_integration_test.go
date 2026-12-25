package receipt

import (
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

func newAutoInPruneIntegrationService(t *testing.T) (*svc.ServiceContext, context.Context) {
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
	ctx = context.WithValue(ctx, "name", "AUTO_IN修剪集成测试")

	dbName := "wms_prune_auto_in_test_" + primitive.NewObjectID().Hex()
	client, err := mongo.Connect(ctx, options.Client().ApplyURI(uri).SetAppName(dbName).SetServerSelectionTimeout(5*time.Second))
	if err != nil {
		cancel()
		t.Fatal(err)
	}
	db := client.Database(dbName)
	cols := []string{
		"inbound_receipt", "inbound_receipt_receive",
		"supplier", "supplier_transaction", "supplier_invoice",
		"customer", "customer_transaction", "customer_invoice",
		"carrier", "carrier_transaction",
		"order_revision_log", "inventory", "outbound_material",
		"material", "operating_entity", "invoice_opening_balance",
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
		SupplierModel:              db.Collection("supplier"),
		SupplierTransactionModel:   db.Collection("supplier_transaction"),
		SupplierInvoiceModel:       db.Collection("supplier_invoice"),
		CustomerModel:              db.Collection("customer"),
		CustomerTransactionModel:   db.Collection("customer_transaction"),
		CustomerInvoiceModel:       db.Collection("customer_invoice"),
		CarrierModel:               db.Collection("carrier"),
		CarrierTransactionModel:    db.Collection("carrier_transaction"),
		OrderRevisionLogModel:      db.Collection("order_revision_log"),
		InventoryModel:             db.Collection("inventory"),
		OutboundMaterialModel:      db.Collection("outbound_material"),
		MaterialModel:              db.Collection("material"),
		OperatingEntityModel:       db.Collection("operating_entity"),
		InvoiceOpeningBalanceModel: db.Collection("invoice_opening_balance"),
	}
	_, _ = s.InboundReceiptModel.Indexes().CreateOne(ctx, mongo.IndexModel{
		Keys:    bson.M{"code": 1},
		Options: options.Index().SetUnique(true),
	})
	return s, ctx
}

func TestPruneHistoricalAutoInReceiptsEndToEnd(t *testing.T) {
	s, ctx := newAutoInPruneIntegrationService(t)
	now := time.Now().Unix()

	// 1. 插入 5 条合法可修剪的历史 AUTO_IN_（其中 1 条携带未在 Go struct 中声明的旧字段，用于校验无损归档回滚）
	safeIDs := make([]primitive.ObjectID, 5)
	for i := 0; i < 5; i++ {
		oid := primitive.NewObjectID()
		safeIDs[i] = oid
		doc := bson.D{
			{Key: "_id", Value: oid},
			{Key: "status", Value: "入库完成"},
			{Key: "type", Value: "生产入库"},
			{Key: "code", Value: "AUTO_IN_O-20260508-00" + string(rune('1'+i))},
			{Key: "receiving_date", Value: now - int64(86400*(10-i))},
			{Key: "total_amount", Value: float64(0)},
			{Key: "materials", Value: bson.A{
				bson.D{
					{Key: "id", Value: primitive.NewObjectID().Hex()},
					{Key: "index", Value: 1},
					{Key: "price", Value: float64(0)},
					{Key: "name", Value: "圆钢"},
					{Key: "model", Value: "M10"},
					{Key: "estimated_quantity", Value: float64(10000)},
					{Key: "actual_quantity", Value: float64(10000)},
					{Key: "unit", Value: "件"},
					{Key: "status", Value: "入库完成"},
				},
			}},
			{Key: "remark", Value: "极速出库自动补入库，来源出库单:O-20260508-00" + string(rune('1'+i))},
			{Key: "created_at", Value: now - int64(86400*(10-i))},
			{Key: "updated_at", Value: now - int64(86400*(10-i))},
		}
		if i == 0 {
			doc = append(doc, bson.E{Key: "legacy_extra_field", Value: "keep-on-rollback"})
		}
		if _, err := s.InboundReceiptModel.InsertOne(ctx, doc); err != nil {
			t.Fatal(err)
		}
	}

	// 2. 插入正常非 AUTO_IN_ 入库单（包括合法手工「生产入库」与「采购入库」），绝不可误删
	normalDocs := []interface{}{
		model.InboundReceipt{Id: primitive.NewObjectID(), Code: "I-2605-001", Type: "生产入库", Status: "入库完成", ReceivingDate: now - 86400},
		model.InboundReceipt{Id: primitive.NewObjectID(), Code: "I-2612-001", Type: "采购入库", Status: "已入库", ReceivingDate: now},
	}
	if _, err := s.InboundReceiptModel.InsertMany(ctx, normalDocs); err != nil {
		t.Fatal(err)
	}

	// 3. 插入异常 AUTO_IN_ 单据：字段异常 + 各关联集合引用异常（均必须被拦截保留）
	blockedFieldID := primitive.NewObjectID()
	blockedRecvID := primitive.NewObjectID()
	blockedSupTxID := primitive.NewObjectID()
	blockedCustTxID := primitive.NewObjectID()
	blockedSupInvID := primitive.NewObjectID()
	blockedRevLogID := primitive.NewObjectID()

	blockedDocs := []interface{}{
		model.InboundReceipt{Id: blockedFieldID, Code: "AUTO_IN_BAD_PRICE", Type: "生产入库", Status: "入库完成", TotalAmount: 100},
		model.InboundReceipt{Id: blockedRecvID, Code: "AUTO_IN_HAS_RECV", Type: "生产入库", Status: "入库完成", TotalAmount: 0},
		model.InboundReceipt{Id: blockedSupTxID, Code: "AUTO_IN_HAS_SUPTX", Type: "生产入库", Status: "入库完成", TotalAmount: 0},
		model.InboundReceipt{Id: blockedCustTxID, Code: "AUTO_IN_HAS_CUSTTX", Type: "生产入库", Status: "入库完成", TotalAmount: 0},
		model.InboundReceipt{Id: blockedSupInvID, Code: "AUTO_IN_HAS_SUPINV", Type: "生产入库", Status: "入库完成", TotalAmount: 0},
		model.InboundReceipt{Id: blockedRevLogID, Code: "AUTO_IN_HAS_REVLOG", Type: "生产入库", Status: "入库完成", TotalAmount: 0},
	}
	if _, err := s.InboundReceiptModel.InsertMany(ctx, blockedDocs); err != nil {
		t.Fatal(err)
	}

	_, _ = s.InboundReceiptReceiveModel.InsertOne(ctx, model.InboundReceive{Id: primitive.NewObjectID(), InboundReceiptId: blockedRecvID.Hex(), Code: "REC-1"})
	_, _ = s.SupplierTransactionModel.InsertOne(ctx, model.PartnerTransaction{Id: primitive.NewObjectID(), SourceId: blockedSupTxID.Hex(), SourceCode: "AUTO_IN_HAS_SUPTX"})
	_, _ = s.CustomerTransactionModel.InsertOne(ctx, model.CustomerTransaction{Id: primitive.NewObjectID(), OrderCode: "AUTO_IN_HAS_CUSTTX"})
	_, _ = s.SupplierInvoiceModel.InsertOne(ctx, model.SupplierInvoice{Id: primitive.NewObjectID(), RelatedCodes: []string{"AUTO_IN_HAS_SUPINV"}})
	_, _ = s.OrderRevisionLogModel.InsertOne(ctx, model.OrderRevisionLog{Id: primitive.NewObjectID(), DocType: code.RevisionDocInbound, DocId: blockedRevLogID.Hex(), DocCode: "AUTO_IN_HAS_REVLOG"})

	// 4. 插入伴生 inventory（1 条被 outbound_material 引用，1 条孤立），修剪后必须原封不动
	invRefID := primitive.NewObjectID()
	invOrphanID := primitive.NewObjectID()
	_, _ = s.InventoryModel.InsertMany(ctx, []interface{}{
		model.Inventory{Id: invRefID, Type: "生产入库", ReceiptCode: "AUTO_IN_O-20260508-001", Quantity: 10000, AvailableQuantity: 9900},
		model.Inventory{Id: invOrphanID, Type: "生产入库", ReceiptCode: "AUTO_IN_O-20260508-002", Quantity: 10000, AvailableQuantity: 10000},
	})
	_, _ = s.OutboundMaterialModel.InsertOne(ctx, model.OutboundOrderMaterial{
		Id:         primitive.NewObjectID(),
		OrderCode:  "O-20260508-001",
		Inventorys: []model.OutboundMaterialInventory{{InventoryId: invRefID.Hex(), ShipmentQuantity: 100}},
	})

	archiveCol := "archive_inbound_receipt_auto_in_20261225"

	// Step A: Dry-Run 体检，零写入
	dryReport, err := PruneHistoricalAutoInReceipts(ctx, s, AutoInPruneOptions{
		Apply:             false,
		ArchiveCollection: archiveCol,
		BatchSize:         2,
		Now:               now,
	})
	if err != nil {
		t.Fatalf("dry-run failed: %v", err)
	}
	if dryReport.Mode != "dry-run" || dryReport.MatchedAutoInTotal != 11 || dryReport.SafeCount != 5 || dryReport.BlockedCount != 6 {
		t.Fatalf("unexpected dry-run report: %+v", dryReport)
	}
	if dryReport.NonAutoInBefore != 2 || dryReport.TotalInboundBefore != 13 || dryReport.DeletedCount != 0 {
		t.Fatalf("unexpected dry-run counts: %+v", dryReport)
	}
	if !dryReport.InventoryAudit.Untouched || dryReport.InventoryAudit.TotalAutoInBatches != 2 ||
		dryReport.InventoryAudit.ReferencedByOutbound != 1 || dryReport.InventoryAudit.UnreferencedOrphanCount != 1 {
		t.Fatalf("unexpected inventory audit: %+v", dryReport.InventoryAudit)
	}
	if cnt, _ := s.InboundReceiptModel.CountDocuments(ctx, bson.M{}); cnt != 13 {
		t.Fatalf("dry-run must not delete any document, count=%d", cnt)
	}

	// Step B: Apply 执行（BatchSize=2，分 3 批事务删 5 条安全单，保留 6 条异常单 + 2 条正常单 + 2 条 inventory）
	applyReport, err := PruneHistoricalAutoInReceipts(ctx, s, AutoInPruneOptions{
		Apply:             true,
		ArchiveCollection: archiveCol,
		BatchSize:         2,
		Now:               now,
	})
	if err != nil {
		t.Fatalf("apply failed: %v", err)
	}
	if applyReport.Mode != "apply" || applyReport.ArchivedInserted != 5 || applyReport.DeletedCount != 5 ||
		applyReport.BatchesCommitted != 3 || applyReport.RemainingAutoInAfter != 6 || applyReport.NonAutoInAfter != 2 {
		t.Fatalf("unexpected apply report: %+v", applyReport)
	}
	if invCnt, _ := s.InventoryModel.CountDocuments(ctx, bson.M{}); invCnt != 2 {
		t.Fatalf("inventory collection must remain untouched, got %d", invCnt)
	}

	// Step C: 幂等重跑 Apply（已无 safe 单，删除 0 条）
	rerunReport, err := PruneHistoricalAutoInReceipts(ctx, s, AutoInPruneOptions{
		Apply:             true,
		ArchiveCollection: archiveCol,
		BatchSize:         2,
		Now:               now,
	})
	if err != nil {
		t.Fatalf("idempotent rerun failed: %v", err)
	}
	if rerunReport.SafeCount != 0 || rerunReport.DeletedCount != 0 || rerunReport.RemainingAutoInAfter != 6 {
		t.Fatalf("unexpected rerun report: %+v", rerunReport)
	}

	// Step D: Rollback Dry-Run -> Apply 无损恢复，并核验 legacy_extra_field 完好无损
	rbDry, err := RollbackPrunedAutoInReceipts(ctx, s, AutoInRollbackOptions{
		Apply:             false,
		ArchiveCollection: archiveCol,
		BatchSize:         2,
	})
	if err != nil {
		t.Fatalf("rollback dry-run failed: %v", err)
	}
	if rbDry.ArchiveTotal != 5 || rbDry.ToRestoreCount != 5 || rbDry.ConflictCount != 0 || rbDry.RestoredCount != 0 {
		t.Fatalf("unexpected rollback dry-run: %+v", rbDry)
	}

	rbApply, err := RollbackPrunedAutoInReceipts(ctx, s, AutoInRollbackOptions{
		Apply:             true,
		ArchiveCollection: archiveCol,
		BatchSize:         2,
	})
	if err != nil {
		t.Fatalf("rollback apply failed: %v", err)
	}
	if rbApply.RestoredCount != 5 || rbApply.BatchesCommitted != 3 {
		t.Fatalf("unexpected rollback apply: %+v", rbApply)
	}
	var restoredFirst bson.M
	if err = s.InboundReceiptModel.FindOne(ctx, bson.M{"_id": safeIDs[0]}).Decode(&restoredFirst); err != nil {
		t.Fatalf("restored doc missing: %v", err)
	}
	if restoredFirst["legacy_extra_field"] != "keep-on-rollback" {
		t.Fatalf("expected lossless legacy_extra_field restored, got %+v", restoredFirst)
	}

	// Step E: 幂等再次 Rollback（全部 already_present，插入 0 条）
	rbAgain, err := RollbackPrunedAutoInReceipts(ctx, s, AutoInRollbackOptions{
		Apply:             true,
		ArchiveCollection: archiveCol,
		BatchSize:         2,
	})
	if err != nil {
		t.Fatalf("idempotent rollback failed: %v", err)
	}
	if rbAgain.AlreadyPresent != 5 || rbAgain.ToRestoreCount != 0 || rbAgain.RestoredCount != 0 {
		t.Fatalf("unexpected idempotent rollback: %+v", rbAgain)
	}
}

func TestInboundCreateRejectsReservedAutoInPrefix(t *testing.T) {
	s, ctx := newAutoInPruneIntegrationService(t)
	now := time.Now().Unix()

	sup := model.Supplier{Id: primitive.NewObjectID(), Name: "华东钢厂", Code: "S001", Status: "活动", DefaultTaxMode: code.TaxModeIncluded}
	mat := model.Material{Id: primitive.NewObjectID(), Name: "圆钢", Model: "M20", Unit: "吨"}
	_, _ = s.SupplierModel.InsertOne(ctx, sup)
	_, _ = s.MaterialModel.InsertOne(ctx, mat)

	today := timex.FormatDate(now)
	addResp, err := NewAddLogic(ctx, s).Add(&types.InboundReceiptAddRequest{
		Code:          "AUTO_IN_MANUAL_001",
		Type:          "采购入库",
		SupplierId:    sup.Id.Hex(),
		ReceivingDate: today,
		Materials:     []types.InboundSimpleMaterial{{MaterialId: mat.Id.Hex(), Quantity: 2}},
	})
	if err != nil || addResp.Code != http.StatusBadRequest {
		t.Fatalf("expected Add to reject AUTO_IN_ prefix, got resp=%+v err=%v", addResp, err)
	}

	fastResp, err := NewFastAddLogic(ctx, s).FastAdd(&types.InboundFastRequest{
		Code:          "AUTO_IN_MANUAL_002",
		Type:          "采购入库",
		SupplierId:    sup.Id.Hex(),
		ReceivingDate: today,
		TaxMode:       code.TaxModeIncluded,
		Materials:     []types.InboundPricedMaterial{{MaterialId: mat.Id.Hex(), Quantity: 2, Price: 100, TaxMode: code.TaxModeIncluded}},
	})
	if err != nil || fastResp.Code != http.StatusBadRequest {
		t.Fatalf("expected FastAdd to reject AUTO_IN_ prefix, got resp=%+v err=%v", fastResp, err)
	}
}
