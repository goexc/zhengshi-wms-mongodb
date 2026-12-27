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

func TestPartnerFourStateAndDocumentTaxResolution(t *testing.T) {
	if got := EffectivePartnerDefaultTaxMode(""); got != TaxModeUnset {
		t.Fatalf("empty partner default = %q, want %q", got, TaxModeUnset)
	}
	if got := EffectivePartnerDefaultTaxMode(TaxModeMixed); got != TaxModeMixed {
		t.Fatalf("mixed partner default = %q, want %q", got, TaxModeMixed)
	}
	if !PartnerRequiresExplicitTaxConfirm(TaxModeUnset) || !PartnerRequiresExplicitTaxConfirm(TaxModeMixed) {
		t.Fatal("unset and mixed must require explicit tax confirmation")
	}
	if PartnerRequiresExplicitTaxConfirm(TaxModeIncluded) || PartnerRequiresExplicitTaxConfirm(TaxModeExcluded) {
		t.Fatal("included and excluded should not require explicit tax confirmation")
	}

	// 仓库草稿单：未设置/混合留空，不提前猜含税
	if got := ResolveDraftDocumentTaxMode(TaxModeUnset); got != "" {
		t.Fatalf("draft for unset = %q, want empty", got)
	}
	if got := ResolveDraftDocumentTaxMode(TaxModeMixed); got != "" {
		t.Fatalf("draft for mixed = %q, want empty", got)
	}
	if got := ResolveDraftDocumentTaxMode(TaxModeExcluded); got != TaxModeExcluded {
		t.Fatalf("draft for excluded = %q, want %q", got, TaxModeExcluded)
	}

	// 财务入账单：伙伴为 unset / mixed 且未传 tax_mode 时必须阻断
	if _, msg := ResolvePricedDocumentTaxMode("", TaxModeUnset, true); msg == "" {
		t.Fatal("expected error when partner is unset and req tax_mode is empty")
	}
	if _, msg := ResolvePricedDocumentTaxMode("", TaxModeMixed, true); msg == "" {
		t.Fatal("expected error when partner is mixed and req tax_mode is empty")
	}
	// 非二态枚举不可写入单据
	if _, msg := ResolvePricedDocumentTaxMode(TaxModeMixed, TaxModeIncluded, true); msg == "" {
		t.Fatal("expected error when req tax_mode is tax_mixed")
	}
	// 赠品出库（requiresTaxConfirm=false）不阻断
	if got, msg := ResolvePricedDocumentTaxMode("", TaxModeUnset, false); msg != "" || got != TaxModeIncluded {
		t.Fatalf("gift outbound fallback = (%q, %q), want (%q, empty)", got, msg, TaxModeIncluded)
	}
	// 显式传二态时放行
	if got, msg := ResolvePricedDocumentTaxMode(TaxModeExcluded, TaxModeUnset, true); msg != "" || got != TaxModeExcluded {
		t.Fatalf("explicit excluded = (%q, %q), want (%q, empty)", got, msg, TaxModeExcluded)
	}
	// 修正换到未设置/混合伙伴且未显式传 tax_mode 时阻断；未换伙伴沿用原单据
	if _, msg := ResolveCorrectDocumentTaxMode("", TaxModeIncluded, TaxModeUnset, true, true); msg == "" {
		t.Fatal("expected error when correcting to unset partner without explicit tax_mode")
	}
	if got, msg := ResolveCorrectDocumentTaxMode("", TaxModeExcluded, TaxModeUnset, false, true); msg != "" || got != TaxModeExcluded {
		t.Fatalf("correct keeping partner = (%q, %q), want (%q, empty)", got, msg, TaxModeExcluded)
	}
}
