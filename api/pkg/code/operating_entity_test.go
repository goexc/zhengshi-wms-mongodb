package code

import "testing"

func TestOperatingEntityNormalizationAndLabels(t *testing.T) {
	if got, ok := NormalizeOperatingEntityStatus("active"); !ok || got != OperatingEntityStatusActive {
		t.Fatalf("expected active, got %q (%v)", got, ok)
	}
	if got, ok := NormalizeOperatingEntityStatus("停用"); !ok || got != OperatingEntityStatusDisabled {
		t.Fatalf("expected disabled, got %q (%v)", got, ok)
	}
	if _, ok := NormalizeOperatingEntityStatus("unknown"); ok {
		t.Fatalf("expected unknown status to fail")
	}
	if OperatingEntityStatusLabel(OperatingEntityStatusActive) != "启用" {
		t.Fatalf("unexpected active label")
	}
	if OperatingEntityStatusLabel(OperatingEntityStatusDisabled) != "停用" {
		t.Fatalf("unexpected disabled label")
	}

	if got, ok := NormalizeTaxpayerType("small_scale"); !ok || got != TaxpayerTypeSmallScale {
		t.Fatalf("expected small_scale, got %q (%v)", got, ok)
	}
	if TaxpayerTypeLabel(TaxpayerTypeGeneral) != "一般纳税人" {
		t.Fatalf("unexpected general taxpayer label")
	}
	if OperatingEntityDisplayName("甲有限公司", "甲公司") != "甲公司" {
		t.Fatalf("expected short name priority")
	}
	if OperatingEntityDisplayName("甲有限公司", "") != "甲有限公司" {
		t.Fatalf("expected fallback full name")
	}
	if ResolveDeliveryPrintTitle("单据主体A有限公司", "主体A", "伙伴主体B", "默认公司") != "单据主体A有限公司" {
		t.Fatalf("expected order full name priority")
	}
	if ResolveDeliveryPrintTitle("", "", "伙伴主体B", "默认公司") != "伙伴主体B" {
		t.Fatalf("expected partner entity fallback")
	}
	if ResolveDeliveryPrintTitle("", "", "", "默认公司") != "默认公司" {
		t.Fatalf("expected system default fallback")
	}
	if OperatingEntityNameFingerprint("  正时 机械有限公司 ") != OperatingEntityNameFingerprint("正时机械有限公司") {
		t.Fatalf("expected whitespace-insensitive fingerprint")
	}
}
