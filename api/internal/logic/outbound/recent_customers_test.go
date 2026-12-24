package outbound

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	financeCode "api/pkg/code"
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

func TestNormalizeRecentCustomerParams(t *testing.T) {
	days, limit := normalizeRecentCustomerParams(0, 0)
	if days != 5 || limit != 5 {
		t.Fatalf("defaults = (%d, %d), want (5, 5)", days, limit)
	}
	days, limit = normalizeRecentCustomerParams(-3, -1)
	if days != 5 || limit != 5 {
		t.Fatalf("negative clamp = (%d, %d), want (5, 5)", days, limit)
	}
	days, limit = normalizeRecentCustomerParams(180, 50)
	if days != 90 || limit != 20 {
		t.Fatalf("upper clamp = (%d, %d), want (90, 20)", days, limit)
	}
	days, limit = normalizeRecentCustomerParams(7, 8)
	if days != 7 || limit != 8 {
		t.Fatalf("valid passthrough = (%d, %d), want (7, 8)", days, limit)
	}
}

func TestRecentCustomerWindowStartUnixBeijingCalendar(t *testing.T) {
	// 2026-12-24 23:34:19 +08:00 -> 近5个自然日（12-20, 21, 22, 23, 24）起点应为 2026-12-20 00:00:00 +08:00
	now := time.Date(2026, 12, 24, 23, 34, 19, 0, outboundBeijingZone).Unix()
	want := time.Date(2026, 12, 20, 0, 0, 0, 0, outboundBeijingZone).Unix()
	if got := recentCustomerWindowStartUnix(now, 5); got != want {
		t.Fatalf("5-day window start = %d, want %d", got, want)
	}

	// 跨年边界：2026-01-02 01:00:00 +08:00 近5天起点应为 2025-12-29 00:00:00 +08:00
	newYearNow := time.Date(2026, 1, 2, 1, 0, 0, 0, outboundBeijingZone).Unix()
	wantCrossYear := time.Date(2025, 12, 29, 0, 0, 0, 0, outboundBeijingZone).Unix()
	if got := recentCustomerWindowStartUnix(newYearNow, 5); got != wantCrossYear {
		t.Fatalf("cross-year 5-day window start = %d, want %d", got, wantCrossYear)
	}

	// 1天窗口：应等于今日北京时间零点
	wantToday := time.Date(2026, 12, 24, 0, 0, 0, 0, outboundBeijingZone).Unix()
	if got := recentCustomerWindowStartUnix(now, 1); got != wantToday {
		t.Fatalf("1-day window start = %d, want %d", got, wantToday)
	}
}

func TestAssembleRecentCustomerItemsFiltersMissingAndRespectsLimit(t *testing.T) {
	c1 := primitive.NewObjectID()
	c2 := primitive.NewObjectID()
	cDeleted := primitive.NewObjectID()
	c3 := primitive.NewObjectID()

	stats := []recentCustomerAgg{
		{CustomerId: c1.Hex(), OrderCount: 10, LastCreatedAt: 2000},
		{CustomerId: cDeleted.Hex(), OrderCount: 8, LastCreatedAt: 1900},
		{CustomerId: c2.Hex(), OrderCount: 6, LastCreatedAt: 1800},
		{CustomerId: c3.Hex(), OrderCount: 4, LastCreatedAt: 1700},
	}
	custMap := map[string]model.Customer{
		c1.Hex(): {
			Id:                       c1,
			Name:                     "高频客户A",
			Code:                     "C001",
			DefaultTaxMode:           "",
			OperatingEntityId:        "oe1",
			OperatingEntityName:      "正时主体A",
			OperatingEntityShortName: "正时A",
		},
		c2.Hex(): {
			Id:             c2,
			Name:           "高频客户B",
			Code:           "C002",
			DefaultTaxMode: financeCode.TaxModeExcluded,
		},
		c3.Hex(): {
			Id:   c3,
			Name: "高频客户C",
			Code: "C003",
		},
	}

	got := assembleRecentCustomerItems(stats, custMap, 2)
	if len(got) != 2 {
		t.Fatalf("len = %d, want 2", len(got))
	}
	if got[0].CustomerId != c1.Hex() || got[0].DefaultTaxMode != financeCode.TaxModeIncluded || got[0].OperatingEntityShortName != "正时A" || got[0].OrderCount != 10 {
		t.Fatalf("unexpected item[0]: %+v", got[0])
	}
	if got[1].CustomerId != c2.Hex() || got[1].DefaultTaxMode != financeCode.TaxModeExcluded || got[1].OrderCount != 6 {
		t.Fatalf("unexpected item[1]: %+v", got[1])
	}
}

func TestRecentCustomersIntegration(t *testing.T) {
	uri := os.Getenv("WMS_TEST_MONGO_URI")
	if uri == "" {
		t.Skip("set WMS_TEST_MONGO_URI to run recent customers MongoDB integration test")
	}

	ctx, cancel := context.WithTimeout(context.Background(), 20*time.Second)
	defer cancel()

	client, err := mongo.Connect(ctx, options.Client().ApplyURI(uri))
	if err != nil {
		t.Fatalf("connect test mongo: %v", err)
	}
	defer func() { _ = client.Disconnect(context.Background()) }()

	dbName := fmt.Sprintf("wms_recent_customers_test_%d", time.Now().UnixNano())
	db := client.Database(dbName)
	defer func() { _ = db.Drop(context.Background()) }()

	svcCtx := &svc.ServiceContext{
		DBClient:           client,
		OutboundOrderModel: db.Collection("outbound_order"),
		CustomerModel:      db.Collection("customer"),
	}
	if err = svc.EnsureCoreOperationalIndexes(ctx, svcCtx); err != nil {
		t.Fatalf("ensure core operational indexes: %v", err)
	}

	now := time.Date(2026, 12, 24, 15, 0, 0, 0, outboundBeijingZone).Unix()
	dayStart := time.Date(2026, 12, 24, 0, 0, 0, 0, outboundBeijingZone).Unix()
	within5Days := dayStart - 4*86400 + 60 // 12-20 00:01:00（在近5天内）
	before5Days := dayStart - 4*86400 - 60 // 12-19 23:59:00（超出近5天）

	customers := make([]model.Customer, 7)
	for i := range customers {
		customers[i] = model.Customer{
			Id:             primitive.NewObjectID(),
			Name:           fmt.Sprintf("客户-%d", i+1),
			Code:           fmt.Sprintf("C0000%d", i+1),
			Status:         "活动",
			IsDeleted:      i == 6, // 第 7 个为已删除客户
			DefaultTaxMode: financeCode.TaxModeIncluded,
		}
		if _, err = svcCtx.CustomerModel.InsertOne(ctx, customers[i]); err != nil {
			t.Fatalf("insert customer %d: %v", i, err)
		}
	}

	insertOrder := func(cid string, status string, createdAt, departureTime int64) {
		doc := model.OutboundOrder{
			Id:            primitive.NewObjectID(),
			Code:          "O-" + primitive.NewObjectID().Hex(),
			Status:        status,
			Type:          "销售出库",
			CustomerId:    cid,
			DepartureTime: departureTime,
			CreatedAt:     createdAt,
			UpdatedAt:     createdAt,
		}
		if _, err = svcCtx.OutboundOrderModel.InsertOne(ctx, doc); err != nil {
			t.Fatalf("insert outbound order: %v", err)
		}
	}

	// 客户1：3单（极速开单+极速签收补录上月单据，验证按 created_at 统计而非 departure_time）
	insertOrder(customers[0].Id.Hex(), financeCode.OutboundStatusDispatched, now-3600, dayStart)
	insertOrder(customers[0].Id.Hex(), financeCode.OutboundStatusSigned, now-1800, dayStart-30*86400)
	insertOrder(customers[0].Id.Hex(), financeCode.OutboundStatusSigned, within5Days, dayStart-20*86400)

	// 客户2：2单，最近录入在 now-100（与客户3同为2单，但更新）
	insertOrder(customers[1].Id.Hex(), financeCode.OutboundStatusDispatched, now-100, dayStart)
	insertOrder(customers[1].Id.Hex(), financeCode.OutboundStatusDispatched, now-500, dayStart)

	// 客户3：2单，最近录入在 now-200（外加1单超出5天窗口，不应计入）
	insertOrder(customers[2].Id.Hex(), financeCode.OutboundStatusSigned, now-200, dayStart)
	insertOrder(customers[2].Id.Hex(), financeCode.OutboundStatusSigned, now-600, dayStart)
	insertOrder(customers[2].Id.Hex(), financeCode.OutboundStatusSigned, before5Days, dayStart-10*86400)

	// 客户4、5、6：各1单（用于验证默认只返回前5条）
	insertOrder(customers[3].Id.Hex(), financeCode.OutboundStatusDispatched, now-300, dayStart)
	insertOrder(customers[4].Id.Hex(), financeCode.OutboundStatusDispatched, now-400, dayStart)
	insertOrder(customers[5].Id.Hex(), financeCode.OutboundStatusDispatched, now-900, dayStart)

	// 客户7（已删除）：5单，必须被剔除且不影响返回满5条
	for i := 0; i < 5; i++ {
		insertOrder(customers[6].Id.Hex(), financeCode.OutboundStatusDispatched, now-int64(i*10), dayStart)
	}

	logic := NewRecentCustomersLogic(ctx, svcCtx)
	logic.nowFn = func() int64 { return now }

	resp, err := logic.RecentCustomers(&types.OutboundRecentCustomersRequest{})
	if err != nil {
		t.Fatalf("RecentCustomers err: %v", err)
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
		{customers[0].Id.Hex(), 3},
		{customers[1].Id.Hex(), 2},
		{customers[2].Id.Hex(), 2},
		{customers[3].Id.Hex(), 1},
		{customers[4].Id.Hex(), 1},
	}
	for i, w := range wantOrder {
		if resp.Data[i].CustomerId != w.id || resp.Data[i].OrderCount != w.count {
			t.Fatalf("rank %d = (%s, count=%d), want (%s, count=%d)",
				i, resp.Data[i].CustomerId, resp.Data[i].OrderCount, w.id, w.count)
		}
	}
}
