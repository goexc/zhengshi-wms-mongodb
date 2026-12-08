package validatorx

import (
	"testing"

	"api/internal/types"
)

func TestOutboundOrderAddRequestReturnOutboundValidation(t *testing.T) {
	validOID := "665f1b2c3d4e5f60718293a4"
	baseMaterial := []types.OutboundMaterial{
		{
			Index:      1,
			MaterialId: validOID,
			Price:      12.5,
			Quantity:   3,
		},
	}

	// 退货出库：必须提供合法 SupplierId，且不得携带 CustomerId
	validReturn := types.OutboundOrderAddRequest{
		Code:       "O-202612-001",
		Type:       "退货出库",
		SupplierId: validOID,
		Materials:  baseMaterial,
	}
	if err := Validator.Struct(validReturn); err != nil {
		t.Fatalf("expected valid 退货出库 request to pass, got %v", err)
	}

	missingSupplier := types.OutboundOrderAddRequest{
		Code:      "O-202612-002",
		Type:      "退货出库",
		Materials: baseMaterial,
	}
	if err := Validator.Struct(missingSupplier); err == nil {
		t.Fatalf("expected 退货出库 without supplier_id to fail validation")
	}

	returnWithCustomer := types.OutboundOrderAddRequest{
		Code:       "O-202612-003",
		Type:       "退货出库",
		SupplierId: validOID,
		CustomerId: validOID,
		Materials:  baseMaterial,
	}
	if err := Validator.Struct(returnWithCustomer); err == nil {
		t.Fatalf("expected 退货出库 with customer_id to fail validation")
	}

	// 销售出库：可不传 SupplierId，允许携带合法 CustomerId
	validSales := types.OutboundOrderAddRequest{
		Code:       "O-202612-004",
		Type:       "销售出库",
		CustomerId: validOID,
		Materials:  baseMaterial,
	}
	if err := Validator.Struct(validSales); err != nil {
		t.Fatalf("expected valid 销售出库 request to pass, got %v", err)
	}
}
