package svc

import "testing"

func TestAppVersionCatalogHasUniqueEntries(t *testing.T) {
	buttons := map[string]bool{}
	ids := map[string]bool{}
	for _, btn := range appVersionButtonEntries() {
		if buttons[btn.Perms] {
			t.Fatalf("duplicate button perms %s", btn.Perms)
		}
		buttons[btn.Perms] = true
		id := appVersionCatalogID("menu:" + btn.Perms).Hex()
		if ids[id] {
			t.Fatalf("catalog ID collision for button %s", btn.Perms)
		}
		ids[id] = true
	}
	for _, perm := range []string{
		"acl:app_version:list",
		"acl:app_version:add",
		"acl:app_version:edit",
		"acl:app_version:status",
		"acl:app_version:delete",
	} {
		if !buttons[perm] {
			t.Fatalf("missing button perm %s", perm)
		}
	}

	apis := map[string]bool{}
	for _, entry := range appVersionAPIEntries() {
		key := entry.Method + " " + entry.Uri
		if apis[key] {
			t.Fatalf("duplicate API %s", key)
		}
		apis[key] = true
		id := appVersionCatalogID("api:" + entry.Method + ":" + entry.Uri).Hex()
		if ids[id] {
			t.Fatalf("catalog ID collision for API %s", key)
		}
		ids[id] = true
	}
	for _, key := range []string{
		"GET /app/version",
		"POST /app/version",
		"PUT /app/version",
		"PATCH /app/version/status",
		"DELETE /app/version",
		"POST /app/version/upload",
	} {
		if !apis[key] {
			t.Fatalf("missing API entry %s", key)
		}
	}
}
