package permissionx

import "net/http"

// Target makes a destructive-operation preview require the same permission as
// its commit endpoint. Existing roles do not need a second, broader read grant.
func Target(path, method string) (string, string) {
	if path == "/outbound/remove-preview" && method == http.MethodGet {
		return "/outbound", http.MethodDelete
	}
	if path == "/outbound/customer-materials" && method == http.MethodGet {
		return "/material", http.MethodGet
	}
	if path == "/material/price/latest" && method == http.MethodPost {
		return "/material/price", http.MethodGet
	}
	return path, method
}
