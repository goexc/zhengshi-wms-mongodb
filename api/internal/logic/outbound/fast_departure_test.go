package outbound

import (
	"testing"

	"api/model"

	"github.com/shopspring/decimal"
	"go.mongodb.org/mongo-driver/bson/primitive"
)

func TestFastAllocatableQuantityExcludesLockedAndFrozen(t *testing.T) {
	cases := []struct {
		inv  model.Inventory
		want float64
	}{
		{model.Inventory{AvailableQuantity: 10}, 10},
		{model.Inventory{AvailableQuantity: 10, LockedQuantity: 2}, 8},
		{model.Inventory{AvailableQuantity: 10, LockedQuantity: 2, FrozenQuantity: 3}, 5},
		{model.Inventory{AvailableQuantity: 2, LockedQuantity: 3}, 0},
		{model.Inventory{AvailableQuantity: 0.3, LockedQuantity: 0.1}, 0.2},
	}
	for _, c := range cases {
		got := fastAllocatableQuantity(c.inv)
		if !got.Equal(decimal.NewFromFloat(c.want)) {
			t.Fatalf("allocatable(%+v) = %s, want %v", c.inv, got, c.want)
		}
	}
}

func TestAllocateFastStockNeverTakesLockedStock(t *testing.T) {
	const materialId = "m1"
	lotA := model.Inventory{Id: primitive.NewObjectID(), MaterialId: materialId, AvailableQuantity: 10, LockedQuantity: 8}
	lotB := model.Inventory{Id: primitive.NewObjectID(), MaterialId: "other", AvailableQuantity: 100}
	lotC := model.Inventory{Id: primitive.NewObjectID(), MaterialId: materialId, AvailableQuantity: 5, FrozenQuantity: 1}

	allocations, shortage := allocateFastStock([]model.Inventory{lotA, lotB, lotC}, materialId, decimal.NewFromInt(5))
	if !shortage.IsZero() {
		t.Fatalf("unexpected shortage %s", shortage)
	}
	if len(allocations) != 2 ||
		allocations[0].InventoryId != lotA.Id.Hex() || allocations[0].ShipmentQuantity != 2 ||
		allocations[1].InventoryId != lotC.Id.Hex() || allocations[1].ShipmentQuantity != 3 {
		t.Fatalf("allocations must use only unlocked/unfrozen stock in FIFO order: %+v", allocations)
	}

	// 可分配总量只有 2 + 4 = 6，超出部分必须报告为缺口，而不是占用锁定库存。
	_, shortage = allocateFastStock([]model.Inventory{lotA, lotB, lotC}, materialId, decimal.NewFromInt(7))
	if !shortage.Equal(decimal.NewFromInt(1)) {
		t.Fatalf("shortage = %s, want 1", shortage)
	}
}
