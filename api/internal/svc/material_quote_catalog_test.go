package svc

import "testing"

func TestMaterialQuoteCatalogHasCompleteUniqueEntries(t *testing.T) {
	ids := map[string]bool{}
	for _, menuPerm := range []string{"material", "material:quote"} {
		id := materialQuoteCatalogID("menu:" + menuPerm).Hex()
		if ids[id] {
			t.Fatalf("catalog ID collision for menu %s", menuPerm)
		}
		ids[id] = true
	}

	apis := map[string]bool{}
	for _, entry := range materialQuoteAPIEntries() {
		key := entry.Method + " " + entry.Uri
		if apis[key] {
			t.Fatalf("duplicate API %s", key)
		}
		apis[key] = true
		id := materialQuoteCatalogID("api:" + entry.Method + ":" + entry.Uri).Hex()
		if ids[id] {
			t.Fatalf("catalog ID collision for API %s", key)
		}
		ids[id] = true
	}

	for _, key := range []string{
		"GET /material/info",
		"GET /material/new_delivery",
		"POST /material/new_delivery/quote/export",
		"POST /material/new_delivery/rebuild",
		"GET /material/new_delivery/rebuild/tasks",
		"GET /material/new_delivery/rebuild/latest",
		"GET /material/quote",
		"GET /material/quote/info",
		"POST /material/quote",
		"PUT /material/quote",
		"POST /material/quote/submit",
		"POST /material/quote/export",
		"POST /material/quote/price",
		"PATCH /material/quote/void",
	} {
		if !apis[key] {
			t.Fatalf("missing material quote API entry %s", key)
		}
	}
}

func TestPartnerPlanCatalogHasCompleteUniqueEntries(t *testing.T) {
	ids := map[string]bool{}
	buttons := map[string]bool{}
	for _, btn := range planButtonEntries() {
		if buttons[btn.Perms] {
			t.Fatalf("duplicate plan button %s", btn.Perms)
		}
		buttons[btn.Perms] = true
		id := partnerPlanCatalogID("menu:" + btn.Perms).Hex()
		if ids[id] {
			t.Fatalf("catalog ID collision for button %s", btn.Perms)
		}
		ids[id] = true
	}
	for _, perm := range []string{"plan:list", "plan:add", "plan:edit", "plan:status", "plan:delete"} {
		if !buttons[perm] {
			t.Fatalf("missing plan button %s", perm)
		}
	}

	apis := map[string]bool{}
	for _, entry := range partnerPlanAPIEntries() {
		key := entry.Method + " " + entry.Uri
		if apis[key] {
			t.Fatalf("duplicate API %s", key)
		}
		apis[key] = true
		id := partnerPlanCatalogID("api:" + entry.Method + ":" + entry.Uri).Hex()
		if ids[id] {
			t.Fatalf("catalog ID collision for API %s", key)
		}
		ids[id] = true
	}
	for _, key := range []string{
		"GET /plan",
		"POST /plan",
		"PUT /plan",
		"PATCH /plan/status",
		"DELETE /plan",
		"GET /supplier/transaction",
		"POST /supplier/transaction",
		"GET /carrier/transaction",
		"POST /carrier/transaction",
	} {
		if !apis[key] {
			t.Fatalf("missing partner/plan API entry %s", key)
		}
	}
}
