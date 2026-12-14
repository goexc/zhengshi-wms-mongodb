package receipt

import (
	"testing"

	"github.com/shopspring/decimal"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
)

func TestInboundStateFilterHandlesZeroAndPositiveRevision(t *testing.T) {
	oid := primitive.NewObjectID()

	f0 := inboundStateFilter(oid, "待审核", 0)
	if f0["_id"] != oid || f0["status"] != "待审核" {
		t.Fatalf("unexpected base filter: %+v", f0)
	}
	orClause, ok := f0["$or"].(bson.A)
	if !ok || len(orClause) != 2 {
		t.Fatalf("expected $or clause for zero revision_no, got %+v", f0)
	}

	f3 := inboundStateFilter(oid, "审核通过", 3)
	if f3["revision_no"] != int64(3) {
		t.Fatalf("expected revision_no=3, got %+v", f3)
	}
	if _, hasOr := f3["$or"]; hasOr {
		t.Fatalf("unexpected $or clause for non-zero revision_no: %+v", f3)
	}
}

func TestInboundDecimalAmountPrecision(t *testing.T) {
	// Ensure decimal accumulation matches server-side add/update total calculation without float64 drift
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
