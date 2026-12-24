package outbound

import (
	"api/internal/types"
	financeCode "api/pkg/code"
	"api/pkg/timex"
	"context"
	"testing"
	"time"

	"go.mongodb.org/mongo-driver/bson/primitive"
)

func TestPrepareFastDepartureSupportsTaxModesAndNoStockFields(t *testing.T) {
	ctx := context.WithValue(context.WithValue(context.Background(), "uid", primitive.NewObjectID().Hex()), "name", "测试员")
	logic := NewFastDepartureLogic(ctx, nil)
	todayStart := timex.StartOfDayUnix(time.Now().Unix())
	todayStr := timex.FormatDate(todayStart)
	yesterdayStr := timex.FormatDate(todayStart - 86400)

	in, rejected := logic.prepareFastDeparture(&types.FastOutboundRequest{
		Code:          "O-FAST-TAX-1",
		Type:          "销售出库",
		CustomerId:    primitive.NewObjectID().Hex(),
		DepartureTime: yesterdayStr,
		ReceiptTime:   todayStr,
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
		DepartureTime: todayStr,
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
	todayStart := timex.StartOfDayUnix(time.Now().Unix())
	todayStr := timex.FormatDate(todayStart)
	yesterdayStr := timex.FormatDate(todayStart - 86400)
	tomorrowStr := timex.FormatDate(todayStart + 86400)

	baseReq := func() *types.FastOutboundRequest {
		return &types.FastOutboundRequest{
			Code:          "O-FAST-DAY-1",
			Type:          "销售出库",
			CustomerId:    primitive.NewObjectID().Hex(),
			DepartureTime: yesterdayStr,
			ReceiptTime:   todayStr,
			PickingTime:   yesterdayStr,
			Materials: []types.FastOutboundMaterial{
				{MaterialId: primitive.NewObjectID().Hex(), Price: 10, Quantity: 1},
			},
		}
	}

	// 1. 留空时间默认落北京时间当日零时
	defaultReq := baseReq()
	defaultReq.DepartureTime = ""
	defaultReq.ReceiptTime = ""
	defaultReq.PickingTime = ""
	in, rejected := logic.prepareFastDeparture(defaultReq)
	if rejected != nil {
		t.Fatalf("expected default today midnight to pass, got %+v", rejected)
	}
	if in.DepartureTime != todayStart || in.ReceiptTime != todayStart || in.PickingTime != todayStart {
		t.Fatalf("expected all defaulted timestamps to be Beijing midnight %d: dep=%d rec=%d pick=%d", todayStart, in.DepartureTime, in.ReceiptTime, in.PickingTime)
	}

	// 2. 任一日期字段传入非法格式或未来日期必须被 400 拦截
	badCases := []struct {
		name   string
		mutate func(req *types.FastOutboundRequest)
	}{
		{"datetime_departure", func(req *types.FastOutboundRequest) { req.DepartureTime = yesterdayStr + " 08:00:00" }},
		{"unix_string_departure", func(req *types.FastOutboundRequest) { req.DepartureTime = "1735000000" }},
		{"invalid_calendar_date", func(req *types.FastOutboundRequest) { req.DepartureTime = "2026-02-30" }},
		{"invalid_receipt", func(req *types.FastOutboundRequest) { req.ReceiptTime = yesterdayStr + " 01:00:00" }},
		{"invalid_picking", func(req *types.FastOutboundRequest) { req.PickingTime = "2026/12/01" }},
		{"invalid_packing", func(req *types.FastOutboundRequest) { req.PackingTime = "not-a-date" }},
		{"invalid_weighing", func(req *types.FastOutboundRequest) { req.WeighingTime = "2026-13-01" }},
		{"future_departure", func(req *types.FastOutboundRequest) { req.DepartureTime = tomorrowStr; req.ReceiptTime = tomorrowStr }},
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
