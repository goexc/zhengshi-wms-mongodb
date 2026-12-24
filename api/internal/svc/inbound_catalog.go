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

// EnsureInboundCatalog 补齐精简入库流程（仓管一步无价录单 + 财务核价入账/调价/修正/锁定/安全删除/报表）
// 所需的菜单、按钮权限与 API 目录，并清理退役的审核与分批收货接口条目。
// 遵循按确定性 _id 先查后补，不覆盖管理员已自定义的标题、排序或角色授权。
func EnsureInboundCatalog(s *ServiceContext) error {
	ctx, cancel := context.WithTimeout(context.Background(), 20*time.Second)
	defer cancel()

	now := time.Now().Unix()
	rootID, err := resolveOutboundRootMenuID(ctx, s)
	if err != nil {
		return err
	}

	inboundParentID, err := resolveOrEnsureInboundParentMenu(ctx, s, rootID)
	if err != nil {
		return fmt.Errorf("register inbound parent menu: %w", err)
	}

	receiptMenuID, err := resolveOrEnsureInboundReceiptMenu(ctx, s, inboundParentID)
	if err != nil {
		return fmt.Errorf("register inbound receipt menu: %w", err)
	}

	if _, err = ensureInboundMenu(ctx, s, model.Menu{
		Type:      1,
		Name:      "Inbound_report",
		Title:     "入库报表",
		Path:      "/inbound/report",
		ParentId:  inboundParentID,
		SortId:    2,
		Component: "/inbound/report/index",
		Perms:     "inbound:report",
		Icon:      "DataLine",
	}); err != nil {
		return fmt.Errorf("register inbound report menu: %w", err)
	}

	for i, btn := range inboundButtonEntries() {
		btn.Type = 2
		btn.ParentId = receiptMenuID
		btn.SortId = int64(i + 1)
		if _, err = ensureInboundMenu(ctx, s, btn); err != nil {
			return fmt.Errorf("register inbound button %s: %w", btn.Perms, err)
		}
	}
	if err = deleteMenuButtonsByPerms(ctx, s, retiredInboundButtonPerms()); err != nil {
		return fmt.Errorf("retire legacy inbound buttons: %w", err)
	}

	apiGroupID, err := ensureInboundAPIGroup(ctx, s, now)
	if err != nil {
		return fmt.Errorf("register inbound API group: %w", err)
	}
	for i, entry := range inboundAPIEntries() {
		entry.Id = inboundCatalogID("api:" + entry.Method + ":" + entry.Uri)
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
			return fmt.Errorf("register inbound API %s %s: %w", entry.Method, entry.Uri, err)
		}
		if err = backfillEmptyAPIParentID(ctx, s, entry.Uri, entry.Method, apiGroupID, now); err != nil {
			return fmt.Errorf("backfill inbound API group %s %s: %w", entry.Method, entry.Uri, err)
		}
	}
	if err = removeRetiredInboundAPIs(ctx, s); err != nil {
		return fmt.Errorf("remove retired inbound APIs: %w", err)
	}

	return nil
}

func inboundCatalogID(key string) primitive.ObjectID {
	sum := sha256.Sum256([]byte("zhengshi:inbound-catalog:v1:" + key))
	var id primitive.ObjectID
	copy(id[:], sum[:12])
	return id
}

func resolveOrEnsureInboundParentMenu(ctx context.Context, s *ServiceContext, rootID string) (string, error) {
	var existing model.Menu
	for _, filter := range []bson.M{
		{"type": 1, "path": "/inbound"},
		{"type": 1, "perms": "inbound"},
	} {
		err := s.MenuModel.FindOne(ctx, filter).Decode(&existing)
		if err == nil {
			return existing.Id.Hex(), nil
		}
		if err != mongo.ErrNoDocuments {
			return "", err
		}
	}
	return ensureInboundMenu(ctx, s, model.Menu{
		Type:     1,
		Name:     "Inbound",
		Title:    "入库管理",
		Path:     "/inbound",
		ParentId: rootID,
		SortId:   35,
		Perms:    "inbound",
		Icon:     "Box",
	})
}

func resolveOrEnsureInboundReceiptMenu(ctx context.Context, s *ServiceContext, parentID string) (string, error) {
	var existing model.Menu
	for _, filter := range []bson.M{
		{"type": 1, "path": "/inbound/receipt"},
		{"type": 1, "component": "/inbound/receipt/index"},
	} {
		err := s.MenuModel.FindOne(ctx, filter).Decode(&existing)
		if err == nil {
			return existing.Id.Hex(), nil
		}
		if err != mongo.ErrNoDocuments {
			return "", err
		}
	}
	return ensureInboundMenu(ctx, s, model.Menu{
		Type:      1,
		Name:      "Inbound_receipt",
		Title:     "入库单管理",
		Path:      "/inbound/receipt",
		ParentId:  parentID,
		SortId:    1,
		Component: "/inbound/receipt/index",
		Perms:     "inbound:receipt",
		Icon:      "Document",
	})
}

func ensureInboundMenu(ctx context.Context, s *ServiceContext, menu model.Menu) (string, error) {
	menu.Id = inboundCatalogID("menu:" + menu.Perms)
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

func ensureInboundAPIGroup(ctx context.Context, s *ServiceContext, now int64) (string, error) {
	var existingInboundAPI model.Api
	if err := s.ApiModel.FindOne(ctx, bson.M{"type": 2, "uri": "/inbound/receipt", "method": "GET"}).Decode(&existingInboundAPI); err == nil {
		if pid := strings.TrimSpace(existingInboundAPI.ParentId); pid != "" {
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
		Id:        inboundCatalogID("api-group:inbound"),
		Type:      1,
		SortId:    35,
		ParentId:  "",
		Name:      "入库管理",
		Remark:    "入库一步录单、财务核价入账、应付联动与对账报表接口",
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

func removeRetiredInboundAPIs(ctx context.Context, s *ServiceContext) error {
	retired := retiredInboundAPIEntries()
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

func inboundButtonEntries() []model.Menu {
	return []model.Menu{
		{Name: "查询", Title: "查询入库单", Icon: "Search", Perms: "inbound:receipt:list", Remark: "查询入库单列表与入库报表"},
		{Name: "入库录单", Title: "仓库一步入库", Icon: "DocumentAdd", Perms: "inbound:receipt:add", Remark: "仓库现场无价一步入库（可上传送货单照片）"},
		{Name: "修改", Title: "修改未核价单据", Icon: "Edit", Perms: "inbound:receipt:edit", Remark: "修改尚未财务核验的入库单"},
		{Name: "核价入账", Title: "财务核价入账", Icon: "Check", Perms: "inbound:receipt:finance_approve", Remark: "财务左图右表核价入账（联动供应商应付/客户退货冲减）与退回修改"},
		{Name: "查看单价", Title: "查看单价与金额", Icon: "Money", Perms: "inbound:price:view", Remark: "在入库单页面展示物料单价、金额与计税方式"},
		{Name: "调价修正", Title: "调价与原单修正", Icon: "EditPen", Perms: "inbound:receipt:revise", Remark: "已核验入库单调价、原单修正与锁定/解锁"},
		{Name: "一步补录", Title: "财务一步录单", Icon: "Promotion", Perms: "inbound:receipt:fast", Remark: "财务带价一步录单直达已核验并入账"},
		{Name: "历史批次", Title: "查看历史批次", Icon: "List", Perms: "inbound:receipt:record", Remark: "只读查看历史分批入库老单记录"},
		{Name: "删除", Title: "删除入库单", Icon: "Delete", Perms: "inbound:receipt:delete", Remark: "预览影响并删除未锁定入库单"},
	}
}

func inboundAPIEntries() []model.Api {
	return []model.Api{
		{Name: "入库单分页查询", Uri: "/inbound/receipt", Method: "GET"},
		{Name: "入库-仓库一步入库", Uri: "/inbound/receipt", Method: "POST"},
		{Name: "入库-修改未核价单据", Uri: "/inbound/receipt", Method: "PUT"},
		{Name: "入库-财务一步带价录单", Uri: "/inbound/receipt/fast", Method: "POST"},
		{Name: "入库-财务核价入账", Uri: "/inbound/receipt/finance-approve", Method: "POST"},
		{Name: "入库-财务退回待修改", Uri: "/inbound/receipt/finance-reject", Method: "POST"},
		{Name: "入库-调价与计税修正", Uri: "/inbound/receipt/revise", Method: "PATCH"},
		{Name: "入库-原单修正", Uri: "/inbound/receipt/correct", Method: "PATCH"},
		{Name: "入库-锁定/解锁", Uri: "/inbound/receipt/lock", Method: "PATCH"},
		{Name: "入库-安全删除", Uri: "/inbound/receipt", Method: "DELETE"},
		{Name: "入库-历史批次记录（只读）", Uri: "/inbound/receipt/receive", Method: "GET"},
		{Name: "入库-对账汇总报表", Uri: "/inbound/receipt/summary", Method: "GET"},
	}
}

func retiredInboundButtonPerms() []string {
	return []string{
		"inbound:receipt:check",
		"inbound:receipt:receive",
		"inbound:receipt:material",
	}
}

func retiredInboundAPIEntries() []model.Api {
	return []model.Api{
		{Uri: "/inbound/receipt/check", Method: "PATCH"},
		{Uri: "/inbound/receipt/receive", Method: "POST"},
		{Uri: "/inbound/receipt/material", Method: "PATCH"},
		{Uri: "/inbound/receipt/list", Method: "GET"},
	}
}
