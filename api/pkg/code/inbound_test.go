package code

import "testing"

func TestMaterial2InboundReceiptStatus(t *testing.T) {
	tests := []struct {
		name     string
		statuses map[string]int
		want     string
	}{
		{"empty", map[string]int{}, ""},
		{"all completed", map[string]int{"入库完成": 2}, "入库完成"},
		{"all void", map[string]int{"作废": 2}, "作废"},
		{"completed and void", map[string]int{"入库完成": 1, "作废": 1}, "入库完成"},
		{"completed and unshipped must be partial", map[string]int{"入库完成": 1, "未发货": 1}, "部分入库"},
		{"completed and in-transit must be partial", map[string]int{"入库完成": 1, "在途": 1}, "部分入库"},
		{"partial and unshipped", map[string]int{"部分入库": 1, "未发货": 1}, "部分入库"},
		{"partial and void", map[string]int{"部分入库": 1, "作废": 1}, "部分入库"},
		{"unshipped and void", map[string]int{"未发货": 1, "作废": 1}, "未发货"},
		{"all unshipped", map[string]int{"未发货": 3}, "未发货"},
		{"in-transit only", map[string]int{"在途": 1}, "未发货"},
		{"zero count ignored", map[string]int{"入库完成": 1, "未发货": 0}, "入库完成"},
	}
	for _, tc := range tests {
		if got := Material2InboundReceiptStatus(tc.statuses); got != tc.want {
			t.Fatalf("%s: got %q, want %q", tc.name, got, tc.want)
		}
	}
}
