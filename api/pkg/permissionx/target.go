package permissionx

import "net/http"

// Target makes a destructive-operation preview or lookup helper reuse the
// permission of its primary endpoint so existing roles stay minimal.
func Target(path, method string) (string, string) {
	if path == "/outbound/remove-preview" && method == http.MethodGet {
		return "/outbound", http.MethodDelete
	}
	if path == "/outbound/customer-materials" && method == http.MethodGet {
		return "/material", http.MethodGet
	}
	if path == "/outbound/recent-customers" && method == http.MethodGet {
		return "/customer/list", http.MethodGet
	}
	if path == "/material/price/latest" && method == http.MethodPost {
		return "/material/price", http.MethodGet
	}
	if path == "/inbound/receipt/remove-preview" && method == http.MethodGet {
		return "/inbound/receipt", http.MethodDelete
	}
	if path == "/inbound/receipt/partner-materials" && method == http.MethodGet {
		return "/material", http.MethodGet
	}
	if path == "/inbound/receipt/recent-suppliers" && method == http.MethodGet {
		return "/supplier/list", http.MethodGet
	}
	if path == "/inbound/receipt/latest-prices" && method == http.MethodPost {
		return "/inbound/receipt", http.MethodGet
	}
	if path == "/inbound/receipt/price-history" && method == http.MethodGet {
		return "/inbound/receipt", http.MethodGet
	}
	if path == "/customer/default-tax-mode" && method == http.MethodPatch {
		return "/customer", http.MethodPut
	}
	if path == "/supplier/default-tax-mode" && method == http.MethodPatch {
		return "/supplier", http.MethodPut
	}
	return path, method
}
