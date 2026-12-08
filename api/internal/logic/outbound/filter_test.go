package outbound

import (
	"api/model"
	financeCode "api/pkg/code"
	"context"
	"errors"
	"reflect"
	"testing"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/mongo/options"
)

type distinctCall struct {
	fieldName string
	filter    interface{}
}

type distinctCollectionStub struct {
	called    bool
	fieldName string
	filter    interface{}
	calls     []distinctCall
	values    []interface{}
	responder func(fieldName string, filter interface{}) ([]interface{}, error)
	err       error
}

func (s *distinctCollectionStub) Distinct(
	_ context.Context,
	fieldName string,
	filter interface{},
	_ ...*options.DistinctOptions,
) ([]interface{}, error) {
	s.called = true
	s.fieldName = fieldName
	s.filter = filter
	s.calls = append(s.calls, distinctCall{fieldName: fieldName, filter: filter})
	if s.responder != nil {
		return s.responder(fieldName, filter)
	}
	return s.values, s.err
}

func TestApplyMaterialModelFilterUsesExactModelAndOrderCodes(t *testing.T) {
	collection := &distinctCollectionStub{
		values: []interface{}{"OUT-001", "OUT-002", 3, ""},
	}
	filter := bson.M{
		"code": bson.M{"$regex": "OUT"},
	}

	err := applyMaterialModelFilter(context.Background(), collection, filter, "  RGV4102030035  ")
	if err != nil {
		t.Fatalf("applyMaterialModelFilter() error = %v", err)
	}
	if !collection.called {
		t.Fatal("expected Distinct to be called")
	}
	if collection.fieldName != "order_code" {
		t.Fatalf("Distinct field = %q, want order_code", collection.fieldName)
	}

	wantMaterialFilter := bson.M{"model": "RGV4102030035"}
	if !reflect.DeepEqual(collection.filter, wantMaterialFilter) {
		t.Fatalf("Distinct filter = %#v, want %#v", collection.filter, wantMaterialFilter)
	}

	wantConditions := bson.A{
		bson.M{"code": bson.M{"$in": []string{"OUT-001", "OUT-002"}}},
	}
	if !reflect.DeepEqual(filter["$and"], wantConditions) {
		t.Fatalf("order conditions = %#v, want %#v", filter["$and"], wantConditions)
	}
	if _, ok := filter["code"]; !ok {
		t.Fatal("existing order-code filter should be preserved")
	}
}

func TestApplyMaterialModelFilterIgnoresBlankModel(t *testing.T) {
	collection := &distinctCollectionStub{}
	filter := bson.M{}

	err := applyMaterialModelFilter(context.Background(), collection, filter, "   ")
	if err != nil {
		t.Fatalf("applyMaterialModelFilter() error = %v", err)
	}
	if collection.called {
		t.Fatal("blank model should not query outbound materials")
	}
	if len(filter) != 0 {
		t.Fatalf("blank model changed filter: %#v", filter)
	}
}

func TestApplyMaterialModelFilterReturnsDistinctError(t *testing.T) {
	wantErr := errors.New("distinct failed")
	collection := &distinctCollectionStub{err: wantErr}

	err := applyMaterialModelFilter(context.Background(), collection, bson.M{}, "RGV")
	if !errors.Is(err, wantErr) {
		t.Fatalf("applyMaterialModelFilter() error = %v, want %v", err, wantErr)
	}
}

func TestApplyOutboundMaterialFilterHasUnpricedDefaultsToReceivableTypes(t *testing.T) {
	collection := &distinctCollectionStub{
		values: []interface{}{"O-001", "O-002"},
	}
	filter := bson.M{}

	matched, err := applyOutboundMaterialFilter(
		context.Background(),
		collection,
		filter,
		"",
		financeCode.OutboundPriceFilterHasUnpriced,
		"",
	)
	if err != nil {
		t.Fatalf("applyOutboundMaterialFilter() error = %v", err)
	}
	if !matched {
		t.Fatal("expected matched = true")
	}

	wantMatFilter := bson.M{"price": bson.M{"$lte": 0}}
	if !reflect.DeepEqual(collection.filter, wantMatFilter) {
		t.Fatalf("material filter = %#v, want %#v", collection.filter, wantMatFilter)
	}

	wantAnd := bson.A{
		receivableOrderTypeFilter(),
		bson.M{"code": bson.M{"$in": []string{"O-001", "O-002"}}},
	}
	if !reflect.DeepEqual(filter["$and"], wantAnd) {
		t.Fatalf("filter[$and] = %#v, want %#v", filter["$and"], wantAnd)
	}
}

func TestApplyOutboundMaterialFilterHasUnpricedCombinesModelAtRowLevel(t *testing.T) {
	collection := &distinctCollectionStub{
		values: []interface{}{"O-010"},
	}
	filter := bson.M{"type": "销售出库"}

	matched, err := applyOutboundMaterialFilter(
		context.Background(),
		collection,
		filter,
		" M8*30 ",
		financeCode.OutboundPriceFilterHasUnpriced,
		"销售出库",
	)
	if err != nil {
		t.Fatalf("applyOutboundMaterialFilter() error = %v", err)
	}
	if !matched {
		t.Fatal("expected matched = true")
	}

	wantMatFilter := bson.M{"model": "M8*30", "price": bson.M{"$lte": 0}}
	if !reflect.DeepEqual(collection.filter, wantMatFilter) {
		t.Fatalf("material filter = %#v, want %#v", collection.filter, wantMatFilter)
	}

	// Explicit orderType should not append receivableOrderTypeFilter again.
	wantAnd := bson.A{
		bson.M{"code": bson.M{"$in": []string{"O-010"}}},
	}
	if !reflect.DeepEqual(filter["$and"], wantAnd) {
		t.Fatalf("filter[$and] = %#v, want %#v", filter["$and"], wantAnd)
	}
}

func TestApplyOutboundMaterialFilterShortCircuitsWhenNoUnpricedMatch(t *testing.T) {
	collection := &distinctCollectionStub{values: nil}
	filter := bson.M{}

	matched, err := applyOutboundMaterialFilter(
		context.Background(),
		collection,
		filter,
		"",
		financeCode.OutboundPriceFilterHasUnpriced,
		"",
	)
	if err != nil {
		t.Fatalf("applyOutboundMaterialFilter() error = %v", err)
	}
	if matched {
		t.Fatal("expected matched = false when no order has unpriced materials")
	}
}

func TestApplyOutboundMaterialFilterUnpricedAndPartialPriced(t *testing.T) {
	collection := &distinctCollectionStub{
		responder: func(_ string, filter interface{}) ([]interface{}, error) {
			m := filter.(bson.M)
			if _, hasOrderCode := m["order_code"]; hasOrderCode {
				// O-PARTIAL also has a priced line; O-UNPRICED does not.
				return []interface{}{"O-PARTIAL"}, nil
			}
			return []interface{}{"O-UNPRICED", "O-PARTIAL"}, nil
		},
	}

	unpricedFilter := bson.M{}
	matched, err := applyOutboundMaterialFilter(
		context.Background(),
		collection,
		unpricedFilter,
		"",
		financeCode.OutboundPriceStatusUnpriced,
		"销售出库",
	)
	if err != nil || !matched {
		t.Fatalf("unpriced matched=%v err=%v", matched, err)
	}
	wantUnpriced := bson.A{bson.M{"code": bson.M{"$in": []string{"O-UNPRICED"}}}}
	if !reflect.DeepEqual(unpricedFilter["$and"], wantUnpriced) {
		t.Fatalf("unpriced $and = %#v, want %#v", unpricedFilter["$and"], wantUnpriced)
	}

	partialFilter := bson.M{}
	matched, err = applyOutboundMaterialFilter(
		context.Background(),
		collection,
		partialFilter,
		"",
		financeCode.OutboundPriceStatusPartialPriced,
		"销售出库",
	)
	if err != nil || !matched {
		t.Fatalf("partial matched=%v err=%v", matched, err)
	}
	wantPartial := bson.A{bson.M{"code": bson.M{"$in": []string{"O-PARTIAL"}}}}
	if !reflect.DeepEqual(partialFilter["$and"], wantPartial) {
		t.Fatalf("partial $and = %#v, want %#v", partialFilter["$and"], wantPartial)
	}
}

func TestApplyOutboundMaterialFilterFullyPricedWithAndWithoutModel(t *testing.T) {
	collection := &distinctCollectionStub{
		responder: func(_ string, filter interface{}) ([]interface{}, error) {
			m := filter.(bson.M)
			if _, hasModel := m["model"]; hasModel {
				return []interface{}{"O-FULL", "O-PARTIAL"}, nil
			}
			return []interface{}{"O-UNPRICED", "O-PARTIAL"}, nil
		},
	}

	noModelFilter := bson.M{}
	matched, err := applyOutboundMaterialFilter(
		context.Background(),
		collection,
		noModelFilter,
		"",
		financeCode.OutboundPriceStatusFullyPriced,
		"",
	)
	if err != nil || !matched {
		t.Fatalf("fully_priced without model matched=%v err=%v", matched, err)
	}
	wantNin := bson.A{bson.M{"code": bson.M{"$nin": []string{"O-UNPRICED", "O-PARTIAL"}}}}
	if !reflect.DeepEqual(noModelFilter["$and"], wantNin) {
		t.Fatalf("fully_priced without model $and = %#v, want %#v", noModelFilter["$and"], wantNin)
	}

	withModelFilter := bson.M{}
	matched, err = applyOutboundMaterialFilter(
		context.Background(),
		collection,
		withModelFilter,
		"M10",
		financeCode.OutboundPriceStatusFullyPriced,
		"",
	)
	if err != nil || !matched {
		t.Fatalf("fully_priced with model matched=%v err=%v", matched, err)
	}
	wantIn := bson.A{bson.M{"code": bson.M{"$in": []string{"O-FULL"}}}}
	if !reflect.DeepEqual(withModelFilter["$and"], wantIn) {
		t.Fatalf("fully_priced with model $and = %#v, want %#v", withModelFilter["$and"], wantIn)
	}
}

func TestComputeOutboundPricingForSplitMaterials(t *testing.T) {
	confirmedAmount, confirmedStatus := computeOutboundPricing(model.OutboundOrder{}, []model.OutboundOrderMaterial{
		{MaterialId: "m1", Price: 12.5, Quantity: 2},
	})
	if confirmedStatus != financeCode.OutboundPriceStatusFullyPriced || confirmedAmount.InexactFloat64() != 25 {
		t.Fatalf("confirmed = (%v, %q), want (25, %q)", confirmedAmount, confirmedStatus, financeCode.OutboundPriceStatusFullyPriced)
	}

	restAmount, restStatus := computeOutboundPricing(model.OutboundOrder{}, []model.OutboundOrderMaterial{
		{MaterialId: "m2", Price: 0, Quantity: 5},
	})
	if restStatus != financeCode.OutboundPriceStatusUnpriced || restAmount.InexactFloat64() != 0 {
		t.Fatalf("rest = (%v, %q), want (0, %q)", restAmount, restStatus, financeCode.OutboundPriceStatusUnpriced)
	}
}
