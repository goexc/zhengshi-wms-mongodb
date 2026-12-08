package user

import (
	"api/internal/svc"
	"context"
	"strings"
)

func actorUID(ctx context.Context) string {
	uid, _ := ctx.Value("uid").(string)
	return strings.TrimSpace(uid)
}

func isActorSuperAdmin(ctx context.Context, svcCtx *svc.ServiceContext) (bool, error) {
	uid := actorUID(ctx)
	if uid == "" || svcCtx == nil {
		return false, nil
	}
	if svcCtx.Config.Ids.User != "" && uid == svcCtx.Config.Ids.User {
		return true, nil
	}
	_, isSuper, err := svcCtx.EnabledRoleIDs(ctx, uid)
	return isSuper, err
}

func isTargetSuperAdmin(ctx context.Context, svcCtx *svc.ServiceContext, targetUID string) (bool, error) {
	targetUID = strings.TrimSpace(targetUID)
	if targetUID == "" || svcCtx == nil {
		return false, nil
	}
	if svcCtx.Config.Ids.User != "" && targetUID == svcCtx.Config.Ids.User {
		return true, nil
	}
	_, isSuper, err := svcCtx.EnabledRoleIDs(ctx, targetUID)
	return isSuper, err
}

func containsSuperAdminRole(svcCtx *svc.ServiceContext, rolesID []string) bool {
	if svcCtx == nil || strings.TrimSpace(svcCtx.Config.Ids.Role) == "" {
		return false
	}
	superRole := strings.TrimSpace(svcCtx.Config.Ids.Role)
	for _, r := range rolesID {
		if strings.TrimSpace(r) == superRole {
			return true
		}
	}
	return false
}
