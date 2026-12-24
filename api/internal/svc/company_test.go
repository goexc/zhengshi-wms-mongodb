package svc

import (
	"context"
	"testing"
)

func TestResolveCompanyNameHandlesNilAndEmptyContext(t *testing.T) {
	if got := ResolveCompanyName(context.Background(), nil); got != "" {
		t.Fatalf("expected empty company name for nil svcCtx, got %q", got)
	}
	if got := ResolveCompanyName(nil, &ServiceContext{}); got != "" {
		t.Fatalf("expected empty company name when models are nil, got %q", got)
	}
}
