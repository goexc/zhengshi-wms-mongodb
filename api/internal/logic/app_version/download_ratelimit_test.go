package app_version

import (
	"net/http"
	"net/http/httptest"
	"testing"
	"time"
)

func TestIPDownloadLimiterConcurrentAndRateWindow(t *testing.T) {
	now := time.Unix(1700000000, 0)
	limiter := newIPDownloadLimiter(2, 3, time.Minute)
	limiter.nowFunc = func() time.Time { return now }

	rel1, ok1 := limiter.acquire("10.0.0.1")
	rel2, ok2 := limiter.acquire("10.0.0.1")
	if !ok1 || !ok2 {
		t.Fatal("expected first two concurrent downloads from same IP to succeed")
	}
	// 3rd concurrent request from same IP rejected
	if _, ok3 := limiter.acquire("10.0.0.1"); ok3 {
		t.Fatal("expected 3rd concurrent download from same IP to be rejected")
	}
	// Another IP stays unaffected
	relOther, okOther := limiter.acquire("10.0.0.2")
	if !okOther {
		t.Fatal("expected distinct IP not to be blocked")
	}
	relOther()

	// Release one slot -> 3rd hit within window succeeds
	rel1()
	rel3, ok3 := limiter.acquire("10.0.0.1")
	if !ok3 {
		t.Fatal("expected 3rd window hit after slot release to succeed")
	}
	rel2()
	rel3()

	// 4th hit within the same minute exceeds maxPerWindow=3
	if _, ok4 := limiter.acquire("10.0.0.1"); ok4 {
		t.Fatal("expected 4th download within 1 minute to be rate limited")
	}

	// Advancing past window resets quota
	now = now.Add(61 * time.Second)
	relAfter, okAfter := limiter.acquire("10.0.0.1")
	if !okAfter {
		t.Fatal("expected download to succeed after rate window resets")
	}
	relAfter()
}

func TestExtractClientIPPrefersRealIPAndFirstForwarded(t *testing.T) {
	req := httptest.NewRequest(http.MethodGet, DownloadRoutePath, nil)
	req.RemoteAddr = "127.0.0.1:54321"
	if got := extractClientIP(req); got != "127.0.0.1" {
		t.Fatalf("expected RemoteAddr host 127.0.0.1, got %q", got)
	}

	req.Header.Set("X-Forwarded-For", "203.0.113.5, 10.0.0.1")
	if got := extractClientIP(req); got != "203.0.113.5" {
		t.Fatalf("expected first X-Forwarded-For IP, got %q", got)
	}

	req.Header.Set("X-Real-IP", "198.51.100.7")
	if got := extractClientIP(req); got != "198.51.100.7" {
		t.Fatalf("expected X-Real-IP to take priority, got %q", got)
	}
}
