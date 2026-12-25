package main

import (
	"api/internal/svc"
	"context"
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"testing"
	"time"
)

func TestHealthzHandlerReturnsAliveJSON(t *testing.T) {
	req := httptest.NewRequest(http.MethodGet, "/healthz", nil)
	rec := httptest.NewRecorder()

	healthzHandler()(rec, req)

	if rec.Code != http.StatusOK {
		t.Fatalf("expected HTTP 200, got %d", rec.Code)
	}
	var body struct {
		Code int               `json:"code"`
		Msg  string            `json:"msg"`
		Data map[string]string `json:"data"`
	}
	if err := json.Unmarshal(rec.Body.Bytes(), &body); err != nil {
		t.Fatalf("invalid JSON response: %v", err)
	}
	if body.Code != http.StatusOK || body.Data["status"] != "alive" {
		t.Fatalf("unexpected healthz payload: %+v", body)
	}
}

func TestReadyzHandlerReportsReadyAndDegraded503(t *testing.T) {
	okProbe := func(context.Context, *svc.ServiceContext) (bool, map[string]string) {
		return true, map[string]string{"mongodb": "ok", "redis": "ok"}
	}
	req := httptest.NewRequest(http.MethodGet, "/readyz", nil)
	rec := httptest.NewRecorder()
	readyzHandler(nil, okProbe)(rec, req)
	if rec.Code != http.StatusOK {
		t.Fatalf("expected HTTP 200 when ready, got %d", rec.Code)
	}

	failProbe := func(context.Context, *svc.ServiceContext) (bool, map[string]string) {
		return false, map[string]string{"mongodb": "down", "redis": "ok"}
	}
	rec2 := httptest.NewRecorder()
	readyzHandler(nil, failProbe)(rec2, req)
	if rec2.Code != http.StatusServiceUnavailable {
		t.Fatalf("expected HTTP 503 when not ready, got %d", rec2.Code)
	}
}

func TestRequestTraceMiddlewareGeneratesAndPropagatesRequestID(t *testing.T) {
	mw := requestTraceMiddleware(time.Second)

	// 1. Auto-generates X-Request-Id when absent
	h := mw(func(w http.ResponseWriter, r *http.Request) {
		w.WriteHeader(http.StatusOK)
	})
	rec := httptest.NewRecorder()
	h(rec, httptest.NewRequest(http.MethodGet, "/healthz", nil))
	generated := rec.Header().Get(requestIDHeader)
	if len(generated) != 32 {
		t.Fatalf("expected 32-char hex request id, got %q", generated)
	}

	// 2. Preserves valid caller X-Request-Id
	rec2 := httptest.NewRecorder()
	req2 := httptest.NewRequest(http.MethodGet, "/healthz", nil)
	req2.Header.Set(requestIDHeader, "trace-abc_123.9")
	h(rec2, req2)
	if got := rec2.Header().Get(requestIDHeader); got != "trace-abc_123.9" {
		t.Fatalf("expected preserved request id, got %q", got)
	}

	// 3. Rejects header injection / invalid characters and replaces it
	rec3 := httptest.NewRecorder()
	req3 := httptest.NewRequest(http.MethodGet, "/healthz", nil)
	req3.Header.Set(requestIDHeader, "bad id\r\nX-Evil: 1")
	h(rec3, req3)
	if got := rec3.Header().Get(requestIDHeader); got == "" || got == "bad id\r\nX-Evil: 1" {
		t.Fatalf("expected unsafe request id to be replaced, got %q", got)
	}
}

func TestAuthMiddlewareWhitelistAndSelfServiceRules(t *testing.T) {
	if !isPublicAuthWhitelist(http.MethodGet, "/healthz") || !isPublicAuthWhitelist(http.MethodGet, "/readyz") {
		t.Fatal("expected GET /healthz and /readyz to be publicly whitelisted")
	}
	if !isPublicAuthWhitelist(http.MethodGet, "/app/version/check") {
		t.Fatal("expected GET /app/version/check to be publicly whitelisted")
	}
	if isPublicAuthWhitelist(http.MethodPost, "/app/version/check") {
		t.Fatal("expected POST /app/version/check not to be whitelisted")
	}
	if !isSelfServiceAuthenticatedRoute(http.MethodPost, "/auth/logout") ||
		!isSelfServiceAuthenticatedRoute(http.MethodGet, "/account/profile") ||
		!isSelfServiceAuthenticatedRoute(http.MethodPatch, "/account/password") ||
		!isSelfServiceAuthenticatedRoute(http.MethodPost, "/account/password") {
		t.Fatal("expected logout, profile query and change-password routes to be self-service allowed")
	}
	if isSelfServiceAuthenticatedRoute(http.MethodPut, "/account/profile") {
		t.Fatal("unexpected self-service allowance for PUT /account/profile")
	}
	if isSelfServiceAuthenticatedRoute(http.MethodDelete, "/account/password") {
		t.Fatal("unexpected self-service allowance for DELETE /account/password")
	}

	called := false
	next := func(w http.ResponseWriter, r *http.Request) {
		called = true
		w.WriteHeader(http.StatusOK)
	}
	mw := authMiddleware(&svc.ServiceContext{})(next)

	// Whitelisted path passes without UID
	rec := httptest.NewRecorder()
	mw(rec, httptest.NewRequest(http.MethodGet, "/healthz", nil))
	if !called || rec.Code != http.StatusOK {
		t.Fatalf("expected whitelisted /healthz to reach handler, called=%v status=%d", called, rec.Code)
	}

	// Protected path without UID returns business 401 JSON
	called = false
	rec2 := httptest.NewRecorder()
	mw(rec2, httptest.NewRequest(http.MethodGet, "/outbound/page", nil))
	if called {
		t.Fatal("expected protected route without uid to be blocked")
	}
	var body struct {
		Code int    `json:"code"`
		Msg  string `json:"msg"`
	}
	if err := json.Unmarshal(rec2.Body.Bytes(), &body); err != nil {
		t.Fatalf("expected JSON 401 response, got %q (%v)", rec2.Body.String(), err)
	}
	if body.Code != http.StatusUnauthorized {
		t.Fatalf("expected code 401, got %+v", body)
	}
}

func TestValidateStartupMaintenanceFlags(t *testing.T) {
	// 默认服务启动模式合法
	if err := validateStartupMaintenanceFlags(startupMaintenanceFlags{PruneAutoInBatchSize: 200}); err != nil {
		t.Fatalf("default flags should be valid: %v", err)
	}
	// dry-run 修剪合法
	if err := validateStartupMaintenanceFlags(startupMaintenanceFlags{
		PruneAutoIn:          true,
		PruneAutoInBatchSize: 200,
	}); err != nil {
		t.Fatalf("prune dry-run should be valid: %v", err)
	}
	// apply + 自定义合法归档集合名合法
	if err := validateStartupMaintenanceFlags(startupMaintenanceFlags{
		PruneAutoIn:          true,
		PruneAutoInApply:     true,
		PruneAutoInArchive:   "archive_inbound_receipt_auto_in_20261225",
		PruneAutoInBatchSize: 500,
	}); err != nil {
		t.Fatalf("prune apply with valid archive should be valid: %v", err)
	}
	// rollback dry-run 与 apply 合法
	if err := validateStartupMaintenanceFlags(startupMaintenanceFlags{
		PruneAutoInRollback:  "archive_inbound_receipt_auto_in_20261225",
		PruneAutoInApply:     true,
		PruneAutoInBatchSize: 100,
	}); err != nil {
		t.Fatalf("rollback apply should be valid: %v", err)
	}

	invalidCases := []struct {
		name  string
		flags startupMaintenanceFlags
	}{
		{
			name: "prune and rollback mutually exclusive",
			flags: startupMaintenanceFlags{
				PruneAutoIn:          true,
				PruneAutoInRollback:  "archive_inbound_receipt_auto_in_20261225",
				PruneAutoInBatchSize: 200,
			},
		},
		{
			name: "migrate-only and prune mutually exclusive",
			flags: startupMaintenanceFlags{
				MigrateOnly:          true,
				PruneAutoIn:          true,
				PruneAutoInBatchSize: 200,
			},
		},
		{
			name: "apply alone rejected",
			flags: startupMaintenanceFlags{
				PruneAutoInApply:     true,
				PruneAutoInBatchSize: 200,
			},
		},
		{
			name: "archive flag without prune rejected",
			flags: startupMaintenanceFlags{
				PruneAutoInArchive:   "archive_inbound_receipt_auto_in_20261225",
				PruneAutoInBatchSize: 200,
			},
		},
		{
			name: "unsafe archive collection name rejected",
			flags: startupMaintenanceFlags{
				PruneAutoIn:          true,
				PruneAutoInArchive:   "inbound_receipt",
				PruneAutoInBatchSize: 200,
			},
		},
		{
			name: "unsafe rollback collection name rejected",
			flags: startupMaintenanceFlags{
				PruneAutoInRollback:  "system.users",
				PruneAutoInBatchSize: 200,
			},
		},
		{
			name: "batch size out of range rejected",
			flags: startupMaintenanceFlags{
				PruneAutoIn:          true,
				PruneAutoInBatchSize: 5000,
			},
		},
	}

	for _, tc := range invalidCases {
		if err := validateStartupMaintenanceFlags(tc.flags); err == nil {
			t.Fatalf("case %q: expected error, got nil", tc.name)
		}
	}
}
