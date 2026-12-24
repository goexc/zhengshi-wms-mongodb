package svc

import (
	"api/model"
	"context"
	"crypto/sha256"
	"fmt"
	"strings"
	"time"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
)

// EnsureMaterialQuoteCatalog 补齐「客户新增物料报价」（/material/quote）菜单
// 以及物料详情、首次交付重建与报价流程的 API 目录（归属物料管理分组）。
// 严格遵循按确定性 _id 先查后补，不覆盖管理员已自定义的标题、排序或角色授权。
func EnsureMaterialQuoteCatalog(s *ServiceContext) error {
	ctx, cancel := context.WithTimeout(context.Background(), 20*time.Second)
	defer cancel()

	now := time.Now().Unix()
	rootID, err := resolveOutboundRootMenuID(ctx, s)
	if err != nil {
		return err
	}

	materialParentID, err := resolveOrEnsureMaterialParentMenu(ctx, s, rootID)
	if err != nil {
		return fmt.Errorf("register material parent menu: %w", err)
	}

	if _, err = ensureMaterialQuoteMenu(ctx, s, model.Menu{
		Type:      1,
		Name:      "Material_quote",
		Title:     "客户新增物料报价",
		Path:      "/material/quote",
		ParentId:  materialParentID,
		SortId:    3,
		Component: "/material/quote/index",
		Perms:     "material:quote",
		Icon:      "PriceTag",
	}); err != nil {
		return fmt.Errorf("register material quote menu: %w", err)
	}

	apiGroupID, err := ensureMaterialAPIGroup(ctx, s, now)
	if err != nil {
		return fmt.Errorf("register material API group: %w", err)
	}

	for i, entry := range materialQuoteAPIEntries() {
		entry.Id = materialQuoteCatalogID("api:" + entry.Method + ":" + entry.Uri)
		entry.Type = 2
		entry.SortId = int64(20 + i)
		entry.ParentId = apiGroupID
		entry.CreatedAt = now
		_, err = s.ApiModel.UpdateOne(
			ctx,
			bson.M{"uri": entry.Uri, "method": entry.Method},
			bson.M{"$setOnInsert": entry},
			options.Update().SetUpsert(true),
		)
		if err != nil && !mongo.IsDuplicateKeyError(err) {
			return fmt.Errorf("register material quote API %s %s: %w", entry.Method, entry.Uri, err)
		}
		if err = backfillEmptyAPIParentID(ctx, s, entry.Uri, entry.Method, apiGroupID, now); err != nil {
			return fmt.Errorf("backfill material quote API group %s %s: %w", entry.Method, entry.Uri, err)
		}
	}
	return nil
}

func materialQuoteCatalogID(key string) primitive.ObjectID {
	sum := sha256.Sum256([]byte("zhengshi:material-quote-catalog:v1:" + key))
	var id primitive.ObjectID
	copy(id[:], sum[:12])
	return id
}

func resolveOrEnsureMaterialParentMenu(ctx context.Context, s *ServiceContext, rootID string) (string, error) {
	var existing model.Menu
	for _, filter := range []bson.M{
		{"type": 1, "path": "/material"},
		{"type": 1, "perms": "material"},
	} {
		err := s.MenuModel.FindOne(ctx, filter).Decode(&existing)
		if err == nil {
			return existing.Id.Hex(), nil
		}
		if err != mongo.ErrNoDocuments {
			return "", err
		}
	}
	return ensureMaterialQuoteMenu(ctx, s, model.Menu{
		Type:     1,
		Name:     "Material",
		Title:    "物料管理",
		Path:     "/material",
		ParentId: rootID,
		SortId:   30,
		Perms:    "material",
		Icon:     "Grid",
	})
}

func ensureMaterialQuoteMenu(ctx context.Context, s *ServiceContext, menu model.Menu) (string, error) {
	menu.Id = materialQuoteCatalogID("menu:" + menu.Perms)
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

func ensureMaterialAPIGroup(ctx context.Context, s *ServiceContext, now int64) (string, error) {
	var existingAPI model.Api
	if err := s.ApiModel.FindOne(ctx, bson.M{"type": 2, "uri": "/material", "method": "GET"}).Decode(&existingAPI); err == nil {
		if pid := strings.TrimSpace(existingAPI.ParentId); pid != "" {
			if oid, parseErr := primitive.ObjectIDFromHex(pid); parseErr == nil {
				if cnt, cntErr := s.ApiModel.CountDocuments(ctx, bson.M{"_id": oid, "type": 1}); cntErr == nil && cnt > 0 {
					return pid, nil
				}
			}
		}
	} else if err != mongo.ErrNoDocuments {
		return "", err
	}

	group := model.Api{
		Id:        materialQuoteCatalogID("api-group:material"),
		Type:      1,
		SortId:    30,
		ParentId:  "",
		Name:      "物料管理",
		Remark:    "物料基础信息、首次交付追踪与客户新增物料报价接口",
		CreatedAt: now,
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

func materialQuoteAPIEntries() []model.Api {
	return []model.Api{
		{Name: "物料详情查询", Uri: "/material/info", Method: "GET"},
		{Name: "客户新增物料分页", Uri: "/material/new_delivery", Method: "GET"},
		{Name: "导出客户新增物料报价", Uri: "/material/new_delivery/quote/export", Method: "POST"},
		{Name: "重建客户物料首次交付记录", Uri: "/material/new_delivery/rebuild", Method: "POST"},
		{Name: "首次交付重建任务列表", Uri: "/material/new_delivery/rebuild/tasks", Method: "GET"},
		{Name: "最近一次首次交付重建任务", Uri: "/material/new_delivery/rebuild/latest", Method: "GET"},
		{Name: "物料报价单分页", Uri: "/material/quote", Method: "GET"},
		{Name: "物料报价单详情", Uri: "/material/quote/info", Method: "GET"},
		{Name: "创建物料报价单", Uri: "/material/quote", Method: "POST"},
		{Name: "保存物料报价单", Uri: "/material/quote", Method: "PUT"},
		{Name: "提交物料报价", Uri: "/material/quote/submit", Method: "POST"},
		{Name: "导出物料报价", Uri: "/material/quote/export", Method: "POST"},
		{Name: "报价转最终定价", Uri: "/material/quote/price", Method: "POST"},
		{Name: "作废物料报价", Uri: "/material/quote/void", Method: "PATCH"},
	}
}
