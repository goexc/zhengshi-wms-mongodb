package role

import (
	"api/internal/svc"
	"api/internal/types"
	"context"
	"net/http"
	"testing"

	"go.mongodb.org/mongo-driver/bson/primitive"
)

func TestUpdateRoleProtectsSuperAdminStatus(t *testing.T) {
	superID := primitive.NewObjectID().Hex()
	svcCtx := &svc.ServiceContext{}
	svcCtx.Config.Ids.Role = superID

	logic := NewUpdateLogic(context.Background(), svcCtx)
	for _, status := range []string{"禁用", "删除"} {
		resp, err := logic.Update(&types.RoleRequest{
			Id:     superID,
			Name:   "系统管理员",
			Status: status,
		})
		if err != nil {
			t.Fatalf("unexpected error for status %s: %v", status, err)
		}
		if resp == nil || resp.Code != http.StatusBadRequest {
			t.Fatalf("expected 400 when setting super role to %s, got %+v", status, resp)
		}
	}
}
