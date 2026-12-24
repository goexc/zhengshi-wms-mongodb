package receipt

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
	"context"
	"fmt"
	"net/http"
	"os"
	"testing"
	"time"

	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
)

func TestNormalizeRecentSupplierParams(t *testing.T) {
	days, limit := normalizeRecentSupplierParams(0, 0)
	if days != 5 || limit != 5 {
		t.Fatalf("defaults = (%d, %d), want (5, 5)", days, limit)
	}
	days, limit = normalizeRecentSupplierParams(-2, -5)
	if days != 5 || limit != 5 {
		t.Fatalf("negative clamp = (%d, %d), want (5, 5)", days, limit)
	}
	days, limit = normalizeRecentSupplierParams(120, 50)
	if days != 90 || limit != 20 {
		t.Fatalf("upper clamp = (%d, %d), want (90, 20)", days, limit)
	}
	days, limit = normalizeRecentSupplierParams(7, 8)
	if days != 7 || limit != 8 {
		t.Fatalf("valid passthrough = (%d, %d), want (7, 8)", days, limit)
	}
}

func TestRecentSupplierWindowStartUnixBeijingCalendar(t *testing.T) {
	now := time.Date(2026, 12, 25, 0, 15, 0, 0, inboundBeijingZone).Unix()
	want := time.Date(2026, 12, 21, 0, 0, 0, 0, inboundBeijingZone).Unix()
	if got := recentSupplierWindowStartUnix(now, 5); got != want {
		t.Fatalf("5-day window start = %d, want %d", got, want)
	}

	newYearNow := time.Date(2026, 1, 2, 1, 0, 0, 0, inboundBeijingZone).Unix()
	wantCrossYear := time.Date(2025, 12, 29, 0, 0, 0, 0, inboundBeijingZone).Unix()
	if got := recentSupplierWindowStartUnix(newYearNow, 5); got != wantCrossYear {
		t.Fatalf("cross-year 5-day window start = %d, want %d", got, wantCrossYear)
	}
}

func TestAssembleRecentSupplierItemsFiltersDeletedAndRespectsLimit(t *testing.T) {
	s1 := primitive.NewObjectID()
	s2 := primitive.NewObjectID()
	sDeleted := primitive.NewObjectID()
	s3 := primitive.NewObjectID()

	stats := []recentSupplierAgg{
		{SupplierId: s1.Hex(), ReceiptCount: 9, LastCreatedAt: 2000},
		{SupplierId: sDeleted.Hex(), ReceiptCount: 7, LastCreatedAt: 1900},
		{SupplierId: s2.Hex(), ReceiptCount: 5, LastCreatedAt: 1800},
		{SupplierId: s3.Hex(), ReceiptCount: 3, LastCreatedAt: 1700},
	}
	supMap := map[string]model.Supplier{
		s1.Hex(): {
			Id:                       s1,
			Name:                     "高频供应商A",
			Code:                     "S001",
			DefaultTaxMode:           "",
			OperatingEntityId:        "oe1",
			OperatingEntityName:      "正时主体A",
			OperatingEntityShortName: "正时A",
		},
		s2.Hex(): {
			Id:             s2,
			Name:           "高频供应商B",
			Code:           "S002",
			DefaultTaxMode: code.TaxModeExcluded,
		},
		s3.Hex(): {
			Id:   s3,
			Name: "高频供应商C",
			Code: "S003",
		},
	}

	got := assembleRecentSupplierItems(stats, supMap, 2)
	if len(got) != 2 {
		t.Fatalf("len = %d, want 2", len(got))
	}
	if got[0].SupplierId != s1.Hex() || got[0].DefaultTaxMode != code.TaxModeIncluded || got[0].OperatingEntityShortName != "正时A" || got[0].ReceiptCount != 9 {
		t.Fatalf("unexpected item[0]: %+v", got[0])
	}
	if got[1].SupplierId != s2.Hex() || got[1].DefaultTaxMode != code.TaxModeExcluded || got[1].ReceiptCount != 5 {
		t.Fatalf("unexpected item[1]: %+v", got[1])
	}
}

func TestRecentSuppliersIntegration(t *testing.T) {
	uri := os.Getenv("WMS_TEST_MONGO_URI")
	if uri == "" {
		t.Skip("set WMS_TEST_MONGO_URI to run recent suppliers MongoDB integration test")
	}

	ctx, cancel := context.WithTimeout(context.Background(), 20*time.Second)
	defer cancel()

	client, err := mongo.Connect(ctx, options.Client().ApplyURI(uri))
	if err != nil {
		t.Fatalf("connect test mongo: %v", err)
	}
	defer func() { _ = client.Disconnect(context.Background()) }()

	dbName := fmt.Sprintf("wms_recent_suppliers_test_%d", time.Now().UnixNano())
	db := client.Database(dbName)
	defer func() { _ = db.Drop(context.Background()) }()

	svcCtx := &svc.ServiceContext{
		DBClient:            client,
		InboundReceiptModel: db.Collection("inbound_receipt"),
		SupplierModel:       db.Collection("supplier"),
	}
	if err = svc.EnsureCoreOperationalIndexes(ctx, svcCtx); err != nil {
		t.Fatalf("ensure core operational indexes: %v", err)
	}

	now := time.Date(2026, 12, 25, 10, 0, 0, 0, inboundBeijingZone).Unix()
	dayStart := time.Date(2026, 12, 25, 0, 0, 0, 0, inboundBeijingZone).Unix()
	within5Days := dayStart - 4*86400 + 60 // 12-21 00:01:00
	before5Days := dayStart - 4*86400 - 60 // 12-20 23:59:00

	suppliers := make([]model.Supplier, 7)
	for i := range suppliers {
		status := "活动"
		if i == 6 {
			status = "删除"
		}
		suppliers[i] = model.Supplier{
			Id:             primitive.NewObjectID(),
			Name:           fmt.Sprintf("供应商-%d", i+1),
			Code:           fmt.Sprintf("S0000%d", i+1),
			Status:         status,
			DefaultTaxMode: code.TaxModeIncluded,
		}
		if _, err = svcCtx.SupplierModel.InsertOne(ctx, suppliers[i]); err != nil {
			t.Fatalf("insert supplier %d: %v", i, err)
		}
	}

	insertReceipt := func(sid, cid, typ, status string, createdAt, receivingDate int64) {
		doc := model.InboundReceipt{
			Id:            primitive.NewObjectID(),
			Code:          "I-" + primitive.NewObjectID().Hex(),
			Status:        status,
			Type:          typ,
			SupplierId:    sid,
			CustomerId:    cid,
			ReceivingDate: receivingDate,
			CreatedAt:     createdAt,
			UpdatedAt:     createdAt,
		}
		if _, err = svcCtx.InboundReceiptModel.InsertOne(ctx, doc); err != nil {
			t.Fatalf("insert inbound receipt: %v", err)
		}
	}

	// 供应商1：3单（采购+外协，补录上月日期，验证按 created_at 统计而非 receiving_date）
	insertReceipt(suppliers[0].Id.Hex(), "", "采购入库", code.InboundStatusReceived, now-3600, dayStart)
	insertReceipt(suppliers[0].Id.Hex(), "", "外协入库", code.InboundStatusReceived, now-1800, dayStart-30*86400)
	insertReceipt(suppliers[0].Id.Hex(), "", "采购入库", code.InboundStatusReceived, within5Days, dayStart-20*86400)
	// 作废单不计入
	insertReceipt(suppliers[0].Id.Hex(), "", "采购入库", "作废", now-10, dayStart)

	// 供应商2：2单，最近录入在 now-100（与供应商3同为2单，但更新）
	insertReceipt(suppliers[1].Id.Hex(), "", "采购入库", code.InboundStatusReceived, now-100, dayStart)
	insertReceipt(suppliers[1].Id.Hex(), "", "外协入库", code.InboundStatusReceived, now-500, dayStart)

	// 供应商3：2单，最近录入在 now-200（外加1单超出5天窗口，不计入）
	insertReceipt(suppliers[2].Id.Hex(), "", "采购入库", code.InboundStatusReceived, now-200, dayStart)
	insertReceipt(suppliers[2].Id.Hex(), "", "采购入库", code.InboundStatusReceived, now-600, dayStart)
	insertReceipt(suppliers[2].Id.Hex(), "", "采购入库", code.InboundStatusReceived, before5Days, dayStart-10*86400)

	// 供应商4、5、6：各1单（验证默认只返回前5条）
	insertReceipt(suppliers[3].Id.Hex(), "", "采购入库", code.InboundStatusReceived, now-300, dayStart)
	insertReceipt(suppliers[4].Id.Hex(), "", "采购入库", code.InboundStatusReceived, now-400, dayStart)
	insertReceipt(suppliers[5].Id.Hex(), "", "采购入库", code.InboundStatusReceived, now-900, dayStart)

	// 退货入库（无 supplier_id）不计入
	insertReceipt("", primitive.NewObjectID().Hex(), "退货入库", code.InboundStatusReceived, now-50, dayStart)

	// 已删除供应商7：5单，必须剔除且不影响返回满5条
	for i := 0; i < 5; i++ {
		insertReceipt(suppliers[6].Id.Hex(), "", "采购入库", code.InboundStatusReceived, now-int64(i*10), dayStart)
	}

	logic := NewRecentSuppliersLogic(ctx, svcCtx)
	logic.nowFn = func() int64 { return now }

	resp, err := logic.RecentSuppliers(&types.InboundRecentSuppliersRequest{})
	if err != nil {
		t.Fatalf("RecentSuppliers err: %v", err)
	}
	if resp.Code != http.StatusOK {
		t.Fatalf("resp.Code = %d, msg = %s", resp.Code, resp.Msg)
	}
	if len(resp.Data) != 5 {
		t.Fatalf("len(resp.Data) = %d, want 5", len(resp.Data))
	}

	wantOrder := []struct {
		id    string
		count int64
	}{
		{suppliers[0].Id.Hex(), 3},
		{suppliers[1].Id.Hex(), 2},
		{suppliers[2].Id.Hex(), 2},
		{suppliers[3].Id.Hex(), 1},
		{suppliers[4].Id.Hex(), 1},
	}
	for i, w := range wantOrder {
		if resp.Data[i].SupplierId != w.id || resp.Data[i].ReceiptCount != w.count {
			t.Fatalf("rank %d = (%s, count=%d), want (%s, count=%d)",
				i, resp.Data[i].SupplierId, resp.Data[i].ReceiptCount, w.id, w.count)
		}
	}
}
