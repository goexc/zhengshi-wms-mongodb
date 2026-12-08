package outbound

import (
	"encoding/json"
	"math"
	"strings"
	"testing"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
)

func TestInventoryAllocatableFilterIncludesPrecisionEpsilon(t *testing.T) {
	invID := primitive.NewObjectID()
	filter := inventoryAllocatableFilter(invID, "m1", 0.2)
	raw, err := json.Marshal(filter)
	if err != nil {
		t.Fatalf("marshal filter: %v", err)
	}
	text := string(raw)
	if !strings.Contains(text, `"$expr"`) || !strings.Contains(text, `1e-9`) {
		t.Fatalf("expected $expr with epsilon 1e-9 in filter, got %s", text)
	}
}

func TestInventoryPickFilterToleratesBinaryFloatResidue(t *testing.T) {
	invID := primitive.NewObjectID()
	// 0.3 - 0.1 in IEEE-754 is 0.19999999999999998; threshold must accept it.
	left := 0.3 - 0.1
	filter := inventoryPickFilter(invID, "m1", 0.2)
	lockedCond := filter["locked_quantity"].(bson.M)
	threshold := lockedCond["$gte"].(float64)
	if left < threshold {
		t.Fatalf("expected IEEE-754 0.3-0.1 (%g) >= threshold (%g)", left, threshold)
	}
	// Genuine shortage (e.g. 0.199) must still be rejected.
	if 0.199 >= threshold {
		t.Fatalf("genuine shortage 0.199 must remain below threshold (%g)", threshold)
	}
}

func TestInventoryPrecisionUpdatePipelinesRoundAndClampNonNegative(t *testing.T) {
	lockPipe := inventoryLockUpdate(0.1)
	rawLock, _ := json.Marshal(lockPipe)
	if !strings.Contains(string(rawLock), `"$round"`) {
		t.Fatalf("lock update must round locked_quantity, got %s", string(rawLock))
	}

	pickPipe := inventoryPickUpdate(0.2)
	rawPick, _ := json.Marshal(pickPipe)
	if !strings.Contains(string(rawPick), `"$max"`) || !strings.Contains(string(rawPick), `"$round"`) {
		t.Fatalf("pick update must round and clamp non-negative, got %s", string(rawPick))
	}

	removePipe := inventoryRemoveUpdate(0.3, 0.3)
	rawRemove, _ := json.Marshal(removePipe)
	if !strings.Contains(string(rawRemove), `"locked_quantity"`) || !strings.Contains(string(rawRemove), `"available_quantity"`) {
		t.Fatalf("remove update must include both locked and available updates, got %s", string(rawRemove))
	}

	if got := inventoryReleaseMinThreshold(1e-12); got != 0 || math.IsNaN(got) {
		t.Fatalf("expected non-negative threshold for tiny release, got %v", got)
	}
}
