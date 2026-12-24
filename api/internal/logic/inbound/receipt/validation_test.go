package receipt

import (
	"api/internal/types"
	"api/model"
	"api/pkg/attachmentx"
	"api/pkg/code"
	"testing"
	"time"

	"github.com/shopspring/decimal"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
)

func TestInboundStateFilterHandlesZeroAndPositiveRevision(t *testing.T) {
	oid := primitive.NewObjectID()

	f0 := inboundStateFilter(oid, code.InboundStatusReceived, 0)
	if f0["_id"] != oid || f0["status"] != code.InboundStatusReceived {
		t.Fatalf("unexpected base filter: %+v", f0)
	}
	orClause, ok := f0["$or"].(bson.A)
	if !ok || len(orClause) != 2 {
		t.Fatalf("expected $or clause for zero revision_no, got %+v", f0)
	}

	f3 := inboundStateFilter(oid, code.InboundStatusReceived, 3)
	if f3["revision_no"] != int64(3) {
		t.Fatalf("expected revision_no=3, got %+v", f3)
	}
	if _, hasOr := f3["$or"]; hasOr {
		t.Fatalf("unexpected $or clause for non-zero revision_no: %+v", f3)
	}
}

func TestInboundDecimalAmountPrecision(t *testing.T) {
	total := decimal.Zero
	lines := []struct {
		price float64
		qty   float64
	}{
		{0.1, 3},
		{0.2, 3},
	}
	for _, line := range lines {
		total = total.Add(decimal.NewFromFloat(line.price).Mul(decimal.NewFromFloat(line.qty)))
	}
	got, _ := total.Float64()
	if got != 0.9 {
		t.Fatalf("expected exact 0.9, got %v", got)
	}
}

func TestBuildPricedInboundMaterialsTaxAndSign(t *testing.T) {
	m1 := primitive.NewObjectID()
	m2 := primitive.NewObjectID()
	matMap := map[string]model.Material{
		m1.Hex(): {Id: m1, Name: "圆钢", Model: "Q235-20", Specification: "Φ20", Unit: "吨"},
		m2.Hex(): {Id: m2, Name: "螺母", Model: "M12", Specification: "8.8级", Unit: "件"},
	}

	// 1. 采购入库：行1含税、行2未税
	res, msg := buildPricedInboundMaterials("采购入库", code.TaxModeIncluded, []types.InboundPricedMaterial{
		{MaterialId: m1.Hex(), Quantity: 2, Price: 100.5, TaxMode: code.TaxModeIncluded},
		{MaterialId: m2.Hex(), Quantity: 10, Price: 5, TaxMode: code.TaxModeExcluded},
	}, matMap)
	if msg != "" {
		t.Fatalf("unexpected error msg: %s", msg)
	}
	if res.TotalAmount != 251 {
		t.Fatalf("expected total 251, got %v", res.TotalAmount)
	}
	if res.TaxableAmountMinor != 20100 {
		t.Fatalf("expected taxable minor 20100 (only tax_included line), got %d", res.TaxableAmountMinor)
	}
	if res.UnpricedLineCount != 0 || res.PriceStatus != code.OutboundPriceStatusFullyPriced {
		t.Fatalf("expected fully priced, got unpriced=%d status=%s", res.UnpricedLineCount, res.PriceStatus)
	}
	if res.Materials[0].EstimatedQuantity != 2 || res.Materials[0].ActualQuantity != 2 {
		t.Fatalf("expected unified quantity fields, got %+v", res.Materials[0])
	}

	// 2. 退货入库：总金额和开票池金额为负；含 0 价行标记 partial_priced
	ret, msg := buildPricedInboundMaterials("退货入库", code.TaxModeIncluded, []types.InboundPricedMaterial{
		{MaterialId: m1.Hex(), Quantity: 1, Price: 100, TaxMode: code.TaxModeIncluded},
		{MaterialId: m2.Hex(), Quantity: 5, Price: 0},
	}, matMap)
	if msg != "" {
		t.Fatalf("unexpected return error msg: %s", msg)
	}
	if ret.TotalAmount != -100 || ret.TaxableAmountMinor != -10000 {
		t.Fatalf("expected negative return totals (-100 / -10000), got %v / %d", ret.TotalAmount, ret.TaxableAmountMinor)
	}
	if ret.UnpricedLineCount != 1 || ret.PriceStatus != code.OutboundPriceStatusPartialPriced {
		t.Fatalf("expected partial_priced with 1 unpriced line, got %d / %s", ret.UnpricedLineCount, ret.PriceStatus)
	}

	// 3. 附件 scope 校验
	prefix, err := attachmentx.Prefix("inbound_receipt")
	if err != nil || prefix != "inbound/receipt/" {
		t.Fatalf("unexpected inbound_receipt prefix: %q err=%v", prefix, err)
	}
	if got := attachmentx.Scope("inbound/receipt/2026/12/slip.jpg"); got != "inbound_receipt" {
		t.Fatalf("unexpected scope detection: %q", got)
	}
}

func TestInboundReceiptCodeShortMonthlyRule(t *testing.T) {
	dec25 := time.Date(2026, 12, 25, 0, 0, 0, 0, inboundBeijingZone).Unix()
	if got := inboundReceiptCodePrefixAt(dec25, 0); got != "I-2612-" {
		t.Fatalf("expected prefix I-2612-, got %q", got)
	}

	// receivingDate 为 0 时回退当前时间，且严格按北京时间自然月计算（UTC 2026-12-31 16:00 = CST 2027-01-01 00:00）
	utcCrossYear := time.Date(2026, 12, 31, 16, 0, 0, 0, time.UTC).Unix()
	if got := inboundReceiptCodePrefixAt(0, utcCrossYear); got != "I-2701-" {
		t.Fatalf("expected CST cross-year prefix I-2701-, got %q", got)
	}

	// 同月从 001 起步
	if got := nextInboundReceiptCodeFromExisting("I-2612-", nil); got != "I-2612-001" {
		t.Fatalf("expected I-2612-001 for empty month, got %q", got)
	}

	// 同月顺排递增，忽略历史 I-YYYYMMDD / 时间戳 / 自动补入库 / 他月 / 非纯数字后缀
	existing := []string{
		"I-2612-001",
		"I-2612-009",
		"I-2612-010",
		"I-20261225-099",
		"I-2026-12-25-10-20-30-123",
		"AUTO_IN_O-202612-001",
		"I-2611-888",
		"I-2612-A99",
		"I-2612-+50",
		"I-2612-000",
	}
	if got := nextInboundReceiptCodeFromExisting("I-2612-", existing); got != "I-2612-011" {
		t.Fatalf("expected I-2612-011, got %q", got)
	}

	// 超过 999 自动进 4 位
	if got := nextInboundReceiptCodeFromExisting("I-2612-", []string{"I-2612-999"}); got != "I-2612-1000" {
		t.Fatalf("expected I-2612-1000, got %q", got)
	}
}
