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
	case "inbound_receipt":
		if write {
			for _, candidate := range []struct {
				p string
				m string
			}{
				{"/inbound/receipt", http.MethodPost},
				{"/inbound/receipt", http.MethodPut},
				{"/inbound/receipt/fast", http.MethodPost},
				{"/inbound/receipt/finance-approve", http.MethodPost},
				{"/inbound/receipt/correct", http.MethodPatch},
			} {
				if allowed, e := s.EnforceEnabledRoles(ctx, uid, candidate.p, candidate.m); e == nil && allowed {
					return true
				}
			}
			return false
		}
		allowed, e := s.EnforceEnabledRoles(ctx, uid, "/inbound/receipt", http.MethodGet)
		return e == nil && allowed
	case "outbound_receipt":
		if write {
			for _, candidate := range []struct {
				p string
				m string
			}{
				{"/outbound/receipt", http.MethodPatch},
				{"/outbound/dispatch", http.MethodPost},
				{"/outbound/finance-approve", http.MethodPost},
				{"/outbound/fast_departure", http.MethodPost},
			} {
				if allowed, e := s.EnforceEnabledRoles(ctx, uid, candidate.p, candidate.m); e == nil && allowed {
					return true
				}
			}
			return false
		}
		allowed, e := s.EnforceEnabledRoles(ctx, uid, "/outbound/page", http.MethodGet)
		return e == nil && allowed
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
