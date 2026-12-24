package svc

import "testing"

func TestOperatingEntityCatalogDeterministicEntries(t *testing.T) {
	buttons := operatingEntityButtonEntries()
	if len(buttons) != 6 {
		t.Fatalf("expected 6 buttons, got %d", len(buttons))
	}
	apis := operatingEntityAPIEntries()
	if len(apis) != 7 {
		t.Fatalf("expected 7 APIs, got %d", len(apis))
	}
	if operatingEntityCatalogID("menu:acl:operating_entity") != operatingEntityCatalogID("menu:acl:operating_entity") {
		t.Fatalf("catalog id must be deterministic")
	}
	if defaultSeedOperatingEntityID().IsZero() {
		t.Fatalf("seed entity id must not be zero")
	}
}
