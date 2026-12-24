package svc

import (
	"api/model"
	"testing"
)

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

	retiredBtns := map[string]bool{}
	for _, perm := range retiredOutboundButtonPerms() {
		if buttons[perm] {
			t.Fatalf("retired outbound button %s must not remain in active outbound catalog", perm)
		}
		retiredBtns[perm] = true
	}
	for _, perm := range []string{
		"outbound:order:confirm",
		"outbound:order:pick",
		"outbound:order:pack",
		"outbound:order:weigh",
		"outbound:order:departure",
	} {
		if !retiredBtns[perm] {
			t.Fatalf("missing retired outbound button cleanup entry %s", perm)
		}
	}
}

func TestOutboundCatalogRetiresDuplicateReceipt2AndCanonicalizesComponent(t *testing.T) {
	retiredPaths := map[string]bool{}
	for _, p := range retiredOutboundMenuPaths() {
		retiredPaths[p] = true
	}
	for _, p := range []string{"/outbound/fast", "/outbound/order", "/outbound/receipt2", "/outbound/receipt_2", "/outbound/receipt-2", "/outbound/order2"} {
		if !retiredPaths[p] {
			t.Fatalf("expected retired outbound menu path %q", p)
		}
	}
	if retiredPaths["/outbound/receipt"] || retiredPaths["/outbound/report"] {
		t.Fatal("canonical /outbound/receipt and /outbound/report must never be in retired paths")
	}

	if needsCanonicalOutboundReceiptComponent("/outbound/receipt/index") {
		t.Fatal("canonical /outbound/receipt/index must not require migration")
	}
	for _, legacy := range []string{
		"",
		"/outbound/receipt/index2",
		"/outbound/receipt/index2.vue",
		"outbound/receipt/index2",
		"/outbound/receipt/index.vue",
		"outbound/receipt/index",
	} {
		if !needsCanonicalOutboundReceiptComponent(legacy) {
			t.Fatalf("expected legacy component %q to migrate to /outbound/receipt/index", legacy)
		}
	}

	for _, dup := range []model.Menu{
		{Path: "/outbound/receipt2"},
		{Path: "/outbound/receipt_2"},
		{Path: "/outbound/receipt-2"},
		{Title: "出库单2", Path: "/outbound/custom"},
		{Name: "Outbound_receipt2", Path: "/outbound/custom"},
		{Path: "/outbound/custom", Component: "/outbound/receipt/index2"},
		{Path: "/outbound/custom", Component: "/outbound/receipt/index"},
	} {
		if !isDuplicateOutboundReceiptMenu(dup) {
			t.Fatalf("expected menu %+v to match duplicate outbound receipt rule", dup)
		}
	}
	if isDuplicateOutboundReceiptMenu(model.Menu{Path: "/outbound/report", Title: "出库报表", Component: "/outbound/report/index"}) {
		t.Fatal("outbound report must not match duplicate outbound receipt rule")
	}

	for _, retiredPerm := range []string{
		"outbound:order:confirm",
		"outbound:receipt2",
		"outbound:receipt2:list",
		"outbound:receipt2:delete",
		"outbound:receipt_2:list",
		"outbound:order2:list",
		"outbound:order2:dispatch",
	} {
		if !isRetiredOutboundButtonPerm(retiredPerm) {
			t.Fatalf("expected perm %q to be retired", retiredPerm)
		}
	}
	for _, btn := range outboundButtonEntries() {
		if isRetiredOutboundButtonPerm(btn.Perms) {
			t.Fatalf("active outbound button %q must not match retired rule", btn.Perms)
		}
	}
}
