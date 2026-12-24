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

// EnsureOperatingEntityCatalog 为「经营主体管理」补齐缺失的菜单、按钮和 API 目录条目。
// 遵循按确定性 _id 先查后补，不覆盖管理员已自定义的标题、排序或非超管角色授权。
func EnsureOperatingEntityCatalog(s *ServiceContext) error {
	if s == nil || s.MenuModel == nil || s.ApiModel == nil {
		return nil
	}
	ctx, cancel := context.WithTimeout(context.Background(), 20*time.Second)
	defer cancel()

	parentID, err := resolveAclMenuParent(ctx, s)
	if err != nil {
		return err
	}

	menuID, err := ensureOperatingEntityMenu(ctx, s, model.Menu{
		Type:      1,
		Name:      "Acl_operating_entity",
		Title:     "经营主体",
		Path:      "/acl/operating_entity",
		ParentId:  parentID,
		SortId:    15,
		Component: "/acl/operating_entity/index",
		Perms:     "acl:operating_entity",
		Icon:      "OfficeBuilding",
	})
	if err != nil {
		return fmt.Errorf("register operating_entity menu: %w", err)
	}

	for i, btn := range operatingEntityButtonEntries() {
		btn.Type = 2
		btn.ParentId = menuID
		btn.SortId = int64(i + 1)
		if _, err = ensureOperatingEntityMenu(ctx, s, btn); err != nil {
			return fmt.Errorf("register operating_entity button %s: %w", btn.Perms, err)
		}
	}

	groupID, err := ensureOperatingEntityAPIGroup(ctx, s)
	if err != nil {
		return fmt.Errorf("register operating_entity API group: %w", err)
	}

	now := time.Now().Unix()
	for i, a := range operatingEntityAPIEntries() {
		a.Id = operatingEntityCatalogID("api:" + a.Method + ":" + a.Uri)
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
			return fmt.Errorf("register operating_entity API %s %s: %w", a.Method, a.Uri, err)
		}
	}
	return nil
}

func operatingEntityCatalogID(key string) primitive.ObjectID {
	sum := sha256.Sum256([]byte("zhengshi:operating-entity:v1:" + key))
	var id primitive.ObjectID
	copy(id[:], sum[:12])
	return id
}

func ensureOperatingEntityMenu(ctx context.Context, s *ServiceContext, menu model.Menu) (string, error) {
	menu.Id = operatingEntityCatalogID("menu:" + menu.Perms)
	menu.CreatedAt = time.Now().Unix()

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

func ensureOperatingEntityAPIGroup(ctx context.Context, s *ServiceContext) (string, error) {
	group := model.Api{
		Id:        operatingEntityCatalogID("api-group:operating_entity"),
		Type:      1,
		SortId:    15,
		ParentId:  "",
		Name:      "经营主体管理",
		Remark:    "企业多经营主体配置与下拉选项接口",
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

func operatingEntityButtonEntries() []model.Menu {
	return []model.Menu{
		{Name: "查询", Title: "查询经营主体", Icon: "Search", Perms: "acl:operating_entity:list"},
		{Name: "新增主体", Title: "新增经营主体", Icon: "Plus", Perms: "acl:operating_entity:add"},
		{Name: "编辑", Title: "编辑经营主体", Icon: "Edit", Perms: "acl:operating_entity:edit"},
		{Name: "启用/停用", Title: "变更经营主体状态", Icon: "SwitchButton", Perms: "acl:operating_entity:status"},
		{Name: "设为默认", Title: "设置默认经营主体", Icon: "Star", Perms: "acl:operating_entity:default"},
		{Name: "删除", Title: "删除经营主体", Icon: "Delete", Perms: "acl:operating_entity:delete"},
	}
}

func operatingEntityAPIEntries() []model.Api {
	return []model.Api{
		{Name: "经营主体分页", Uri: "/operating-entity", Method: "GET"},
		{Name: "经营主体下拉选项", Uri: "/operating-entity/options", Method: "GET"},
		{Name: "新增经营主体", Uri: "/operating-entity", Method: "POST"},
		{Name: "编辑经营主体", Uri: "/operating-entity", Method: "PUT"},
		{Name: "变更经营主体状态", Uri: "/operating-entity/status", Method: "PATCH"},
		{Name: "设置默认经营主体", Uri: "/operating-entity/default", Method: "PATCH"},
		{Name: "删除经营主体", Uri: "/operating-entity", Method: "DELETE"},
	}
}
