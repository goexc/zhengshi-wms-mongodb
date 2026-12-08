package finance

import (
	"api/model"
	financeCode "api/pkg/code"
	"testing"
)

func TestComputePartnerBalancesExactDecimal(t *testing.T) {
	rows := []model.PartnerTransaction{
		{Status: financeCode.PartnerTxStatusConfirmed, Direction: financeCode.PartnerDirectionPayableIncrease, Amount: 100.1},
		{Status: financeCode.PartnerTxStatusConfirmed, Direction: financeCode.PartnerDirectionPayableIncrease, Amount: 0.2},
		{Status: financeCode.PartnerTxStatusConfirmed, Direction: financeCode.PartnerDirectionPayableDecrease, Amount: 50.3},
		{Status: financeCode.PartnerTxStatusVoided, Direction: financeCode.PartnerDirectionPayableIncrease, Amount: 999},
	}
	payable, prepaid := ComputePartnerBalances(rows)
	if payable != 50 || prepaid != 0 {
		t.Fatalf("got payable=%v prepaid=%v, want payable=50 prepaid=0", payable, prepaid)
	}

	// Overpayment shifts net balance into prepaid_balance
	rows = append(rows, model.PartnerTransaction{
		Status:    financeCode.PartnerTxStatusConfirmed,
		Direction: financeCode.PartnerDirectionPayableDecrease,
		Amount:    80.25,
	})
	payable, prepaid = ComputePartnerBalances(rows)
	if payable != 0 || prepaid != 30.25 {
		t.Fatalf("got payable=%v prepaid=%v, want payable=0 prepaid=30.25", payable, prepaid)
	}
}

func TestResolvePartnerTransactionDirectionAndHash(t *testing.T) {
	dir, ok := financeCode.ResolvePartnerTransactionDirection(financeCode.PartnerTxTypePurchaseAP, "")
	if !ok || dir != financeCode.PartnerDirectionPayableIncrease {
		t.Fatalf("purchase_ap dir=%q ok=%v", dir, ok)
	}
	dir, ok = financeCode.ResolvePartnerTransactionDirection(financeCode.PartnerTxTypePayment, financeCode.PartnerDirectionPayableIncrease)
	if !ok || dir != financeCode.PartnerDirectionPayableDecrease {
		t.Fatalf("payment must force payable_decrease, got dir=%q ok=%v", dir, ok)
	}
	if _, ok = financeCode.ResolvePartnerTransactionDirection(financeCode.PartnerTxTypeManualAdjustment, ""); ok {
		t.Fatal("manual_adjustment without direction must fail")
	}

	in := PartnerPostInput{
		PartnerId:       "507f1f77bcf86cd799439011",
		TransactionType: financeCode.PartnerTxTypePayment,
		Amount:          120.5,
		Time:            1765152000,
		Remark:          "月结打款",
	}
	h1 := BuildPartnerRequestHash(financeCode.PartnerKindSupplier, in, financeCode.PartnerDirectionPayableDecrease)
	in2 := in
	in2.Amount = 120.50001
	h2 := BuildPartnerRequestHash(financeCode.PartnerKindSupplier, in2, financeCode.PartnerDirectionPayableDecrease)
	if h1 != h2 {
		t.Fatal("expected 4-decimal rounded equal amounts to produce identical request hash")
	}
	in3 := in
	in3.Amount = 121.5
	h3 := BuildPartnerRequestHash(financeCode.PartnerKindSupplier, in3, financeCode.PartnerDirectionPayableDecrease)
	if h1 == h3 {
		t.Fatal("different amounts must produce different request hash")
	}
}
