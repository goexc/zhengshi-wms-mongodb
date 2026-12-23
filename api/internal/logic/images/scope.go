package images

import (
	"api/internal/svc"
	"context"
	"net/http"
)

func scopeAllowed(ctx context.Context, s *svc.ServiceContext, scope string, write bool) bool {
	if scope == "" {
		return true
	}
	if s.Enforcer == nil {
		return false
	}
	uid, _ := ctx.Value("uid").(string)
	if uid == "" {
		return false
	}
	path := "/customer/acceptance"
	switch scope {
	case "invoice":
		path = "/customer/invoice"
	case "supplier_invoice":
		path = "/supplier/invoice"
	}
	methods := []string{http.MethodGet}
	if write {
		methods = []string{http.MethodPost, http.MethodPut}
		if scope == "acceptance_redemption" {
			path += "/redeem"
			methods = []string{http.MethodPost}
		}
	}
	for _, method := range methods {
		if allowed, e := s.EnforceEnabledRoles(ctx, uid, path, method); e == nil && allowed {
			return true
		}
	}
	return false
}
