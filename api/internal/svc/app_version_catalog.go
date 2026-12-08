package svc

import (
	"api/model"
	"context"
	"crypto/sha256"
	"fmt"
	"time"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
)

// EnsureAppVersionCatalog adds missing menu, button, and API catalog entries for
// mobile app version management. It never overwrites administrator edits or assigns
// non-superadmin roles automatically.
func EnsureAppVersionCatalog(s *ServiceContext) error {
	ctx, cancel := context.WithTimeout(context.Background(), 20*time.Second)
	defer cancel()

	parentID, err := resolveAclMenuParent(ctx, s)
	if err != nil {
		return err
	}

	menuID, err := ensureAppVersionMenu(ctx, s, model.Menu{
		Type:      1,
		Name:      "Acl_app_version",
		Title:     "移动端版本管理",
		Path:      "/acl/app_version",
		ParentId:  parentID,
		SortId:    90,
		Component: "/acl/app_version/index",
		Perms:     "acl:app_version",
		Icon:      "Cellphone",
	})
	if err != nil {
		return fmt.Errorf("register app_version menu: %w", err)
	}

	for i, btn := range appVersionButtonEntries() {
		btn.Type = 2
		btn.ParentId = menuID
		btn.SortId = int64(i + 1)
		if _, err = ensureAppVersionMenu(ctx, s, btn); err != nil {
			return fmt.Errorf("register app_version button %s: %w", btn.Perms, err)
		}
	}

	groupID, err := ensureAppVersionAPIGroup(ctx, s)
	if err != nil {
		return fmt.Errorf("register app_version API group: %w", err)
	}

	now := time.Now().Unix()
	for i, a := range appVersionAPIEntries() {
		a.Id = appVersionCatalogID("api:" + a.Method + ":" + a.Uri)
		a.Type = 2
		a.SortId = int64(i + 1)
		a.ParentId = groupID
		a.CreatedAt = now
		_, err = s.ApiModel.UpdateOne(
			ctx,
			bson.M{"uri": a.Uri, "method": a.Method},
			bson.M{"$setOnInsert": a},
			options.Update().SetUpsert(true),
		)
		if err != nil && !mongo.IsDuplicateKeyError(err) {
			return fmt.Errorf("register app_version API %s %s: %w", a.Method, a.Uri, err)
		}
	}
	return nil
}

func resolveAclMenuParent(ctx context.Context, s *ServiceContext) (string, error) {
	var aclMenu model.Menu
	for _, filter := range []bson.M{
		{"type": 1, "path": "/acl"},
		{"type": 1, "perms": "acl"},
		{"type": 1, "parent_id": "", "path": "", "hidden": true},
	} {
		err := s.MenuModel.FindOne(ctx, filter).Decode(&aclMenu)
		if err == nil {
			return aclMenu.Id.Hex(), nil
		}
		if err != mongo.ErrNoDocuments {
			return "", err
		}
	}
	return "", nil
}

func appVersionCatalogID(key string) primitive.ObjectID {
	sum := sha256.Sum256([]byte("zhengshi:app-version:v1:" + key))
	var id primitive.ObjectID
	copy(id[:], sum[:12])
	return id
}

func ensureAppVersionMenu(ctx context.Context, s *ServiceContext, menu model.Menu) (string, error) {
	menu.Id = appVersionCatalogID("menu:" + menu.Perms)
	menu.CreatedAt = time.Now().Unix()

	// 先按确定性 _id 检查，避免管理员重命名路径/权限后重启因主键冲突导致 panic
	var existingByID model.Menu
	if err := s.MenuModel.FindOne(ctx, bson.M{"_id": menu.Id}).Decode(&existingByID); err == nil {
		return existingByID.Id.Hex(), nil
	} else if err != mongo.ErrNoDocuments {
		return "", err
	}

	filter := bson.M{"type": menu.Type, "perms": menu.Perms}
	if menu.Type == 1 {
		filter = bson.M{"type": 1, "path": menu.Path}
	}
	_, err := s.MenuModel.UpdateOne(ctx, filter, bson.M{"$setOnInsert": menu}, options.Update().SetUpsert(true))
	if err != nil && !mongo.IsDuplicateKeyError(err) {
		return "", err
	}
	var current model.Menu
	if err = s.MenuModel.FindOne(ctx, filter).Decode(&current); err == nil {
		return current.Id.Hex(), nil
	} else if err == mongo.ErrNoDocuments {
		if idErr := s.MenuModel.FindOne(ctx, bson.M{"_id": menu.Id}).Decode(&current); idErr == nil {
			return current.Id.Hex(), nil
		}
	}
	return "", err
}

func ensureAppVersionAPIGroup(ctx context.Context, s *ServiceContext) (string, error) {
	group := model.Api{
		Id:        appVersionCatalogID("api-group:app_version"),
		Type:      1,
		SortId:    90,
		ParentId:  "",
		Name:      "移动端版本管理",
		Remark:    "Android 移动端版本发布与安装包管理",
		CreatedAt: time.Now().Unix(),
	}
	var existingByID model.Api
	if err := s.ApiModel.FindOne(ctx, bson.M{"_id": group.Id}).Decode(&existingByID); err == nil {
		return existingByID.Id.Hex(), nil
	} else if err != mongo.ErrNoDocuments {
		return "", err
	}

	filter := bson.M{"type": 1, "name": group.Name}
	_, err := s.ApiModel.UpdateOne(ctx, filter, bson.M{"$setOnInsert": group}, options.Update().SetUpsert(true))
	if err != nil && !mongo.IsDuplicateKeyError(err) {
		return "", err
	}
	var current model.Api
	if err = s.ApiModel.FindOne(ctx, filter).Decode(&current); err == nil {
		return current.Id.Hex(), nil
	} else if err == mongo.ErrNoDocuments {
		if idErr := s.ApiModel.FindOne(ctx, bson.M{"_id": group.Id}).Decode(&current); idErr == nil {
			return current.Id.Hex(), nil
		}
	}
	return "", err
}

func appVersionButtonEntries() []model.Menu {
	return []model.Menu{
		{Name: "查询", Title: "查询版本", Icon: "Search", Perms: "acl:app_version:list"},
		{Name: "新增版本", Title: "新增版本", Icon: "Plus", Perms: "acl:app_version:add"},
		{Name: "编辑", Title: "编辑版本", Icon: "Edit", Perms: "acl:app_version:edit"},
		{Name: "发布/下架", Title: "变更版本状态", Icon: "Upload", Perms: "acl:app_version:status"},
		{Name: "删除", Title: "删除版本", Icon: "Delete", Perms: "acl:app_version:delete"},
	}
}

func appVersionAPIEntries() []model.Api {
	return []model.Api{
		{Name: "移动端版本分页", Uri: "/app/version", Method: "GET"},
		{Name: "新增移动端版本", Uri: "/app/version", Method: "POST"},
		{Name: "编辑移动端版本", Uri: "/app/version", Method: "PUT"},
		{Name: "变更移动端版本状态", Uri: "/app/version/status", Method: "PATCH"},
		{Name: "删除移动端版本", Uri: "/app/version", Method: "DELETE"},
		{Name: "上传移动端APK", Uri: "/app/version/upload", Method: "POST"},
	}
}
