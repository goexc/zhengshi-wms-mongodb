package svc

import "testing"

func TestOutboundCatalogHasCompleteUniqueEntries(t *testing.T) {
	buttons := map[string]bool{}
	ids := map[string]bool{}

	for _, menuPerm := range []string{"home", "outbound", "outbound:order", "outbound:report"} {
		id := outboundCatalogID("menu:" + menuPerm).Hex()
		if ids[id] {
			t.Fatalf("catalog ID collision for menu %s", menuPerm)
		}
		ids[id] = true
	}

	for _, btn := range outboundButtonEntries() {
		if buttons[btn.Perms] {
			t.Fatalf("duplicate button perms %s", btn.Perms)
		}
		buttons[btn.Perms] = true
		id := outboundCatalogID("menu:" + btn.Perms).Hex()
		if ids[id] {
			t.Fatalf("catalog ID collision for button %s", btn.Perms)
		}
		ids[id] = true
	}
	for _, perm := range []string{
		"outbound:order:list",
		"outbound:order:dispatch",
		"outbound:order:receipt",
		"outbound:order:finance_approve",
		"outbound:price:view",
		"outbound:order:revise",
		"outbound:order:fast",
		"outbound:order:delete",
	} {
		if !buttons[perm] {
			t.Fatalf("missing outbound button perm %s", perm)
		}
	}

	apis := map[string]bool{}
	for _, entry := range outboundAPIEntries() {
		key := entry.Method + " " + entry.Uri
		if apis[key] {
			t.Fatalf("duplicate API %s", key)
		}
		apis[key] = true
		id := outboundCatalogID("api:" + entry.Method + ":" + entry.Uri).Hex()
		if ids[id] {
			t.Fatalf("catalog ID collision for API %s", key)
		}
		ids[id] = true
	}
	for _, key := range []string{
		"GET /outbound/page",
		"GET /outbound/page2",
		"GET /outbound/materials",
		"POST /outbound/dispatch",
		"PATCH /outbound/dispatch",
		"PATCH /outbound/receipt",
		"POST /outbound/finance-approve",
		"POST /outbound/finance-reject",
		"PATCH /outbound/revise",
		"PATCH /outbound/correct",
		"PATCH /outbound/lock",
		"POST /outbound/fast_departure",
		"DELETE /outbound",
		"GET /outbound/summary",
	} {
		if !apis[key] {
			t.Fatalf("missing outbound API entry %s", key)
		}
	}

	retired := map[string]bool{}
	for _, entry := range retiredOutboundAPIEntries() {
		key := entry.Method + " " + entry.Uri
		if apis[key] {
			t.Fatalf("retired API %s must not remain in active outbound catalog", key)
		}
		retired[key] = true
	}
	for _, key := range []string{
		"POST /outbound",
		"PATCH /outbound/confirm",
		"PATCH /outbound/pick",
		"PATCH /outbound/pack",
		"PATCH /outbound/weigh",
		"PATCH /outbound/departure",
	} {
		if !retired[key] {
			t.Fatalf("missing retired API cleanup entry %s", key)
		}
	}
}
