package customer

import (
	"api/internal/types"
	"api/pkg/validatorx"
	"testing"
)

func TestPartnerRequestOptionalManagerAndContact(t *testing.T) {
	t.Run("customer allows empty manager and contact", func(t *testing.T) {
		req := types.CustomerRequest{
			Type:                          "企业",
			Code:                          "CUST0001",
			Name:                          "测试客户",
			LegalRepresentative:           "张三",
			UnifiedSocialCreditIdentifier: "91370000000000001X",
		}
		if err := validatorx.Validator.Struct(req); err != nil {
			t.Fatalf("expected valid customer request without manager/contact, got err: %v", err)
		}
	})

	t.Run("customer validates contact format when provided", func(t *testing.T) {
		req := types.CustomerRequest{
			Type:                          "企业",
			Code:                          "CUST0001",
			Name:                          "测试客户",
			LegalRepresentative:           "张三",
			UnifiedSocialCreditIdentifier: "91370000000000001X",
			Contact:                       "12345",
		}
		if err := validatorx.Validator.Struct(req); err == nil {
			t.Fatal("expected invalid mobile error when contact is non-empty and malformed")
		}

		req.Contact = "13812345678"
		if err := validatorx.Validator.Struct(req); err != nil {
			t.Fatalf("expected valid customer request with valid mobile, got err: %v", err)
		}
	})

	t.Run("supplier allows empty manager and contact", func(t *testing.T) {
		req := types.SupplierRequest{
			Type:                          "企业",
			Level:                         1,
			Code:                          "SUP0001",
			Name:                          "测试供应商",
			LegalRepresentative:           "李四",
			UnifiedSocialCreditIdentifier: "91370000000000002Y",
		}
		if err := validatorx.Validator.Struct(req); err != nil {
			t.Fatalf("expected valid supplier request without manager/contact, got err: %v", err)
		}

		req.Contact = "invalid-phone"
		if err := validatorx.Validator.Struct(req); err == nil {
			t.Fatal("expected invalid mobile error for malformed supplier contact")
		}
	})

	t.Run("carrier allows empty manager and contact", func(t *testing.T) {
		req := types.CarrierRequest{
			Type:                          "企业",
			Code:                          "CAR0001",
			Name:                          "测试承运商",
			LegalRepresentative:           "王五",
			UnifiedSocialCreditIdentifier: "91370000000000003Z",
		}
		if err := validatorx.Validator.Struct(req); err != nil {
			t.Fatalf("expected valid carrier request without manager/contact, got err: %v", err)
		}

		req.Contact = "1234567890"
		if err := validatorx.Validator.Struct(req); err == nil {
			t.Fatal("expected invalid mobile error for malformed carrier contact")
		}
	})
}
