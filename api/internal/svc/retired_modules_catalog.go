package svc

import (
	"api/model"
	"context"
	"errors"
	"fmt"
	"regexp"
	"strings"
	"time"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
)

const (
	retiredModulePathPattern        = `^/(?:warehouse(?:_(?:zone|rack|bin))?|inventory|product|supplier|screen|material/category|account(?:[-_]?center)?|acl/account|profile|personal|user[-_]?center)(?:/|$)`
	retiredModuleComponentPattern   = `^/?(?:src/views/)?(?:warehouse(?:_(?:zone|rack|bin))?|inventory|product|supplier|screen|material/category|account(?:[-_]?center)?|acl/account|profile|personal|user[-_]?center)(?:/|$)`
	retiredModuleButtonPermsPattern = `^(?:warehouse|inventory|product|material:category|account(?:[-_]?center)?|profile|personal|user[-_]?center)(?::|$)`
	retiredAccountCenterPermPattern = `^(?:account(?:[-_]?center)?|profile|personal|user[-_]?center)(?::|$)`
	retiredAccountCenterNamePattern = `^(?:账户中心|账号中心|个人中心|account(?:[-_]?center)?|profile|personal(?:[-_]?center)?|user[-_]?center)$`
	retiredModuleAPIPrefixPattern   = `^/(?:warehouse(?:_(?:zone|rack|bin))?|inventory|product|spu|sku|material/category)(?:/|$)`
)

var (
	retiredModulePathRe        = regexp.MustCompile(`(?i)` + retiredModulePathPattern)
	retiredModuleComponentRe   = regexp.MustCompile(`(?i)` + retiredModuleComponentPattern)
	retiredModuleButtonPermsRe = regexp.MustCompile(`(?i)` + retiredModuleButtonPermsPattern)
	retiredAccountCenterPermRe = regexp.MustCompile(`(?i)` + retiredAccountCenterPermPattern)
	retiredAccountCenterNameRe = regexp.MustCompile(`(?i)` + retiredAccountCenterNamePattern)
	retiredModuleAPIPrefixRe   = regexp.MustCompile(retiredModuleAPIPrefixPattern)
)

// EnsureRetiredModulesCleanup 清理已物理下线模块（仓储/库存/产品占位、旧顶级供应商、数据大屏、账户中心、物料分类）
// 在 MongoDB menu、role_menu、api 集合中遗留的死菜单、死按钮、死接口及空分组，
// 并从 material 集合历史文档中移除已退役的 category_id/category_name 字段及旧索引。
// 严格排除现行 /business_partner/supplier 及其子权限，并保留现行 /account/* 自助接口与 /material 主模块，保证幂等安全。
func EnsureRetiredModulesCleanup(s *ServiceContext) error {
	ctx, cancel := context.WithTimeout(context.Background(), 20*time.Second)
	defer cancel()

	if err := removeRetiredModuleMenus(ctx, s); err != nil {
		return fmt.Errorf("remove retired module menus: %w", err)
	}
	if err := removeRetiredModuleAPIs(ctx, s); err != nil {
		return fmt.Errorf("remove retired module APIs: %w", err)
	}
	if err := removeRetiredMaterialCategoryFields(ctx, s); err != nil {
		return fmt.Errorf("remove retired material category fields: %w", err)
	}
	return nil
}

func isRetiredModuleMenuPath(path string) bool {
	trimmed := strings.TrimSpace(path)
	if trimmed == "" || strings.HasPrefix(trimmed, "/business_partner") {
		return false
	}
	return retiredModulePathRe.MatchString(trimmed)
}

func isRetiredModuleComponent(component string) bool {
	trimmed := strings.TrimSpace(component)
	if trimmed == "" || strings.Contains(trimmed, "business_partner") {
		return false
	}
	return retiredModuleComponentRe.MatchString(trimmed)
}

func isRetiredModuleButtonPerm(perms string) bool {
	trimmed := strings.TrimSpace(perms)
	if trimmed == "" || strings.HasPrefix(trimmed, "business_partner:") {
		return false
	}
	return retiredModuleButtonPermsRe.MatchString(trimmed)
}

func retiredAccountCenterTitles() []string {
	return []string{
		"账户中心",
		"账号中心",
		"个人中心",
	}
}

func isRetiredAccountCenterMenu(menu model.Menu) bool {
	if isActivePartnerMenu(menu) {
		return false
	}
	if isRetiredModuleMenuPath(menu.Path) || isRetiredModuleComponent(menu.Component) {
		return true
	}
	if perms := strings.TrimSpace(menu.Perms); perms != "" && retiredAccountCenterPermRe.MatchString(perms) {
		return true
	}
	title := strings.TrimSpace(menu.Title)
	for _, t := range retiredAccountCenterTitles() {
		if title == t {
			return true
		}
	}
	if name := strings.TrimSpace(menu.Name); name != "" && retiredAccountCenterNameRe.MatchString(name) {
		return true
	}
	return false
}

func isRetiredModuleAPI(method, uri string) bool {
	u := strings.TrimSpace(uri)
	m := strings.ToUpper(strings.TrimSpace(method))
	if retiredModuleAPIPrefixRe.MatchString(u) {
		return true
	}
	for _, exact := range retiredExactAPIEntries() {
		if exact.Uri == u && strings.ToUpper(exact.Method) == m {
			return true
		}
	}
	return false
}

func retiredExactAPIEntries() []model.Api {
	return []model.Api{
		{Uri: "/supplier/orders", Method: "GET"},
		{Uri: "/supplier/orders", Method: "DELETE"},
		{Uri: "/customer/recount", Method: "GET"},
	}
}

func retiredModuleAPIGroupNames() []string {
	return []string{
		"仓库管理",
		"库区管理",
		"货架管理",
		"库位管理",
		"仓储管理",
		"库存管理",
		"产品管理",
		"商品管理",
		"物料分类",
		"物料分类管理",
	}
}

func removeRetiredModuleMenus(ctx context.Context, s *ServiceContext) error {
	if s.MenuModel == nil {
		return nil
	}

	cur, err := s.MenuModel.Find(ctx, bson.M{
		"$or": bson.A{
			bson.M{"type": 1, "path": bson.M{"$regex": retiredModulePathPattern, "$options": "i"}},
			bson.M{"type": 1, "component": bson.M{"$regex": retiredModuleComponentPattern, "$options": "i"}},
			bson.M{"type": 1, "perms": bson.M{"$regex": retiredModuleButtonPermsPattern, "$options": "i"}},
			bson.M{"type": 1, "title": bson.M{"$in": retiredAccountCenterTitles()}},
			bson.M{"type": 1, "name": bson.M{"$regex": retiredAccountCenterNamePattern, "$options": "i"}},
			bson.M{"type": 2, "perms": bson.M{"$regex": retiredModuleButtonPermsPattern, "$options": "i"}},
		},
	})
	if err != nil {
		return err
	}
	var seeds []model.Menu
	if err = cur.All(ctx, &seeds); err != nil {
		_ = cur.Close(ctx)
		return err
	}
	_ = cur.Close(ctx)

	collected := make(map[primitive.ObjectID]struct{}, len(seeds))
	frontier := make([]string, 0, len(seeds))
	for _, item := range seeds {
		if isActivePartnerMenu(item) {
			continue
		}
		if _, seen := collected[item.Id]; !seen {
			collected[item.Id] = struct{}{}
			frontier = append(frontier, item.Id.Hex())
		}
	}

	// 向下递归收集已退役菜单子树下的所有子菜单与按钮权限
	for len(frontier) > 0 {
		childCur, findErr := s.MenuModel.Find(ctx, bson.M{"parent_id": bson.M{"$in": frontier}})
		if findErr != nil {
			return findErr
		}
		var children []model.Menu
		if err = childCur.All(ctx, &children); err != nil {
			_ = childCur.Close(ctx)
			return err
		}
		_ = childCur.Close(ctx)

		nextFrontier := make([]string, 0)
		for _, child := range children {
			if isActivePartnerMenu(child) {
				continue
			}
			if _, seen := collected[child.Id]; !seen {
				collected[child.Id] = struct{}{}
				nextFrontier = append(nextFrontier, child.Id.Hex())
			}
		}
		frontier = nextFrontier
	}

	if len(collected) == 0 {
		return nil
	}

	ids := make([]primitive.ObjectID, 0, len(collected))
	for id := range collected {
		ids = append(ids, id)
	}
	if s.RoleMenuModel != nil {
		if _, err = s.RoleMenuModel.DeleteMany(ctx, bson.M{"menu_id": bson.M{"$in": ids}}); err != nil {
			return err
		}
	}
	_, err = s.MenuModel.DeleteMany(ctx, bson.M{"_id": bson.M{"$in": ids}})
	return err
}

func removeRetiredMaterialCategoryFields(ctx context.Context, s *ServiceContext) error {
	if s == nil || s.MaterialModel == nil {
		return nil
	}
	if _, err := s.MaterialModel.UpdateMany(
		ctx,
		bson.M{
			"$or": bson.A{
				bson.M{"category_id": bson.M{"$exists": true}},
				bson.M{"category_name": bson.M{"$exists": true}},
			},
		},
		bson.M{
			"$unset": bson.M{
				"category_id":   "",
				"category_name": "",
			},
		},
	); err != nil {
		return err
	}
	if _, err := s.MaterialModel.Indexes().DropOne(ctx, "idx_material_category_id"); err != nil && !isIgnorableDropIndexError(err) {
		return err
	}
	return nil
}

func isIgnorableDropIndexError(err error) bool {
	if err == nil {
		return true
	}
	var cmdErr mongo.CommandError
	if errors.As(err, &cmdErr) && (cmdErr.Code == 26 || cmdErr.Code == 27) {
		return true
	}
	msg := strings.ToLower(err.Error())
	return strings.Contains(msg, "index not found") || strings.Contains(msg, "ns does not exist")
}

func isActivePartnerMenu(item model.Menu) bool {
	p := strings.TrimSpace(item.Path)
	c := strings.TrimSpace(item.Component)
	perms := strings.TrimSpace(item.Perms)
	return strings.HasPrefix(p, "/business_partner") ||
		strings.Contains(c, "business_partner") ||
		strings.HasPrefix(perms, "business_partner:")
}

func removeRetiredModuleAPIs(ctx context.Context, s *ServiceContext) error {
	if s.ApiModel == nil {
		return nil
	}

	orClauses := bson.A{
		bson.M{"uri": bson.M{"$regex": retiredModuleAPIPrefixPattern}},
	}
	for _, exact := range retiredExactAPIEntries() {
		orClauses = append(orClauses, bson.M{"uri": exact.Uri, "method": exact.Method})
	}
	if _, err := s.ApiModel.DeleteMany(ctx, bson.M{"type": 2, "$or": orClauses}); err != nil {
		return err
	}

	// 仅删除已无任何子接口的退役模块分组，避免误伤管理员自定义复用的分组
	groupCur, err := s.ApiModel.Find(ctx, bson.M{
		"type": 1,
		"name": bson.M{"$in": retiredModuleAPIGroupNames()},
	})
	if err != nil {
		return err
	}
	var groups []model.Api
	if err = groupCur.All(ctx, &groups); err != nil {
		_ = groupCur.Close(ctx)
		return err
	}
	_ = groupCur.Close(ctx)

	for _, group := range groups {
		childCount, cntErr := s.ApiModel.CountDocuments(ctx, bson.M{"parent_id": group.Id.Hex()})
		if cntErr != nil {
			return cntErr
		}
		if childCount == 0 {
			if _, delErr := s.ApiModel.DeleteOne(ctx, bson.M{"_id": group.Id}); delErr != nil && delErr != mongo.ErrNoDocuments {
				return delErr
			}
		}
	}
	return nil
}

// backfillEmptyAPIParentID 仅在已存接口缺少分组（parent_id 为空）时补齐模块分组，
// 不覆盖管理员手工调整过的分组归属。
func backfillEmptyAPIParentID(ctx context.Context, s *ServiceContext, uri, method, parentID string, now int64) error {
	if s.ApiModel == nil || strings.TrimSpace(parentID) == "" {
		return nil
	}
	_, err := s.ApiModel.UpdateMany(
		ctx,
		bson.M{
			"type":   2,
			"uri":    uri,
			"method": method,
			"$or": bson.A{
				bson.M{"parent_id": ""},
				bson.M{"parent_id": bson.M{"$exists": false}},
			},
		},
		bson.M{"$set": bson.M{"parent_id": parentID, "updated_at": now}},
	)
	return err
}

// deleteMenuButtonsByPerms 按权限标识删除退役按钮及其 role_menu 绑定。
func deleteMenuButtonsByPerms(ctx context.Context, s *ServiceContext, perms []string) error {
	if s.MenuModel == nil || len(perms) == 0 {
		return nil
	}
	cur, err := s.MenuModel.Find(ctx, bson.M{
		"type":  2,
		"perms": bson.M{"$in": perms},
	})
	if err != nil {
		return err
	}
	var buttons []model.Menu
	if err = cur.All(ctx, &buttons); err != nil {
		_ = cur.Close(ctx)
		return err
	}
	_ = cur.Close(ctx)

	if len(buttons) == 0 {
		return nil
	}
	ids := make([]primitive.ObjectID, 0, len(buttons))
	for _, btn := range buttons {
		ids = append(ids, btn.Id)
	}
	if s.RoleMenuModel != nil {
		if _, err = s.RoleMenuModel.DeleteMany(ctx, bson.M{"menu_id": bson.M{"$in": ids}}); err != nil {
			return err
		}
	}
	_, err = s.MenuModel.DeleteMany(ctx, bson.M{"_id": bson.M{"$in": ids}})
	return err
}
