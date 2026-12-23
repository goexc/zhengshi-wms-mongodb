package ui

import (
	"strings"
	"testing"

	"zhengshi-wms-windowsapp/internal/api"
)

func TestOutboundCreateTypesFocusOnCustomerOutbound(t *testing.T) {
	want := []string{"销售出库", "样品出库", "赠品出库"}
	if len(outboundCreateTypes) != len(want) {
		t.Fatalf("outboundCreateTypes = %v, want %v", outboundCreateTypes, want)
	}
	for _, item := range want {
		if stringIndex(outboundCreateTypes, item) < 0 {
			t.Fatalf("missing outbound type %q", item)
		}
		if !outboundTypeRequiresCustomer(item) {
			t.Fatalf("expected %q to require customer", item)
		}
	}
	for _, retired := range []string{"退货出库", "报废出库", "损耗出库", "生产出库"} {
		if stringIndex(outboundCreateTypes, retired) >= 0 {
			t.Fatalf("retired outbound type %q should not be enabled", retired)
		}
		if outboundTypeRequiresCustomer(retired) {
			t.Fatalf("retired outbound type %q should not require customer", retired)
		}
	}
}

func TestLatestValidMaterialPriceIgnoresInvalidSources(t *testing.T) {
	price, ok := latestValidMaterialPrice([]api.MaterialPrice{
		{Price: 20, Since: 300, SourceValid: false},
		{Price: 10, Since: 100, SourceValid: true},
		{Price: 12, Since: 200, SourceValid: true},
	})
	if !ok || price != 12 {
		t.Fatalf("price=%v ok=%v", price, ok)
	}
}

func TestCanDeleteOutboundAllowsActiveTwoStatesWithID(t *testing.T) {
	for _, status := range []string{"已出库", "已签收"} {
		if !canDeleteOutbound(api.OutboundOrder{ID: "order", Status: status}) {
			t.Fatalf("status %q with id should be deletable (subject to server preview)", status)
		}
	}
	for _, status := range []string{"", "预发货", "待拣货", "待出库"} {
		if canDeleteOutbound(api.OutboundOrder{ID: "order", Status: status}) {
			t.Fatalf("status %q must not be deletable", status)
		}
	}
	if canDeleteOutbound(api.OutboundOrder{Status: "已出库"}) {
		t.Fatal("missing id must not be deletable")
	}
}

func TestOutboundDeliveryDocumentHasQRAndExcludesPrices(t *testing.T) {
	order := api.OutboundOrder{
		Code:         "D-20261223-001",
		Type:         "销售出库",
		Status:       "已出库",
		CustomerName: "正时测试客户",
		TotalAmount:  8888.88,
	}
	materials := []api.OutboundMaterial{
		{
			Index:         1,
			Name:          "内六角螺栓",
			Model:         "M8x30",
			Specification: "304",
			Quantity:      100,
			Unit:          "个",
			Price:         123.456,
		},
	}
	doc := outboundDeliveryDocument(order, materials)
	if doc == nil {
		t.Fatal("expected delivery document")
	}
	if doc.Kind != documentOutboundDelivery || len(doc.QRImageData) == 0 {
		t.Fatalf("expected delivery document with QR data, kind=%q qrLen=%d", doc.Kind, len(doc.QRImageData))
	}
	joined := strings.Join(doc.Lines, "\n")
	if !strings.Contains(joined, "切勿重复补录") || !strings.Contains(joined, "实收(改)") {
		t.Fatalf("missing required delivery slip prompts: %s", joined)
	}
	if strings.Contains(joined, "123.456") || strings.Contains(joined, "8888.88") {
		t.Fatalf("unpriced delivery slip leaked price/amount: %s", joined)
	}
	if listDoc := outboundListDocument(order, materials); len(listDoc.QRImageData) == 0 {
		t.Fatal("expected outboundListDocument to include order QR code")
	}
	if receiptDoc := outboundReceiptDocument(order, materials); len(receiptDoc.QRImageData) == 0 {
		t.Fatal("expected outboundReceiptDocument to include order QR code")
	}
	if labelDoc := orderLabelDocument("出库单", order.Code, order.Type, order.Status); len(labelDoc.QRImageData) == 0 {
		t.Fatal("expected orderLabelDocument to include order QR code")
	}
}
