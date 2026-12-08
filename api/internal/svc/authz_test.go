package svc

import (
	"context"
	"testing"

	"github.com/casbin/casbin/v2"
	casbinmodel "github.com/casbin/casbin/v2/model"
)

func newTestEnforcer(t *testing.T) *casbin.SyncedEnforcer {
	t.Helper()
	m, err := casbinmodel.NewModelFromString(`[request_definition]
r = sub, obj, act
[policy_definition]
p = sub, obj, act
[role_definition]
g = _, _
[policy_effect]
e = some(where (p.eft == allow))
[matchers]
m = g(r.sub, p.sub) && r.obj == p.obj && r.act == p.act`)
	if err != nil {
		t.Fatal(err)
	}
	e, err := casbin.NewSyncedEnforcer(m)
	if err != nil {
		t.Fatal(err)
	}
	return e
}

func TestEnforceEnabledRolesSupportsRoleAndDirectPolicy(t *testing.T) {
	enforcer := newTestEnforcer(t)
	s := &ServiceContext{Enforcer: enforcer}
	s.Config.Ids.Role = "super_role"

	_, _ = enforcer.AddRoleForUser("user_u1", "role_r1")
	_, _ = enforcer.AddPolicy("role_r1", "/outbound", "GET")
	_, _ = enforcer.AddRoleForUser("user_admin", "role_super_role")

	ok, err := s.EnforceEnabledRoles(context.Background(), "u1", "/outbound", "GET")
	if err != nil || !ok {
		t.Fatalf("expected role_r1 to allow GET /outbound: ok=%v err=%v", ok, err)
	}
	ok, err = s.EnforceEnabledRoles(context.Background(), "u1", "/outbound", "DELETE")
	if err != nil || ok {
		t.Fatalf("expected role_r1 to deny DELETE /outbound: ok=%v err=%v", ok, err)
	}
	ok, err = s.EnforceEnabledRoles(context.Background(), "admin", "/anything", "DELETE")
	if err != nil || !ok {
		t.Fatalf("expected super role to allow all: ok=%v err=%v", ok, err)
	}

	// Deleting role_r1 removes both g and p rules cleanly
	_, _ = enforcer.DeleteRole("role_r1")
	ok, err = s.EnforceEnabledRoles(context.Background(), "u1", "/outbound", "GET")
	if err != nil || ok {
		t.Fatalf("expected deleted role_r1 to deny GET /outbound: ok=%v err=%v", ok, err)
	}
}
