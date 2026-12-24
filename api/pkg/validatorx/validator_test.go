package validatorx

import (
	"testing"

	"api/internal/types"
)

func TestOutboundDispatchAndOrdersValidation(t *testing.T) {
	validOID := "665f1b2c3d4e5f60718293a4"
	baseMaterial := []types.OutboundDispatchMaterial{
		{
			MaterialId: validOID,
			Quantity:   3,
		},
	}

	// 合法客户出库（单号可省略由服务端自动生成）
	validDispatch := types.OutboundDispatchRequest{
		Type:       "销售出库",
		CustomerId: validOID,
		Materials:  baseMaterial,
	}
	if err := Validator.Struct(validDispatch); err != nil {
		t.Fatalf("expected valid dispatch request to pass, got %v", err)
	}

	// 已废弃的非客户出库类型应被校验拒绝
	retiredType := types.OutboundDispatchRequest{
		Type:       "退货出库",
		CustomerId: validOID,
		Materials:  baseMaterial,
	}
	if err := Validator.Struct(retiredType); err == nil {
		t.Fatalf("expected retired outbound type 退货出库 to fail validation")
	}

	// 已废弃的中转状态筛选应被校验拒绝
	retiredStatus := types.OutboundOrdersRequest{
		Page:   1,
		Size:   20,
		Status: "待拣货",
	}
	if err := Validator.Struct(retiredStatus); err == nil {
		t.Fatalf("expected retired status 待拣货 to fail validation")
	}

	// 精简两态（已出库 / 已签收）与待核价筛选应通过校验
	validPage := types.OutboundOrdersRequest{
		Page:           1,
		Size:           20,
		Status:         "已出库",
		PendingFinance: 1,
		FinanceStatus:  "pending_review",
	}
	if err := Validator.Struct(validPage); err != nil {
		t.Fatalf("expected valid outbound orders request to pass, got %v", err)
	}
}

func TestDateYMDValidation(t *testing.T) {
	type sample struct {
		Required string `validate:"required,date_ymd" comment:"起始日期"`
		Optional string `validate:"omitempty,date_ymd" comment:"截止日期"`
	}
	if err := Validator.Struct(sample{Required: "2026-11-30"}); err != nil {
		t.Fatalf("expected valid date_ymd to pass, got %v", err)
	}
	if err := Validator.Struct(sample{Required: "2026-11-01", Optional: "2026-11-30"}); err != nil {
		t.Fatalf("expected valid pair to pass, got %v", err)
	}
	for _, bad := range []string{"2026-02-30", "2026/11/30", "1795968000", "2026-11-30 00:00:00"} {
		if err := Validator.Struct(sample{Required: bad}); err == nil {
			t.Fatalf("expected invalid date %q to fail date_ymd validation", bad)
		}
	}
}
