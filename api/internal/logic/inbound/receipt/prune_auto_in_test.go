package receipt

import (
	"api/model"
	"api/pkg/code"
	"bytes"
	"strings"
	"testing"
	"time"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
)

func TestValidateAutoInArchiveCollectionName(t *testing.T) {
	valid := []string{
		"archive_inbound_receipt_auto_in_20261225",
		"archive_inbound_receipt_auto_in_20261225_r1",
		"archive_inbound_receipt_auto_in_batch-01",
	}
	for _, name := range valid {
		if err := ValidateAutoInArchiveCollectionName(name); err != nil {
			t.Fatalf("expected valid archive name %q, got %v", name, err)
		}
	}

	invalid := []string{
		"",
		"inbound_receipt",
		"inventory",
		"system.indexes",
		"archive_inbound_receipt_auto_in_",
		"archive_inbound_receipt_auto_in_bad.name",
		"archive_inbound_receipt_auto_in_bad$name",
		"archive_inbound_receipt_auto_in_with space",
		"archive_inbound_receipt_auto_in_" + strings.Repeat("a", 33),
	}
	for _, name := range invalid {
		if err := ValidateAutoInArchiveCollectionName(name); err == nil {
			t.Fatalf("expected invalid archive name %q to be rejected", name)
		}
	}
}

func TestDefaultAutoInArchiveCollectionNameUsesBeijingDay(t *testing.T) {
	// 2026-12-25 17:30:00 UTC == 2026-12-26 01:30:00 Asia/Shanghai
	ts := time.Date(2026, 12, 25, 17, 30, 0, 0, time.UTC).Unix()
	got := DefaultAutoInArchiveCollectionName(ts)
	want := "archive_inbound_receipt_auto_in_20261226"
	if got != want {
		t.Fatalf("expected %q, got %q", want, got)
	}
}

func TestValidateAutoInPruneBatchSize(t *testing.T) {
	if got, err := ValidateAutoInPruneBatchSize(0); err != nil || got != DefaultAutoInPruneBatchSize {
		t.Fatalf("expected default %d, got %d err=%v", DefaultAutoInPruneBatchSize, got, err)
	}
	if got, err := ValidateAutoInPruneBatchSize(500); err != nil || got != 500 {
		t.Fatalf("expected 500, got %d err=%v", got, err)
	}
	for _, bad := range []int{-1, -100, MaxAutoInPruneBatchSize + 1} {
		if _, err := ValidateAutoInPruneBatchSize(bad); err == nil {
			t.Fatalf("expected batch size %d to be rejected", bad)
		}
	}
}

func TestInspectAutoInCandidate(t *testing.T) {
	base := func() model.InboundReceipt {
		return model.InboundReceipt{
			Id:            primitive.NewObjectID(),
			Code:          "AUTO_IN_O-20260508-123",
			Type:          "生产入库",
			Status:        "入库完成",
			TotalAmount:   0,
			ReceivingDate: 1778200000,
			Remark:        "极速出库自动补入库，来源出库单:O-20260508-123",
			Materials: []model.InboundMaterial{
				{Id: primitive.NewObjectID().Hex(), Index: 1, Name: "圆钢", Model: "M10", Price: 0, EstimatedQuantity: 10000, ActualQuantity: 10000, Unit: "件", Status: "入库完成"},
			},
		}
	}

	if reasons := inspectAutoInCandidate(base()); len(reasons) != 0 {
		t.Fatalf("expected clean AUTO_IN_ receipt to pass, got %v", reasons)
	}

	// Era 1 (empty remark) should also pass
	era1 := base()
	era1.Remark = ""
	if reasons := inspectAutoInCandidate(era1); len(reasons) != 0 {
		t.Fatalf("expected era1 AUTO_IN_ receipt to pass, got %v", reasons)
	}

	cases := []struct {
		name       string
		mutate     func(*model.InboundReceipt)
		wantSubstr string
	}{
		{"manual production receipt", func(r *model.InboundReceipt) { r.Code = "I-2605-001" }, "code_prefix_mismatch"},
		{"wrong type", func(r *model.InboundReceipt) { r.Type = "采购入库" }, "unexpected_type"},
		{"wrong status", func(r *model.InboundReceipt) { r.Status = "已入库" }, "unexpected_status"},
		{"non-zero total", func(r *model.InboundReceipt) { r.TotalAmount = 12.5 }, "non_zero_total_amount"},
		{"non-zero taxable", func(r *model.InboundReceipt) { r.TaxableAmountMinor = 100 }, "non_zero_taxable_amount_minor"},
		{"non-zero carrier cost", func(r *model.InboundReceipt) { r.CarrierCost = 50 }, "non_zero_carrier_cost"},
		{"non-zero other cost", func(r *model.InboundReceipt) { r.OtherCost = 10 }, "non_zero_other_cost"},
		{"supplier bound", func(r *model.InboundReceipt) { r.SupplierId = primitive.NewObjectID().Hex() }, "non_empty_supplier_id"},
		{"customer bound", func(r *model.InboundReceipt) { r.CustomerId = primitive.NewObjectID().Hex() }, "non_empty_customer_id"},
		{"operating entity bound", func(r *model.InboundReceipt) { r.OperatingEntityId = primitive.NewObjectID().Hex() }, "non_empty_operating_entity_id"},
		{"carrier bound", func(r *model.InboundReceipt) { r.CarrierId = primitive.NewObjectID().Hex() }, "non_empty_carrier_id"},
		{"posted ledger", func(r *model.InboundReceipt) { r.LedgerStatus = code.InboundLedgerStatusPosted }, "posted_ledger_status"},
		{"adjusted ledger", func(r *model.InboundReceipt) { r.LedgerStatus = code.InboundLedgerStatusAdjusted }, "posted_ledger_status"},
		{"finance approved", func(r *model.InboundReceipt) { r.ApprovedAt = 1796000000 }, "has_finance_approval_metadata"},
		{"lock flags present", func(r *model.InboundReceipt) { r.LockFlags = []string{code.LockFlagReconciled} }, "has_lock_flags"},
		{"annex present", func(r *model.InboundReceipt) { r.Annex = []string{"inbound/receipt/2026/12/a.jpg"} }, "has_annex_attachments"},
		{"material price non-zero", func(r *model.InboundReceipt) { r.Materials[0].Price = 1.5 }, "non_zero_material_price"},
		{"material billable non-zero", func(r *model.InboundReceipt) { r.Materials[0].BillableAmountMinor = 150 }, "non_zero_material_price"},
	}

	for _, tc := range cases {
		doc := base()
		tc.mutate(&doc)
		reasons := inspectAutoInCandidate(doc)
		if len(reasons) == 0 {
			t.Fatalf("case %q: expected candidate to be blocked", tc.name)
		}
		joined := strings.Join(reasons, ",")
		if !strings.Contains(joined, tc.wantSubstr) {
			t.Fatalf("case %q: expected reason containing %q, got %v", tc.name, tc.wantSubstr, reasons)
		}
	}
}

func TestAutoInArchiveBsonLosslessRoundTrip(t *testing.T) {
	oid := primitive.NewObjectID()
	origDoc := bson.D{
		{Key: "_id", Value: oid},
		{Key: "code", Value: "AUTO_IN_O-20260508-999"},
		{Key: "type", Value: "生产入库"},
		{Key: "status", Value: "入库完成"},
		{Key: "total_amount", Value: float64(0)},
		{Key: "legacy_extra_field", Value: "preserve-me-losslessly"},
	}
	origBytes, err := bson.Marshal(origDoc)
	if err != nil {
		t.Fatalf("marshal original doc: %v", err)
	}

	var decodedDoc bson.D
	if err = bson.Unmarshal(origBytes, &decodedDoc); err != nil {
		t.Fatalf("unmarshal original doc: %v", err)
	}
	rec := autoInArchiveRecord{
		ID:               oid,
		Code:             "AUTO_IN_O-20260508-999",
		ArchiveBatchID:   "prune-auto-in-20261225-220000",
		ArchivedAt:       1798200000,
		SourceCollection: autoInSourceCollectionName,
		OriginalDoc:      decodedDoc,
	}
	archiveBytes, err := bson.Marshal(rec)
	if err != nil {
		t.Fatalf("marshal archive record: %v", err)
	}

	var env autoInArchiveRawEnvelope
	if err = bson.Unmarshal(archiveBytes, &env); err != nil {
		t.Fatalf("unmarshal archive envelope: %v", err)
	}
	if !bytes.Equal(env.OriginalDoc, origBytes) {
		t.Fatalf("expected lossless raw BSON round-trip, got mismatch")
	}
}

func TestBuildAutoInSafeDeleteFilterStructure(t *testing.T) {
	id1 := primitive.NewObjectID()
	f := buildAutoInSafeDeleteFilter([]primitive.ObjectID{id1})
	if f["type"] != "生产入库" || f["status"] != "入库完成" {
		t.Fatalf("expected strict type/status invariant in delete filter: %+v", f)
	}
	if _, ok := f["lock_flags.0"]; !ok {
		t.Fatalf("expected lock_flags.0 guard in delete filter")
	}
	if _, ok := f["annex.0"]; !ok {
		t.Fatalf("expected annex.0 guard in delete filter")
	}
	if _, ok := f["materials"]; !ok {
		t.Fatalf("expected materials price guard in delete filter")
	}
}
