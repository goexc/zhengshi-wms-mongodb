package svc

import "testing"

func TestInboundCatalogHasCompleteUniqueEntries(t *testing.T) {
	buttons := map[string]bool{}
	ids := map[string]bool{}

	for _, menuPerm := range []string{"inbound", "inbound:receipt", "inbound:report"} {
		id := inboundCatalogID("menu:" + menuPerm).Hex()
		if ids[id] {
			t.Fatalf("catalog ID collision for menu %s", menuPerm)
		}
		ids[id] = true
	}

	for _, btn := range inboundButtonEntries() {
		if buttons[btn.Perms] {
			t.Fatalf("duplicate button perms %s", btn.Perms)
		}
		buttons[btn.Perms] = true
		id := inboundCatalogID("menu:" + btn.Perms).Hex()
		if ids[id] {
			t.Fatalf("catalog ID collision for button %s", btn.Perms)
		}
		ids[id] = true
	}
	for _, perm := range []string{
		"inbound:receipt:list",
		"inbound:receipt:add",
		"inbound:receipt:edit",
		"inbound:receipt:finance_approve",
		"inbound:price:view",
		"inbound:receipt:revise",
		"inbound:receipt:fast",
		"inbound:receipt:record",
		"inbound:receipt:delete",
	} {
		if !buttons[perm] {
			t.Fatalf("missing inbound button perm %s", perm)
		}
	}

	retiredBtns := map[string]bool{}
	for _, perm := range retiredInboundButtonPerms() {
		if buttons[perm] {
			t.Fatalf("retired inbound button %s must not remain in active catalog", perm)
		}
		retiredBtns[perm] = true
	}
	for _, perm := range []string{
		"inbound:receipt:check",
		"inbound:receipt:receive",
		"inbound:receipt:material",
	} {
		if !retiredBtns[perm] {
			t.Fatalf("missing retired inbound button cleanup entry %s", perm)
		}
	}

	apis := map[string]bool{}
	for _, entry := range inboundAPIEntries() {
		key := entry.Method + " " + entry.Uri
		if apis[key] {
			t.Fatalf("duplicate API %s", key)
		}
		apis[key] = true
		id := inboundCatalogID("api:" + entry.Method + ":" + entry.Uri).Hex()
		if ids[id] {
			t.Fatalf("catalog ID collision for API %s", key)
		}
		ids[id] = true
	}
	for _, key := range []string{
		"GET /inbound/receipt",
		"POST /inbound/receipt",
		"PUT /inbound/receipt",
		"POST /inbound/receipt/fast",
		"POST /inbound/receipt/finance-approve",
		"POST /inbound/receipt/finance-reject",
		"PATCH /inbound/receipt/revise",
		"PATCH /inbound/receipt/correct",
		"PATCH /inbound/receipt/lock",
		"DELETE /inbound/receipt",
		"GET /inbound/receipt/receive",
		"GET /inbound/receipt/summary",
	} {
		if !apis[key] {
			t.Fatalf("missing inbound API entry %s", key)
		}
	}

	retiredAPIs := map[string]bool{}
	for _, entry := range retiredInboundAPIEntries() {
		key := entry.Method + " " + entry.Uri
		if apis[key] {
			t.Fatalf("retired API %s must not remain in active inbound catalog", key)
		}
		retiredAPIs[key] = true
	}
	for _, key := range []string{
		"PATCH /inbound/receipt/check",
		"POST /inbound/receipt/receive",
		"PATCH /inbound/receipt/material",
		"GET /inbound/receipt/list",
	} {
		if !retiredAPIs[key] {
			t.Fatalf("missing retired inbound API cleanup entry %s", key)
		}
	}
}
