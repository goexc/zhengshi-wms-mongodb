package svc

import (
	"context"
	"strings"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo/options"
)

// EnabledRoleIDs returns the user's currently enabled role IDs (without "role_" prefix)
// and whether the user holds the enabled super-admin role.
// When RoleModel is nil (e.g. lightweight unit tests without MongoDB), Casbin roles are returned directly.
func (s *ServiceContext) EnabledRoleIDs(ctx context.Context, uid string) ([]string, bool, error) {
	if s == nil || s.Enforcer == nil {
		return nil, false, nil
	}
	uid = strings.TrimSpace(uid)
	if uid == "" {
		return nil, false, nil
	}
	casbinRoles, err := s.Enforcer.GetRolesForUser("user_" + uid)
	if err != nil {
		return nil, false, err
	}
	if len(casbinRoles) == 0 {
		return nil, false, nil
	}

	if s.RoleModel == nil {
		active := make([]string, 0, len(casbinRoles))
		isSuper := false
		for _, r := range casbinRoles {
			roleID := strings.TrimSpace(strings.TrimPrefix(r, "role_"))
			if roleID == "" {
				continue
			}
			active = append(active, roleID)
			if s.Config.Ids.Role != "" && roleID == s.Config.Ids.Role {
				isSuper = true
			}
		}
		return active, isSuper, nil
	}

	objIDs := make([]primitive.ObjectID, 0, len(casbinRoles))
	for _, r := range casbinRoles {
		roleID := strings.TrimSpace(strings.TrimPrefix(r, "role_"))
		oid, e := primitive.ObjectIDFromHex(roleID)
		if e != nil {
			continue
		}
		objIDs = append(objIDs, oid)
	}
	if len(objIDs) == 0 {
		return nil, false, nil
	}

	cur, err := s.RoleModel.Find(ctx, bson.M{
		"_id":    bson.M{"$in": objIDs},
		"status": "启用",
	}, options.Find().SetProjection(bson.M{"_id": 1}))
	if err != nil {
		return nil, false, err
	}
	defer cur.Close(ctx)

	var docs []struct {
		ID primitive.ObjectID `bson:"_id"`
	}
	if err = cur.All(ctx, &docs); err != nil {
		return nil, false, err
	}

	active := make([]string, 0, len(docs))
	isSuper := false
	for _, doc := range docs {
		hex := doc.ID.Hex()
		active = append(active, hex)
		if s.Config.Ids.Role != "" && hex == s.Config.Ids.Role {
			isSuper = true
		}
	}
	return active, isSuper, nil
}

// EnforceEnabledRoles checks whether any enabled role of uid (or direct user policy) permits (path, method).
func (s *ServiceContext) EnforceEnabledRoles(ctx context.Context, uid, reqPath, method string) (bool, error) {
	activeRoles, isSuper, err := s.EnabledRoleIDs(ctx, uid)
	if err != nil {
		return false, err
	}
	if isSuper {
		return true, nil
	}
	for _, roleID := range activeRoles {
		ok, err := s.Enforcer.Enforce("role_"+roleID, reqPath, method)
		if err != nil {
			return false, err
		}
		if ok {
			return true, nil
		}
	}
	// Preserve compatibility with direct user-level policies without traversing disabled roles.
	hasDirect, err := s.Enforcer.HasPolicy("user_"+strings.TrimSpace(uid), reqPath, method)
	if err != nil {
		return false, err
	}
	return hasDirect, nil
}
