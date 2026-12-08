package jwtx

import (
	"strings"
	"testing"
	"time"
)

func TestExtractTokenAcceptsRawAndBearerHeaders(t *testing.T) {
	cases := map[string]string{
		"abc.def.ghi":          "abc.def.ghi",
		"Bearer abc.def.ghi":   "abc.def.ghi",
		"bearer  abc.def.ghi ": "abc.def.ghi",
		"  abc.def.ghi  ":      "abc.def.ghi",
		"":                     "",
	}
	for header, expected := range cases {
		if got := ExtractToken(header); got != expected {
			t.Fatalf("ExtractToken(%q) = %q, want %q", header, got, expected)
		}
	}
}

func TestRevokedTokenKeyIsStableAndDoesNotContainToken(t *testing.T) {
	token, err := GetToken("secret", "uid", "name", "web", time.Now().Unix(), 60)
	if err != nil {
		t.Fatal(err)
	}
	key := RevokedTokenKey(token)
	if key != RevokedTokenKey(token) {
		t.Fatal("revoked key must be deterministic")
	}
	if strings.Contains(key, token) {
		t.Fatal("revoked key must not contain the raw token")
	}
	other, _ := GetToken("secret", "uid", "name", "windows", time.Now().Unix(), 60)
	if key == RevokedTokenKey(other) {
		t.Fatal("different tokens must have different revoked keys")
	}
}

func TestExpiresAtReadsExpClaim(t *testing.T) {
	iat := time.Now().Unix()
	token, err := GetToken("secret", "uid", "name", "web", iat, 3600)
	if err != nil {
		t.Fatal(err)
	}
	exp, err := ExpiresAt(token)
	if err != nil {
		t.Fatal(err)
	}
	if exp != iat+3600 {
		t.Fatalf("exp = %d, want %d", exp, iat+3600)
	}
	if _, err = ExpiresAt("not-a-token"); err == nil {
		t.Fatal("malformed token must return an error")
	}
}

func TestTokenVersionDefaultsToZeroAndReadsClaim(t *testing.T) {
	iat := time.Now().Unix()
	legacyToken, err := GetToken("secret", "uid", "name", "web", iat, 3600)
	if err != nil {
		t.Fatal(err)
	}
	if tv := TokenVersion(legacyToken); tv != 0 {
		t.Fatalf("legacy token version = %d, want 0", tv)
	}
	versionedToken, err := GetTokenWithVersion("secret", "uid", "name", "web", iat, 3600, 3)
	if err != nil {
		t.Fatal(err)
	}
	if tv := TokenVersion(versionedToken); tv != 3 {
		t.Fatalf("versioned token version = %d, want 3", tv)
	}
}
