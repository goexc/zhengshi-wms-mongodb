package code

import "testing"

func TestBillableLineAmountMinor(t *testing.T) {
	if got := BillableLineAmountMinor(TaxModeIncluded, 3, 12.34); got != 3702 {
		t.Fatalf("included = %d, want 3702", got)
	}
	if got := BillableLineAmountMinor("", 2, 10.5); got != 2100 {
		t.Fatalf("empty default = %d, want 2100", got)
	}
	if got := BillableLineAmountMinor(TaxModeExcluded, 10, 99.99); got != 0 {
		t.Fatalf("excluded = %d, want 0", got)
	}
}

func TestNormalizeRelatedCodesAndLockFlags(t *testing.T) {
	codes := NormalizeRelatedCodes([]string{" O-1 ", "", "O-2", "O-1"})
	if len(codes) != 2 || codes[0] != "O-1" || codes[1] != "O-2" {
		t.Fatalf("unexpected codes: %+v", codes)
	}
	flags, err := NormalizeLockFlags([]string{LockFlagReconciled, LockFlagPaid, LockFlagReconciled})
	if err != nil || len(flags) != 2 {
		t.Fatalf("unexpected flags: %+v, err=%v", flags, err)
	}
	if _, err := NormalizeLockFlags([]string{"bogus"}); err == nil {
		t.Fatal("expected error for invalid lock flag")
	}
}

func TestBeijingDayAndAutoInbound(t *testing.T) {
	// 2026-11-30 23:30:00 CST = 2026-11-30T15:30:00Z = 1796052600
	// 2026-12-01 00:30:00 CST = 2026-11-30T16:30:00Z = 1796056200
	const nov30 = int64(1796052600)
	const dec01 = int64(1796056200)
	if !IsOnOrBeforeBeijingDay(nov30, nov30) {
		t.Fatal("same day should be on or before cutoff")
	}
	if IsOnOrBeforeBeijingDay(dec01, nov30) {
		t.Fatal("next Beijing day must not be on or before cutoff")
	}
	if !IsAutoInboundCode("AUTO_IN_O-123") || IsAutoInboundCode("IN-123") {
		t.Fatal("unexpected auto inbound detection")
	}
}
