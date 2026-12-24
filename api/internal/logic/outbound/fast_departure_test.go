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
	todayStart := beijingStartOfDayUnix(time.Now().Unix())
	yesterdayStart := todayStart - 86400

	in, rejected := logic.prepareFastDeparture(&types.FastOutboundRequest{
		Code:          "O-FAST-TAX-1",
		Type:          "销售出库",
		CustomerId:    primitive.NewObjectID().Hex(),
		DepartureTime: yesterdayStart,
		ReceiptTime:   todayStart,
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
		DepartureTime: todayStart,
		TaxMode:       "invalid_mode",
		Materials: []types.FastOutboundMaterial{
			{MaterialId: primitive.NewObjectID().Hex(), Price: 10, Quantity: 1},
		},
	})
	if rejected == nil || rejected.Code != 400 {
		t.Fatalf("expected 400 for invalid tax mode, got %+v", rejected)
	}
}

func TestPrepareFastDepartureEnforcesBeijingStartOfDay(t *testing.T) {
	ctx := context.WithValue(context.WithValue(context.Background(), "uid", primitive.NewObjectID().Hex()), "name", "测试员")
	logic := NewFastDepartureLogic(ctx, nil)
	todayStart := beijingStartOfDayUnix(time.Now().Unix())
	yesterdayStart := todayStart - 86400

	baseReq := func() *types.FastOutboundRequest {
		return &types.FastOutboundRequest{
			Code:          "O-FAST-DAY-1",
			Type:          "销售出库",
			CustomerId:    primitive.NewObjectID().Hex(),
			DepartureTime: yesterdayStart,
			ReceiptTime:   todayStart,
			PickingTime:   yesterdayStart,
			Materials: []types.FastOutboundMaterial{
				{MaterialId: primitive.NewObjectID().Hex(), Price: 10, Quantity: 1},
			},
		}
	}

	// 1. 留空时间默认落北京时间当日零时
	defaultReq := baseReq()
	defaultReq.DepartureTime = 0
	defaultReq.ReceiptTime = 0
	defaultReq.PickingTime = 0
	in, rejected := logic.prepareFastDeparture(defaultReq)
	if rejected != nil {
		t.Fatalf("expected default today midnight to pass, got %+v", rejected)
	}
	if !isBeijingStartOfDay(in.DepartureTime) || !isBeijingStartOfDay(in.ReceiptTime) || !isBeijingStartOfDay(in.PickingTime) {
		t.Fatalf("expected all defaulted timestamps to be Beijing midnight: dep=%d rec=%d pick=%d", in.DepartureTime, in.ReceiptTime, in.PickingTime)
	}

	// 2. 任一日期字段传入非零时时间戳必须被 400 拦截
	badCases := []struct {
		name   string
		mutate func(req *types.FastOutboundRequest)
	}{
		{"non_midnight_departure", func(req *types.FastOutboundRequest) { req.DepartureTime = yesterdayStart + 1 }},
		{"utc_midnight_departure", func(req *types.FastOutboundRequest) { req.DepartureTime = yesterdayStart + 8*3600 }},
		{"non_midnight_receipt", func(req *types.FastOutboundRequest) { req.ReceiptTime = yesterdayStart + 3600 }},
		{"non_midnight_picking", func(req *types.FastOutboundRequest) { req.PickingTime = yesterdayStart + 60 }},
		{"non_midnight_packing", func(req *types.FastOutboundRequest) { req.PackingTime = yesterdayStart + 120 }},
		{"non_midnight_weighing", func(req *types.FastOutboundRequest) { req.WeighingTime = yesterdayStart + 180 }},
		{"future_midnight_departure", func(req *types.FastOutboundRequest) { req.DepartureTime = todayStart + 86400; req.ReceiptTime = todayStart + 86400 }},
	}
	for _, tc := range badCases {
		t.Run(tc.name, func(t *testing.T) {
			req := baseReq()
			tc.mutate(req)
			_, rej := logic.prepareFastDeparture(req)
			if rej == nil || rej.Code != 400 {
				t.Fatalf("case %s: expected 400 rejection, got %+v", tc.name, rej)
			}
		})
	}
}
