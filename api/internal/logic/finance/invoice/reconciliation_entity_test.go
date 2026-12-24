package invoice

import "testing"

func TestDocMatchesOperatingEntity(t *testing.T) {
	if !docMatchesOperatingEntity("entA", "entB", "") {
		t.Fatal("empty filter should match all docs")
	}
	if !docMatchesOperatingEntity("entA", "entB", "entA") {
		t.Fatal("explicit doc entity should match filter regardless of partner default")
	}
	if docMatchesOperatingEntity("entB", "entA", "entA") {
		t.Fatal("explicit doc entity mismatching filter should not match even when partner default matches")
	}
	if !docMatchesOperatingEntity("", "entA", "entA") {
		t.Fatal("legacy doc with empty entity should fall back to partner default entity")
	}
	if docMatchesOperatingEntity("", "entB", "entA") {
		t.Fatal("legacy doc with different partner default entity should not match")
	}
}
