package plan

import (
	"api/internal/svc"
	"api/internal/types"
	"context"
	"net/http"
	"testing"
)

func TestPlanStatusRejectsInvalidObjectID(t *testing.T) {
	logic := NewStatusLogic(context.Background(), &svc.ServiceContext{})
	resp, err := logic.Status(&types.PlanStatusRequest{
		Id:     "not-a-valid-object-id",
		Status: "已完成",
	})
	if err != nil {
		t.Fatalf("expected nil error for invalid ObjectID, got %v", err)
	}
	if resp == nil || resp.Code != http.StatusBadRequest {
		t.Fatalf("expected HTTP 400 response, got %+v", resp)
	}
}
