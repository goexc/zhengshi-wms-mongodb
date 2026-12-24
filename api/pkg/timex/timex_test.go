package timex

import (
	"testing"
	"time"
)

func TestIsValidDate(t *testing.T) {
	valid := []string{"1970-01-01", "2024-02-29", "2026-11-30", "2099-12-31"}
	for _, s := range valid {
		if !IsValidDate(s) {
			t.Fatalf("expected %q to be valid", s)
		}
	}

	invalid := []string{
		"",
		"2026-2-1",
		"2026/11/30",
		"2026-02-29", // 非闰年
		"2026-02-30",
		"2026-11-31",
		"2026-11-30 ",
		" 2026-11-30",
		"2026-11-30T00:00:00Z",
		"1795968000",
		"1969-12-31",
		"2100-01-01",
	}
	for _, s := range invalid {
		if IsValidDate(s) {
			t.Fatalf("expected %q to be invalid", s)
		}
	}
}

func TestParseDateRangeCoversAfternoonReceiptInBeijing(t *testing.T) {
	start, end, err := ParseDateRange("2026-11-01", "2026-11-30", true)
	if err != nil {
		t.Fatalf("unexpected error: %v", err)
	}
	wantStart := time.Date(2026, 11, 1, 0, 0, 0, 0, BeijingZone).Unix()
	wantEnd := time.Date(2026, 11, 30, 23, 59, 59, 0, BeijingZone).Unix()
	if start != wantStart || end != wantEnd {
		t.Fatalf("range = [%d, %d], want [%d, %d]", start, end, wantStart, wantEnd)
	}

	receiptAt13 := time.Date(2026, 11, 30, 13, 0, 0, 0, BeijingZone).Unix()
	if receiptAt13 < start || receiptAt13 > end {
		t.Fatalf("expected 2026-11-30 13:00:00 (%d) to fall inside [%d, %d]", receiptAt13, start, end)
	}

	if _, _, err = ParseDateRange("2026-12-01", "2026-11-30", true); err == nil {
		t.Fatal("expected start > end to return error")
	}
	if _, _, err = ParseDateRange("", "2026-11-30", true); err == nil {
		t.Fatal("expected required empty start to return error")
	}

	optStart, optEnd, err := ParseDateRange("", "", false)
	if err != nil || optStart != 0 || optEnd != 0 {
		t.Fatalf("optional empty range = (%d, %d, %v), want (0, 0, nil)", optStart, optEnd, err)
	}
}
