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

// EnsurePartnerAndPlanCatalog 为计划管理（/plan）与供应商/承运商财务流水补齐缺失的菜单、按钮和 API 目录。
// 严格遵循按确定性 _id 先查后补，不覆盖管理员已自定义的标题、排序或角色授权。
func EnsurePartnerAndPlanCatalog(s *ServiceContext) error {
	ctx, cancel := context.WithTimeout(context.Background(), 20*time.Second)
	defer cancel()

	rootID := ""
	var rootMenu model.Menu
	if err := s.MenuModel.FindOne(ctx, bson.M{"type": 1, "parent_id": "", "path": "", "hidden": true}).Decode(&rootMenu); err == nil {
		rootID = rootMenu.Id.Hex()
	} else if err != mongo.ErrNoDocuments {
		return err
	}

	// 1. 计划管理菜单及按钮
	planMenuID, err := ensurePartnerPlanMenu(ctx, s, model.Menu{
		Type:      1,
		Name:      "Plan",
		Title:     "计划管理",
		Path:      "/plan",
		ParentId:  rootID,
		SortId:    55,
		Component: "/plan/index",
		Perms:     "plan",
		Icon:      "Calendar",
	})
	if err != nil {
		return fmt.Errorf("register plan menu: %w", err)
	}
	for i, btn := range planButtonEntries() {
		btn.Type = 2
		btn.ParentId = planMenuID
		btn.SortId = int64(i + 1)
		if _, err = ensurePartnerPlanMenu(ctx, s, btn); err != nil {
			return fmt.Errorf("register plan button %s: %w", btn.Perms, err)
		}
	}

	// 2. 供应商/承运商财务流水按钮（挂在已有供应商/承运商菜单下）
	for _, spec := range []struct {
		menuPath string
		perms    string
		name     string
	}{
		{"/business_partner/supplier", "business_partner:supplier:transaction", "财务流水"},
		{"/business_partner/carrier", "business_partner:carrier:transaction", "财务流水"},
	} {
		var parent model.Menu
		if findErr := s.MenuModel.FindOne(ctx, bson.M{"type": 1, "path": spec.menuPath}).Decode(&parent); findErr == nil {
			if _, err = ensurePartnerPlanMenu(ctx, s, model.Menu{
				Type:     2,
				Name:     spec.name,
				Title:    spec.name,
				ParentId: parent.Id.Hex(),
				SortId:   20,
				Perms:    spec.perms,
				Icon:     "Wallet",
			}); err != nil {
				return fmt.Errorf("register partner finance button %s: %w", spec.perms, err)
			}
		} else if findErr != mongo.ErrNoDocuments {
			return findErr
		}
	}

	// 3. 补齐 API 目录条目（供角色管理分配 API 权限），并归属对应模块分组
	now := time.Now().Unix()
	planGroupID, err := ensurePartnerPlanAPIGroup(ctx, s, "api-group:plan", "计划管理", "生产与业务计划管理接口", 55, now)
	if err != nil {
		return fmt.Errorf("register plan API group: %w", err)
	}
	supplierGroupID := resolveExistingAPIGroup(ctx, s, "/supplier", "GET", "")
	if supplierGroupID == "" {
		supplierGroupID, err = ensurePartnerPlanAPIGroup(ctx, s, "api-group:supplier", "供应商管理", "供应商档案与应付流水接口", 22, now)
		if err != nil {
			return fmt.Errorf("register supplier API group: %w", err)
		}
	}
	carrierGroupID := resolveExistingAPIGroup(ctx, s, "/carrier", "GET", "")
	if carrierGroupID == "" {
		carrierGroupID, err = ensurePartnerPlanAPIGroup(ctx, s, "api-group:carrier", "承运商管理", "承运商档案与应付流水接口", 24, now)
		if err != nil {
			return fmt.Errorf("register carrier API group: %w", err)
		}
	}

	for i, a := range partnerPlanAPIEntries() {
		groupID := planGroupID
		switch {
		case strings.HasPrefix(a.Uri, "/supplier/"):
			groupID = supplierGroupID
		case strings.HasPrefix(a.Uri, "/carrier/"):
			groupID = carrierGroupID
		}
		a.Id = partnerPlanCatalogID("api:" + a.Method + ":" + a.Uri)
		a.Type = 2
		a.SortId = int64(20 + i)
		a.ParentId = groupID
		a.CreatedAt = now
		_, err = s.ApiModel.UpdateOne(
			ctx,
			bson.M{"uri": a.Uri, "method": a.Method},
			bson.M{"$setOnInsert": a},
			options.Update().SetUpsert(true),
		)
		if err != nil && !mongo.IsDuplicateKeyError(err) {
			return fmt.Errorf("register API %s %s: %w", a.Method, a.Uri, err)
		}
		if err = backfillEmptyAPIParentID(ctx, s, a.Uri, a.Method, groupID, now); err != nil {
			return fmt.Errorf("backfill API group %s %s: %w", a.Method, a.Uri, err)
		}
	}
	return nil
}

func ensurePartnerPlanAPIGroup(ctx context.Context, s *ServiceContext, key, name, remark string, sortID, now int64) (string, error) {
	group := model.Api{
		Id:        partnerPlanCatalogID(key),
		Type:      1,
		SortId:    sortID,
		ParentId:  "",
		Name:      name,
		Remark:    remark,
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

func planButtonEntries() []model.Menu {
	return []model.Menu{
		{Name: "查询计划", Title: "查询计划", Perms: "plan:list", Icon: "Search"},
		{Name: "新增计划", Title: "新增计划", Perms: "plan:add", Icon: "Plus"},
		{Name: "编辑计划", Title: "编辑计划", Perms: "plan:edit", Icon: "Edit"},
		{Name: "变更计划状态", Title: "变更计划状态", Perms: "plan:status", Icon: "Finished"},
		{Name: "删除计划", Title: "删除计划", Perms: "plan:delete", Icon: "Delete"},
	}
}

func partnerPlanAPIEntries() []model.Api {
	return []model.Api{
		{Name: "计划分页查询", Uri: "/plan", Method: "GET"},
		{Name: "新增计划", Uri: "/plan", Method: "POST"},
		{Name: "修改计划", Uri: "/plan", Method: "PUT"},
		{Name: "变更计划状态", Uri: "/plan/status", Method: "PATCH"},
		{Name: "删除计划", Uri: "/plan", Method: "DELETE"},
		{Name: "供应商财务流水分页", Uri: "/supplier/transaction", Method: "GET"},
		{Name: "供应商财务流水记账", Uri: "/supplier/transaction", Method: "POST"},
		{Name: "承运商财务流水分页", Uri: "/carrier/transaction", Method: "GET"},
		{Name: "承运商财务流水记账", Uri: "/carrier/transaction", Method: "POST"},
	}
}

func partnerPlanCatalogID(key string) primitive.ObjectID {
	sum := sha256.Sum256([]byte("zhengshi:partner-plan-catalog:v1:" + key))
	var id primitive.ObjectID
	copy(id[:], sum[:12])
	return id
}

func ensurePartnerPlanMenu(ctx context.Context, s *ServiceContext, menu model.Menu) (string, error) {
	menu.Id = partnerPlanCatalogID("menu:" + menu.Perms)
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
