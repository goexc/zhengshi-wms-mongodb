package auth

import (
	"api/internal/svc"
	"api/internal/types"
	"context"
	"net/http"
	"net/url"
	"os"
	"strings"
	"testing"
	"time"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
)

// 只在显式配置的本机隔离副本集上运行，为每个用例创建并清理独立数据库，不读取正式配置。
func newRegisterIntegrationService(t *testing.T) (*svc.ServiceContext, context.Context) {
	t.Helper()
	uri := os.Getenv("WMS_TEST_MONGO_URI")
	if uri == "" {
		t.Skip("set WMS_TEST_MONGO_URI to a disposable loopback MongoDB replica set")
	}
	parsed, err := url.Parse(uri)
	if err != nil || parsed.Scheme != "mongodb" || parsed.User != nil || (parsed.Hostname() != "127.0.0.1" && parsed.Hostname() != "localhost" && parsed.Hostname() != "::1") || strings.Contains(parsed.Host, ",") {
		t.Fatal("integration tests require a credential-free loopback MongoDB URI")
	}
	ctx, cancel := context.WithTimeout(context.Background(), 30*time.Second)
	databaseName := "wms_register_test_" + primitive.NewObjectID().Hex()
	client, err := mongo.Connect(ctx, options.Client().ApplyURI(uri).SetAppName(databaseName).SetServerSelectionTimeout(5*time.Second))
	if err != nil {
		cancel()
		t.Fatal(err)
	}
	db := client.Database(databaseName)
	for _, name := range []string{"user", "department", "company", "role", "role_menu"} {
		if err = db.CreateCollection(ctx, name); err != nil {
			t.Fatal(err)
		}
	}
	t.Cleanup(func() {
		cleanupCtx, done := context.WithTimeout(context.Background(), 10*time.Second)
		defer done()
		if e := db.Drop(cleanupCtx); e != nil {
			t.Errorf("drop isolated database: %v", e)
		}
		_ = client.Disconnect(cleanupCtx)
		cancel()
	})
	s := &svc.ServiceContext{
		DBClient:        client,
		UserModel:       db.Collection("user"),
		DepartmentModel: db.Collection("department"),
		CompanyModel:    db.Collection("company"),
		RoleModel:       db.Collection("role"),
		RoleMenuModel:   db.Collection("role_menu"),
	}
	s.Config.Salt = "test-salt"
	s.Config.Ids.User = primitive.NewObjectID().Hex()
	s.Config.Ids.Department = primitive.NewObjectID().Hex()
	s.Config.Ids.Company = primitive.NewObjectID().Hex()
	s.Config.Ids.Role = primitive.NewObjectID().Hex()
	return s, ctx
}

func registerRequestForTest() *types.RegisterRequest {
	return &types.RegisterRequest{Company: "测试企业", Name: "管理员", Password: "123456", Mobile: "13800000000"}
}

func countForTest(t *testing.T, ctx context.Context, c *mongo.Collection) int64 {
	t.Helper()
	n, err := c.CountDocuments(ctx, bson.M{})
	if err != nil {
		t.Fatal(err)
	}
	return n
}

func TestRegisterIntegrationNeverDeletesExistingData(t *testing.T) {
	s, ctx := newRegisterIntegrationService(t)
	// 已有业务数据，但根账号 ID 与配置不同（旧逻辑会在这种情况下清空所有账号、角色和部门）
	seed := []struct {
		c   *mongo.Collection
		doc bson.M
	}{
		{s.UserModel, bson.M{"_id": primitive.NewObjectID(), "name": "已有用户"}},
		{s.DepartmentModel, bson.M{"_id": primitive.NewObjectID(), "name": "已有部门"}},
		{s.CompanyModel, bson.M{"_id": primitive.NewObjectID(), "name": "已有企业"}},
		{s.RoleModel, bson.M{"_id": primitive.NewObjectID(), "name": "已有角色"}},
		{s.RoleMenuModel, bson.M{"_id": primitive.NewObjectID(), "role_id": "r"}},
	}
	for _, one := range seed {
		if _, err := one.c.InsertOne(ctx, one.doc); err != nil {
			t.Fatal(err)
		}
	}

	resp, err := NewRegisterLogic(ctx, s).Register(registerRequestForTest())
	if err != nil || resp == nil || resp.Code != http.StatusBadRequest {
		t.Fatalf("register on an initialized system must be rejected, got resp=%+v err=%v", resp, err)
	}
	for _, one := range seed {
		if n := countForTest(t, ctx, one.c); n != 1 {
			t.Fatalf("%s must keep its existing document, count=%d", one.c.Name(), n)
		}
	}
}

func TestRegisterIntegrationInitializesEmptySystemOnce(t *testing.T) {
	s, ctx := newRegisterIntegrationService(t)

	resp, err := NewRegisterLogic(ctx, s).Register(registerRequestForTest())
	if err != nil || resp == nil || resp.Code != http.StatusOK {
		t.Fatalf("first register must succeed, got resp=%+v err=%v", resp, err)
	}
	for _, c := range []*mongo.Collection{s.UserModel, s.DepartmentModel, s.CompanyModel, s.RoleModel} {
		if n := countForTest(t, ctx, c); n != 1 {
			t.Fatalf("%s count = %d, want 1", c.Name(), n)
		}
	}

	resp, err = NewRegisterLogic(ctx, s).Register(registerRequestForTest())
	if err != nil || resp == nil || resp.Code != http.StatusBadRequest {
		t.Fatalf("second register must be rejected, got resp=%+v err=%v", resp, err)
	}
	if n := countForTest(t, ctx, s.UserModel); n != 1 {
		t.Fatalf("second register must not change users, count=%d", n)
	}
}
