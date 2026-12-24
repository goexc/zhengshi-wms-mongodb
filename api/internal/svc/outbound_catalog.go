package svc

import (
	"api/model"
	"context"
	"crypto/sha256"
	"fmt"
	"regexp"
	"strings"
	"time"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
)

const retiredOutboundButtonPermPattern = `^outbound:(?:receipt[-_]?2|order[-_]?2)(?::|$)`

var retiredOutboundButtonPermRe = regexp.MustCompile(retiredOutboundButtonPermPattern)

// EnsureOutboundCatalog 补齐首页与精简两态出库流程的菜单、按钮与 API 目录，
// 统一出库单主菜单（/outbound/receipt）组件指向 /outbound/receipt/index，
// 同时清理重复的“出库单2”（/outbound/receipt2）及已退役的 /outbound/fast、/outbound/order 死菜单与 6 条退役出库接口。
// 严格遵循按确定性 _id 先查后补，不覆盖管理员已自定义的标题、排序或角色授权。
func EnsureOutboundCatalog(s *ServiceContext) error {
	ctx, cancel := context.WithTimeout(context.Background(), 20*time.Second)
	defer cancel()

	now := time.Now().Unix()
	rootID, err := resolveOutboundRootMenuID(ctx, s)
	if err != nil {
		return err
	}

	// 1. 确保首页菜单（/home）存在，承载极速开单工作台入口
	if _, err = ensureOutboundMenu(ctx, s, model.Menu{
		Type:      1,
		Name:      "Home",
		Title:     "首页",
		Path:      "/home",
		ParentId:  rootID,
		SortId:    0,
		Component: "/home/index",
		Perms:     "home",
		Icon:      "HomeFilled",
		Fixed:     true,
	}); err != nil {
		return fmt.Errorf("register home menu: %w", err)
	}

	// 2. 定位或补齐出库管理目录与现行子菜单（出库单管理、出库报表），并统一出库单组件为 /outbound/receipt/index
	outboundParentID, err := resolveOrEnsureOutboundParentMenu(ctx, s, rootID)
	if err != nil {
		return fmt.Errorf("register outbound parent menu: %w", err)
	}

	receiptMenuID, err := resolveOrEnsureOutboundReceiptMenu(ctx, s, outboundParentID, now)
	if err != nil {
		return fmt.Errorf("register outbound receipt menu: %w", err)
	}

	if _, err = ensureOutboundMenu(ctx, s, model.Menu{
		Type:      1,
		Name:      "Outbound_report",
		Title:     "出库报表",
		Path:      "/outbound/report",
		ParentId:  outboundParentID,
		SortId:    2,
		Component: "/outbound/report/index",
		Perms:     "outbound:report",
		Icon:      "DataLine",
	}); err != nil {
		return fmt.Errorf("register outbound report menu: %w", err)
	}

	// 3. 安全退役已物理删除的旧出库子菜单（/outbound/fast、/outbound/order）与重复的“出库单2”（/outbound/receipt2）
	if err = retireLegacyOutboundMenus(ctx, s, receiptMenuID, now); err != nil {
		return fmt.Errorf("retire legacy outbound menus: %w", err)
	}

	// 4. 补齐出库单管理标准按钮权限（首页极速开单与出库单页共用 outbound:order:dispatch）
	for i, btn := range outboundButtonEntries() {
		btn.Type = 2
		btn.ParentId = receiptMenuID
		btn.SortId = int64(i + 1)
		if _, err = ensureOutboundMenu(ctx, s, btn); err != nil {
			return fmt.Errorf("register outbound button %s: %w", btn.Perms, err)
		}
	}
	// 4.1 退役旧 7 态出库按钮与“出库单2”残留按钮权限，并将旧 outbound:order:add 角色授权平滑合并至 outbound:order:dispatch
	if err = retireLegacyOutboundButtons(ctx, s, now); err != nil {
		return fmt.Errorf("retire legacy outbound buttons: %w", err)
	}

	// 5. 补齐现行出库 API 目录，并清理 6 条已物理删除的退役接口
	apiGroupID, err := ensureOutboundAPIGroup(ctx, s, now)
	if err != nil {
		return fmt.Errorf("register outbound API group: %w", err)
	}
	for i, entry := range outboundAPIEntries() {
		entry.Id = outboundCatalogID("api:" + entry.Method + ":" + entry.Uri)
		entry.Type = 2
		entry.SortId = int64(i + 1)
		entry.ParentId = apiGroupID
		entry.CreatedAt = now
		_, err = s.ApiModel.UpdateOne(
			ctx,
			bson.M{"uri": entry.Uri, "method": entry.Method},
			bson.M{"$setOnInsert": entry},
			options.Update().SetUpsert(true),
		)
		if err != nil && !mongo.IsDuplicateKeyError(err) {
			return fmt.Errorf("register outbound API %s %s: %w", entry.Method, entry.Uri, err)
		}
		if err = backfillEmptyAPIParentID(ctx, s, entry.Uri, entry.Method, apiGroupID, now); err != nil {
			return fmt.Errorf("backfill outbound API group %s %s: %w", entry.Method, entry.Uri, err)
		}
	}
	if err = removeRetiredOutboundAPIs(ctx, s); err != nil {
		return fmt.Errorf("remove retired outbound APIs: %w", err)
	}

	return nil
}

func outboundCatalogID(key string) primitive.ObjectID {
	sum := sha256.Sum256([]byte("zhengshi:outbound-catalog:v1:" + key))
	var id primitive.ObjectID
	copy(id[:], sum[:12])
	return id
}

func resolveOutboundRootMenuID(ctx context.Context, s *ServiceContext) (string, error) {
	var rootMenu model.Menu
	err := s.MenuModel.FindOne(ctx, bson.M{"type": 1, "parent_id": "", "path": "", "hidden": true}).Decode(&rootMenu)
	if err == nil {
		return rootMenu.Id.Hex(), nil
	}
	if err == mongo.ErrNoDocuments {
		return "", nil
	}
	return "", err
}

func resolveOrEnsureOutboundParentMenu(ctx context.Context, s *ServiceContext, rootID string) (string, error) {
	var existing model.Menu
	for _, filter := range []bson.M{
		{"type": 1, "path": "/outbound"},
		{"type": 1, "perms": "outbound"},
	} {
		err := s.MenuModel.FindOne(ctx, filter).Decode(&existing)
		if err == nil {
			return existing.Id.Hex(), nil
		}
		if err != mongo.ErrNoDocuments {
			return "", err
		}
	}
	return ensureOutboundMenu(ctx, s, model.Menu{
		Type:     1,
		Name:     "Outbound",
		Title:    "出库管理",
		Path:     "/outbound",
		ParentId: rootID,
		SortId:   40,
		Perms:    "outbound",
		Icon:     "Van",
	})
}

func resolveOrEnsureOutboundReceiptMenu(ctx context.Context, s *ServiceContext, parentID string, now int64) (string, error) {
	var existing model.Menu
	err := s.MenuModel.FindOne(ctx, bson.M{"type": 1, "path": "/outbound/receipt"}).Decode(&existing)
	if err == nil {
		if needsCanonicalOutboundReceiptComponent(existing.Component) {
			if _, updErr := s.MenuModel.UpdateOne(
				ctx,
				bson.M{"_id": existing.Id},
				bson.M{"$set": bson.M{"component": "/outbound/receipt/index", "updated_at": now}},
			); updErr != nil {
				return "", updErr
			}
		}
		return existing.Id.Hex(), nil
	}
	if err != mongo.ErrNoDocuments {
		return "", err
	}

	return ensureOutboundMenu(ctx, s, model.Menu{
		Type:      1,
		Name:      "Outbound_receipt",
		Title:     "出库单管理",
		Path:      "/outbound/receipt",
		ParentId:  parentID,
		SortId:    1,
		Component: "/outbound/receipt/index",
		Perms:     "outbound:order",
		Icon:      "Document",
	})
}

func retireLegacyOutboundMenus(ctx context.Context, s *ServiceContext, receiptMenuID string, now int64) error {
	receiptMenuObjID, parseReceiptErr := primitive.ObjectIDFromHex(strings.TrimSpace(receiptMenuID))
	cur, err := s.MenuModel.Find(ctx, bson.M{
		"type": 1,
		"$or": bson.A{
			bson.M{"path": bson.M{"$in": retiredOutboundMenuPaths()}},
			bson.M{"component": bson.M{"$in": retiredOutboundMenuComponents()}},
			bson.M{"component": bson.M{"$in": allOutboundReceiptComponents()}},
			bson.M{"title": "出库单2"},
			bson.M{"name": bson.M{"$in": duplicateOutboundReceiptMenuNames()}},
		},
	})
	if err != nil {
		return err
	}
	var retiredMenus []model.Menu
	if err = cur.All(ctx, &retiredMenus); err != nil {
		_ = cur.Close(ctx)
		return err
	}
	_ = cur.Close(ctx)

	activeBtnSet := activeOutboundButtonPermSet()

	for _, legacy := range retiredMenus {
		legacyIDHex := legacy.Id.Hex()
		if legacyIDHex == receiptMenuID {
			continue
		}
		isDuplicateReceipt := isDuplicateOutboundReceiptMenu(legacy)

		// 处理挂在旧出库菜单或重复“出库单2”菜单下的 type=2 按钮：
		// - 退役按钮及“出库单2”专属权限直接连同 role_menu 删除；
		// - 若挂有标准有效出库按钮权限，则平滑合并或迁移至现行出库单管理菜单，避免丢失角色授权。
		btnCur, err := s.MenuModel.Find(ctx, bson.M{"type": 2, "parent_id": legacyIDHex})
		if err != nil {
			return err
		}
		var buttons []model.Menu
		if err = btnCur.All(ctx, &buttons); err != nil {
			_ = btnCur.Close(ctx)
			return err
		}
		_ = btnCur.Close(ctx)

		for _, btn := range buttons {
			perms := strings.TrimSpace(btn.Perms)
			_, isActiveStd := activeBtnSet[perms]
			if isRetiredOutboundButtonPerm(perms) || (isDuplicateReceipt && !isActiveStd) {
				if s.RoleMenuModel != nil {
					if _, delErr := s.RoleMenuModel.DeleteMany(ctx, bson.M{"menu_id": btn.Id}); delErr != nil {
						return delErr
					}
				}
				if _, delErr := s.MenuModel.DeleteOne(ctx, bson.M{"_id": btn.Id}); delErr != nil {
					return delErr
				}
				continue
			}
			if perms != "" {
				var target model.Menu
				findErr := s.MenuModel.FindOne(ctx, bson.M{
					"type":      2,
					"parent_id": receiptMenuID,
					"perms":     perms,
				}).Decode(&target)
				if findErr == nil && target.Id != btn.Id {
					if mergeErr := mergeRoleMenuBindings(ctx, s, btn.Id, target.Id, now); mergeErr != nil {
						return mergeErr
					}
					if _, delErr := s.MenuModel.DeleteOne(ctx, bson.M{"_id": btn.Id}); delErr != nil {
						return delErr
					}
					continue
				} else if findErr != nil && findErr != mongo.ErrNoDocuments {
					return findErr
				}
			}
			if _, updErr := s.MenuModel.UpdateOne(
				ctx,
				bson.M{"_id": btn.Id},
				bson.M{"$set": bson.M{"parent_id": receiptMenuID, "updated_at": now}},
			); updErr != nil {
				return updErr
			}
		}

		remainingSubMenus, err := s.MenuModel.CountDocuments(ctx, bson.M{"type": 1, "parent_id": legacyIDHex})
		if err != nil {
			return err
		}
		if remainingSubMenus > 0 {
			if _, err = s.MenuModel.UpdateOne(
				ctx,
				bson.M{"_id": legacy.Id},
				bson.M{"$set": bson.M{"hidden": true, "updated_at": now}},
			); err != nil {
				return err
			}
			continue
		}

		if s.RoleMenuModel != nil {
			if isDuplicateReceipt && parseReceiptErr == nil {
				if err = mergeRoleMenuBindings(ctx, s, legacy.Id, receiptMenuObjID, now); err != nil {
					return err
				}
			} else {
				if _, err = s.RoleMenuModel.DeleteMany(ctx, bson.M{"menu_id": legacy.Id}); err != nil {
					return err
				}
			}
		}
		if _, err = s.MenuModel.DeleteOne(ctx, bson.M{"_id": legacy.Id}); err != nil {
			return err
		}
	}

	return nil
}

func mergeRoleMenuBindings(ctx context.Context, s *ServiceContext, fromMenuID, toMenuID primitive.ObjectID, now int64) error {
	if s.RoleMenuModel == nil {
		return nil
	}
	cur, err := s.RoleMenuModel.Find(ctx, bson.M{"menu_id": fromMenuID})
	if err != nil {
		return err
	}
	var bindings []model.RoleMenu
	if err = cur.All(ctx, &bindings); err != nil {
		_ = cur.Close(ctx)
		return err
	}
	_ = cur.Close(ctx)

	for _, rm := range bindings {
		count, err := s.RoleMenuModel.CountDocuments(ctx, bson.M{"role_id": rm.RoleId, "menu_id": toMenuID})
		if err != nil {
			return err
		}
		if count == 0 {
			if _, err = s.RoleMenuModel.InsertOne(ctx, model.RoleMenu{
				RoleId:    rm.RoleId,
				MenuId:    toMenuID,
				CreatedAt: now,
			}); err != nil && !mongo.IsDuplicateKeyError(err) {
				return err
			}
		}
	}
	_, err = s.RoleMenuModel.DeleteMany(ctx, bson.M{"menu_id": fromMenuID})
	return err
}

func ensureOutboundMenu(ctx context.Context, s *ServiceContext, menu model.Menu) (string, error) {
	menu.Id = outboundCatalogID("menu:" + menu.Perms)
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

func ensureOutboundAPIGroup(ctx context.Context, s *ServiceContext, now int64) (string, error) {
	// 优先复用现有出库接口所在的分组，避免在接口管理中出现重复的“出库管理”分组
	var existingOutboundAPI model.Api
	if err := s.ApiModel.FindOne(ctx, bson.M{"type": 2, "uri": "/outbound/page", "method": "GET"}).Decode(&existingOutboundAPI); err == nil {
		if pid := strings.TrimSpace(existingOutboundAPI.ParentId); pid != "" {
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
		Id:        outboundCatalogID("api-group:outbound"),
		Type:      1,
		SortId:    40,
		ParentId:  "",
		Name:      "出库管理",
		Remark:    "出库极速开单、签收、财务核价与对账汇总接口",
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

func retireLegacyOutboundButtons(ctx context.Context, s *ServiceContext, now int64) error {
	if err := deleteMenuButtonsByPerms(ctx, s, retiredOutboundButtonPerms()); err != nil {
		return err
	}
	if err := deleteMenuButtonsByPermRegex(ctx, s, retiredOutboundButtonPermPattern); err != nil {
		return err
	}

	// 将历史建单权限 outbound:order:add 的角色绑定平滑并入 outbound:order:dispatch 后清理旧按钮
	var dispatchBtn model.Menu
	err := s.MenuModel.FindOne(ctx, bson.M{"type": 2, "perms": "outbound:order:dispatch"}).Decode(&dispatchBtn)
	if err == mongo.ErrNoDocuments {
		return nil
	}
	if err != nil {
		return err
	}

	cur, err := s.MenuModel.Find(ctx, bson.M{"type": 2, "perms": "outbound:order:add"})
	if err != nil {
		return err
	}
	var legacyAddBtns []model.Menu
	if err = cur.All(ctx, &legacyAddBtns); err != nil {
		_ = cur.Close(ctx)
		return err
	}
	_ = cur.Close(ctx)

	for _, legacyBtn := range legacyAddBtns {
		if legacyBtn.Id == dispatchBtn.Id {
			continue
		}
		if err = mergeRoleMenuBindings(ctx, s, legacyBtn.Id, dispatchBtn.Id, now); err != nil {
			return err
		}
		if _, err = s.MenuModel.DeleteOne(ctx, bson.M{"_id": legacyBtn.Id}); err != nil {
			return err
		}
	}
	return nil
}

func deleteMenuButtonsByPermRegex(ctx context.Context, s *ServiceContext, pattern string) error {
	if s.MenuModel == nil || strings.TrimSpace(pattern) == "" {
		return nil
	}
	cur, err := s.MenuModel.Find(ctx, bson.M{
		"type":  2,
		"perms": bson.M{"$regex": pattern, "$options": "i"},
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

func retiredOutboundButtonPerms() []string {
	return []string{
		"outbound:order:confirm",
		"outbound:order:pick",
		"outbound:order:pack",
		"outbound:order:weigh",
		"outbound:order:departure",
	}
}

func activeOutboundButtonPermSet() map[string]struct{} {
	entries := outboundButtonEntries()
	set := make(map[string]struct{}, len(entries)+1)
	for _, btn := range entries {
		set[strings.TrimSpace(btn.Perms)] = struct{}{}
	}
	// 兼容旧版建单权限，后续步骤会平滑合并至 outbound:order:dispatch 并删除
	set["outbound:order:add"] = struct{}{}
	return set
}

func isRetiredOutboundButtonPerm(perms string) bool {
	trimmed := strings.TrimSpace(perms)
	if trimmed == "" {
		return false
	}
	for _, retired := range retiredOutboundButtonPerms() {
		if trimmed == retired {
			return true
		}
	}
	return retiredOutboundButtonPermRe.MatchString(strings.ToLower(trimmed))
}

func removeRetiredOutboundAPIs(ctx context.Context, s *ServiceContext) error {
	retired := retiredOutboundAPIEntries()
	orClauses := make(bson.A, 0, len(retired))
	for _, item := range retired {
		orClauses = append(orClauses, bson.M{"uri": item.Uri, "method": item.Method})
	}
	if len(orClauses) == 0 {
		return nil
	}
	_, err := s.ApiModel.DeleteMany(ctx, bson.M{"type": 2, "$or": orClauses})
	return err
}

func legacyOutboundReceiptComponents() []string {
	return []string{
		"/outbound/receipt/index2",
		"/outbound/receipt/index2.vue",
		"outbound/receipt/index2",
		"outbound/receipt/index2.vue",
		"/src/views/outbound/receipt/index2",
		"/src/views/outbound/receipt/index2.vue",
		"/outbound/receipt/index.vue",
		"outbound/receipt/index",
		"outbound/receipt/index.vue",
		"/src/views/outbound/receipt/index",
		"/src/views/outbound/receipt/index.vue",
	}
}

func allOutboundReceiptComponents() []string {
	return append([]string{"/outbound/receipt/index"}, legacyOutboundReceiptComponents()...)
}

func needsCanonicalOutboundReceiptComponent(component string) bool {
	trimmed := strings.TrimSpace(component)
	if trimmed == "" {
		return true
	}
	for _, legacy := range legacyOutboundReceiptComponents() {
		if trimmed == legacy {
			return true
		}
	}
	return false
}

func duplicateOutboundReceiptMenuPaths() []string {
	return []string{
		"/outbound/receipt2",
		"/outbound/receipt_2",
		"/outbound/receipt-2",
		"/outbound/order2",
	}
}

func duplicateOutboundReceiptMenuNames() []string {
	return []string{
		"出库单2",
		"Outbound_receipt2",
		"OutboundReceipt2",
	}
}

func isDuplicateOutboundReceiptMenu(menu model.Menu) bool {
	p := strings.TrimSpace(menu.Path)
	for _, dupPath := range duplicateOutboundReceiptMenuPaths() {
		if strings.EqualFold(p, dupPath) {
			return true
		}
	}
	title := strings.TrimSpace(menu.Title)
	name := strings.TrimSpace(menu.Name)
	if title == "出库单2" {
		return true
	}
	for _, dupName := range duplicateOutboundReceiptMenuNames() {
		if strings.EqualFold(name, dupName) {
			return true
		}
	}
	comp := strings.TrimSpace(menu.Component)
	for _, receiptComp := range allOutboundReceiptComponents() {
		if comp == receiptComp {
			return true
		}
	}
	return false
}

func retiredOutboundMenuPaths() []string {
	return append([]string{
		"/outbound/fast",
		"/outbound/order",
	}, duplicateOutboundReceiptMenuPaths()...)
}

func retiredOutboundMenuComponents() []string {
	return []string{
		"/outbound/fast/index",
		"/outbound/fast/index.vue",
		"outbound/fast/index",
		"outbound/fast/index.vue",
		"/outbound/order/index",
		"/outbound/order/index.vue",
		"outbound/order/index",
		"outbound/order/index.vue",
	}
}

func outboundButtonEntries() []model.Menu {
	return []model.Menu{
		{Name: "查询", Title: "查询出库单", Icon: "Search", Perms: "outbound:order:list", Remark: "查询出库单列表、打印送货单与扫码查单"},
		{Name: "极速开单", Title: "极速开单", Icon: "DocumentAdd", Perms: "outbound:order:dispatch", Remark: "首页与出库单页极速开单及修改未签收单据"},
		{Name: "签收", Title: "办理签收", Icon: "Finished", Perms: "outbound:order:receipt", Remark: "现场签收、上传签字回单及修改未签收单据"},
		{Name: "核价入账", Title: "财务核价入账", Icon: "Check", Perms: "outbound:order:finance_approve", Remark: "财务左图右表核价入账与退回重签"},
		{Name: "查看单价", Title: "查看单价与金额", Icon: "Money", Perms: "outbound:price:view", Remark: "在出库单页面展示物料单价、金额与计税方式"},
		{Name: "调价修正", Title: "调价与原单修正", Icon: "Edit", Perms: "outbound:order:revise", Remark: "已签收出库单调价、原单修正与锁定/解锁"},
		{Name: "极速签收", Title: "极速签收（纸单补录）", Icon: "Promotion", Perms: "outbound:order:fast", Remark: "过渡期手写纸单补录（一步直达已签收并记应收）"},
		{Name: "删除", Title: "删除出库单", Icon: "Delete", Perms: "outbound:order:delete", Remark: "预览影响并删除未锁定出库单"},
	}
}

func outboundAPIEntries() []model.Api {
	return []model.Api{
		{Name: "出库单分页查询", Uri: "/outbound/page", Method: "GET"},
		{Name: "出库单分页含明细", Uri: "/outbound/page2", Method: "GET"},
		{Name: "出库单物料明细查询", Uri: "/outbound/materials", Method: "GET"},
		{Name: "出库-极速开单", Uri: "/outbound/dispatch", Method: "POST"},
		{Name: "出库-修改未签收单据", Uri: "/outbound/dispatch", Method: "PATCH"},
		{Name: "出库-办理签收", Uri: "/outbound/receipt", Method: "PATCH"},
		{Name: "出库-财务核价入账", Uri: "/outbound/finance-approve", Method: "POST"},
		{Name: "出库-财务退回重签", Uri: "/outbound/finance-reject", Method: "POST"},
		{Name: "出库-修改物料单价", Uri: "/outbound/revise", Method: "PATCH"},
		{Name: "出库-原单修正", Uri: "/outbound/correct", Method: "PATCH"},
		{Name: "出库-锁定/解锁", Uri: "/outbound/lock", Method: "PATCH"},
		{Name: "出库-极速签收", Uri: "/outbound/fast_departure", Method: "POST"},
		{Name: "出库-删除出库单", Uri: "/outbound", Method: "DELETE"},
		{Name: "出库-对账汇总报表", Uri: "/outbound/summary", Method: "GET"},
	}
}

func retiredOutboundAPIEntries() []model.Api {
	return []model.Api{
		{Uri: "/outbound", Method: "POST"},
		{Uri: "/outbound/confirm", Method: "PATCH"},
		{Uri: "/outbound/pick", Method: "PATCH"},
		{Uri: "/outbound/pack", Method: "PATCH"},
		{Uri: "/outbound/weigh", Method: "PATCH"},
		{Uri: "/outbound/departure", Method: "PATCH"},
	}
}
