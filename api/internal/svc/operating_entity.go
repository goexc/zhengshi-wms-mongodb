package svc

import (
	"api/model"
	"api/pkg/code"
	"context"
	"crypto/sha256"
	"fmt"
	"net/http"
	"strings"
	"time"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
)

// OperatingEntitySnapshot 是业务单据、票据和伙伴档案中使用的轻量主体快照。
type OperatingEntitySnapshot struct {
	Id        string
	Name      string
	ShortName string
}

// EnsureOperatingEntityIndexes 创建 operating_entity 集合的索引。
func EnsureOperatingEntityIndexes(ctx context.Context, s *ServiceContext) error {
	if s == nil || s.OperatingEntityModel == nil {
		return nil
	}
	if ctx == nil {
		ctx = context.Background()
	}
	idxOpt := options.CreateIndexes().SetMaxTime(10 * time.Second)
	indexes := []mongo.IndexModel{
		{
			Keys: bson.D{{Key: "name_fingerprint", Value: 1}},
			Options: options.Index().
				SetUnique(true).
				SetName("uniq_operating_entity_name_fingerprint").
				SetPartialFilterExpression(bson.M{
					"is_deleted":       false,
					"name_fingerprint": bson.M{"$gt": ""},
				}),
		},
		{
			Keys: bson.D{{Key: "code", Value: 1}},
			Options: options.Index().
				SetUnique(true).
				SetName("uniq_operating_entity_code").
				SetPartialFilterExpression(bson.M{
					"is_deleted": false,
					"code":       bson.M{"$gt": ""},
				}),
		},
		{
			Keys: bson.D{{Key: "unified_social_credit_identifier", Value: 1}},
			Options: options.Index().
				SetUnique(true).
				SetName("uniq_operating_entity_usci").
				SetPartialFilterExpression(bson.M{
					"is_deleted":                       false,
					"unified_social_credit_identifier": bson.M{"$gt": ""},
				}),
		},
		{
			Keys: bson.D{
				{Key: "is_deleted", Value: 1},
				{Key: "status", Value: 1},
				{Key: "is_default", Value: -1},
				{Key: "sort_id", Value: 1},
				{Key: "created_at", Value: 1},
			},
			Options: options.Index().SetName("idx_operating_entity_status_sort"),
		},
	}
	_, err := s.OperatingEntityModel.Indexes().CreateMany(ctx, indexes, idxOpt)
	return err
}

func defaultSeedOperatingEntityID() primitive.ObjectID {
	sum := sha256.Sum256([]byte("zhengshi:operating-entity:seed-default:v1"))
	var id primitive.ObjectID
	copy(id[:], sum[:12])
	return id
}

// EnsureDefaultOperatingEntity 在 operating_entity 为空时，从现有 company（或顶级部门）自动初始化 1 条默认经营主体，
// 保证老系统平滑升级、送货单抬头和新建伙伴默认主体开箱可用。
func EnsureDefaultOperatingEntity(ctx context.Context, s *ServiceContext) error {
	if s == nil || s.OperatingEntityModel == nil {
		return nil
	}
	if ctx == nil {
		ctx = context.Background()
	}
	count, err := s.OperatingEntityModel.CountDocuments(ctx, bson.M{"is_deleted": false})
	if err != nil {
		return err
	}
	if count > 0 {
		return nil
	}

	var seed model.OperatingEntity
	var found bool
	if s.CompanyModel != nil {
		var comp model.Company
		if idHex := strings.TrimSpace(s.Config.Ids.Company); idHex != "" {
			if id, idErr := primitive.ObjectIDFromHex(idHex); idErr == nil {
				if findErr := s.CompanyModel.FindOne(ctx, bson.M{"_id": id}).Decode(&comp); findErr == nil && strings.TrimSpace(comp.Name) != "" {
					found = true
				}
			}
		}
		if !found {
			if findErr := s.CompanyModel.FindOne(ctx, bson.M{"name": bson.M{"$exists": true, "$ne": ""}}).Decode(&comp); findErr == nil && strings.TrimSpace(comp.Name) != "" {
				found = true
			}
		}
		if found {
			seed.Name = strings.TrimSpace(comp.Name)
			seed.Address = strings.TrimSpace(comp.Address)
			seed.Contact = strings.TrimSpace(comp.Contact)
			seed.LegalRepresentative = strings.TrimSpace(comp.LegalRepresentative)
			seed.UnifiedSocialCreditIdentifier = strings.TrimSpace(comp.UnifiedSocialCreditIdentifier)
		}
	}
	if !found && s.DepartmentModel != nil {
		name := resolveCompanyNameFromDepartment(ctx, s)
		if name != "" {
			seed.Name = name
			found = true
		}
	}
	if !found || seed.Name == "" {
		return nil
	}

	now := time.Now().Unix()
	seed.Id = defaultSeedOperatingEntityID()
	seed.Code = "OE-001"
	seed.ShortName = seed.Name
	seed.TaxpayerType = code.TaxpayerTypeGeneral
	seed.IsDefault = true
	seed.Status = code.OperatingEntityStatusActive
	seed.SortId = 1
	seed.Remark = "由系统初始化企业信息自动同步"
	seed.IsDeleted = false
	seed.NameFingerprint = code.OperatingEntityNameFingerprint(seed.Name)
	seed.CreatorName = "系统初始化"
	seed.CreatedAt = now
	seed.UpdatedAt = now

	_, err = s.OperatingEntityModel.UpdateOne(
		ctx,
		bson.M{"_id": seed.Id},
		bson.M{"$setOnInsert": seed},
		options.Update().SetUpsert(true),
	)
	if err != nil && !mongo.IsDuplicateKeyError(err) {
		return fmt.Errorf("seed default operating entity: %w", err)
	}
	return nil
}

// ResolveDefaultOperatingEntity 查找当前默认启用的经营主体（缺省回退排序最靠前的启用主体）。
func ResolveDefaultOperatingEntity(ctx context.Context, s *ServiceContext) (OperatingEntitySnapshot, error) {
	if s == nil || s.OperatingEntityModel == nil {
		return OperatingEntitySnapshot{}, nil
	}
	if ctx == nil {
		ctx = context.Background()
	}
	var entity model.OperatingEntity
	findOpts := options.FindOne().SetSort(bson.D{
		{Key: "is_default", Value: -1},
		{Key: "sort_id", Value: 1},
		{Key: "created_at", Value: 1},
	})
	err := s.OperatingEntityModel.FindOne(ctx, bson.M{
		"is_deleted": false,
		"status":     code.OperatingEntityStatusActive,
	}, findOpts).Decode(&entity)
	if err == mongo.ErrNoDocuments {
		return OperatingEntitySnapshot{}, nil
	}
	if err != nil {
		return OperatingEntitySnapshot{}, err
	}
	return OperatingEntitySnapshot{
		Id:        entity.Id.Hex(),
		Name:      strings.TrimSpace(entity.Name),
		ShortName: strings.TrimSpace(entity.ShortName),
	}, nil
}

// ResolveOperatingEntityByID 按 hex ID 查询未删除经营主体。
func ResolveOperatingEntityByID(ctx context.Context, s *ServiceContext, idHex string) (*model.OperatingEntity, int, string) {
	trimmed := strings.TrimSpace(idHex)
	if trimmed == "" {
		return nil, http.StatusOK, ""
	}
	if s == nil || s.OperatingEntityModel == nil {
		return nil, http.StatusBadRequest, "经营主体模块未初始化"
	}
	oid, err := primitive.ObjectIDFromHex(trimmed)
	if err != nil {
		return nil, http.StatusBadRequest, "我方交易主体 ID 格式错误"
	}
	if ctx == nil {
		ctx = context.Background()
	}
	var entity model.OperatingEntity
	err = s.OperatingEntityModel.FindOne(ctx, bson.M{
		"_id":        oid,
		"is_deleted": false,
	}).Decode(&entity)
	if err == mongo.ErrNoDocuments {
		return nil, http.StatusBadRequest, "所选我方交易主体不存在或已删除"
	}
	if err != nil {
		return nil, http.StatusInternalServerError, "查询我方交易主体失败"
	}
	return &entity, http.StatusOK, ""
}

// ResolvePartnerOperatingEntity 校验并解析往来伙伴（客户/供应商/承运商）的我方交易主体绑定。
// 编辑场景若保留原已停用主体 ID 不变则放行；新建或切换到停用主体时拦截。
func ResolvePartnerOperatingEntity(ctx context.Context, s *ServiceContext, requestedID, existingID string) (OperatingEntitySnapshot, int, string) {
	reqID := strings.TrimSpace(requestedID)
	oldID := strings.TrimSpace(existingID)
	if reqID == "" {
		return OperatingEntitySnapshot{}, http.StatusOK, ""
	}
	entity, statusCode, msg := ResolveOperatingEntityByID(ctx, s, reqID)
	if statusCode != http.StatusOK {
		return OperatingEntitySnapshot{}, statusCode, msg
	}
	if entity == nil {
		return OperatingEntitySnapshot{}, http.StatusOK, ""
	}
	if entity.Status != code.OperatingEntityStatusActive && reqID != oldID {
		return OperatingEntitySnapshot{}, http.StatusBadRequest, "所选我方交易主体已停用，请选择启用中的经营主体"
	}
	return OperatingEntitySnapshot{
		Id:        entity.Id.Hex(),
		Name:      strings.TrimSpace(entity.Name),
		ShortName: strings.TrimSpace(entity.ShortName),
	}, http.StatusOK, ""
}

// ResolveDocumentOperatingEntity 为出入库单据/发票/承兑解析并固化经营主体快照：
// 1. 显式传入 operating_entity_id：
//    - 若与原单一致且已有快照，保持原快照不变（历史不可变）；
//    - 否则校验新主体存在且启用并生成最新快照。
// 2. 未传 operating_entity_id：
//    - 编辑场景且往来伙伴未变更且原单已有快照：保留原快照（兼容未升级旧客户端）；
//    - 新建或更换伙伴：优先继承伙伴默认我方交易主体，其次回退系统默认启用主体。
func ResolveDocumentOperatingEntity(
	ctx context.Context,
	s *ServiceContext,
	requestedID, partnerDefaultID, existingID, existingName, existingShortName string,
	partnerChanged bool,
) (OperatingEntitySnapshot, int, string) {
	reqID := strings.TrimSpace(requestedID)
	oldID := strings.TrimSpace(existingID)
	oldName := strings.TrimSpace(existingName)
	oldShort := strings.TrimSpace(existingShortName)

	if reqID != "" {
		if oldID != "" && reqID == oldID && oldName != "" {
			return OperatingEntitySnapshot{
				Id:        oldID,
				Name:      oldName,
				ShortName: oldShort,
			}, http.StatusOK, ""
		}
		entity, statusCode, msg := ResolveOperatingEntityByID(ctx, s, reqID)
		if statusCode != http.StatusOK {
			return OperatingEntitySnapshot{}, statusCode, msg
		}
		if entity == nil {
			return OperatingEntitySnapshot{}, http.StatusOK, ""
		}
		if entity.Status != code.OperatingEntityStatusActive && reqID != oldID {
			return OperatingEntitySnapshot{}, http.StatusBadRequest, "所选我方交易主体已停用，请选择启用中的经营主体"
		}
		return OperatingEntitySnapshot{
			Id:        entity.Id.Hex(),
			Name:      strings.TrimSpace(entity.Name),
			ShortName: strings.TrimSpace(entity.ShortName),
		}, http.StatusOK, ""
	}

	if oldID != "" && !partnerChanged {
		if oldName != "" {
			return OperatingEntitySnapshot{
				Id:        oldID,
				Name:      oldName,
				ShortName: oldShort,
			}, http.StatusOK, ""
		}
		if entity, sc, _ := ResolveOperatingEntityByID(ctx, s, oldID); sc == http.StatusOK && entity != nil {
			return OperatingEntitySnapshot{
				Id:        entity.Id.Hex(),
				Name:      strings.TrimSpace(entity.Name),
				ShortName: strings.TrimSpace(entity.ShortName),
			}, http.StatusOK, ""
		}
	}

	if pID := strings.TrimSpace(partnerDefaultID); pID != "" {
		if entity, sc, _ := ResolveOperatingEntityByID(ctx, s, pID); sc == http.StatusOK && entity != nil {
			return OperatingEntitySnapshot{
				Id:        entity.Id.Hex(),
				Name:      strings.TrimSpace(entity.Name),
				ShortName: strings.TrimSpace(entity.ShortName),
			}, http.StatusOK, ""
		}
	}

	def, err := ResolveDefaultOperatingEntity(ctx, s)
	if err != nil {
		return OperatingEntitySnapshot{}, http.StatusInternalServerError, "查询默认经营主体失败"
	}
	return def, http.StatusOK, ""
}

// ResolveOperatingEntityMap 批量按 hex ID 读取经营主体信息，用于列表页实时展示最新主体名称/简称。
func ResolveOperatingEntityMap(ctx context.Context, s *ServiceContext, ids []string) (map[string]OperatingEntitySnapshot, error) {
	result := make(map[string]OperatingEntitySnapshot)
	if s == nil || s.OperatingEntityModel == nil || len(ids) == 0 {
		return result, nil
	}
	if ctx == nil {
		ctx = context.Background()
	}
	oids := make([]primitive.ObjectID, 0, len(ids))
	seen := make(map[string]bool, len(ids))
	for _, raw := range ids {
		hexID := strings.TrimSpace(raw)
		if hexID == "" || seen[hexID] {
			continue
		}
		seen[hexID] = true
		if oid, err := primitive.ObjectIDFromHex(hexID); err == nil {
			oids = append(oids, oid)
		}
	}
	if len(oids) == 0 {
		return result, nil
	}
	cursor, err := s.OperatingEntityModel.Find(
		ctx,
		bson.M{"_id": bson.M{"$in": oids}},
		options.Find().SetProjection(bson.M{"_id": 1, "name": 1, "short_name": 1}),
	)
	if err != nil {
		return nil, err
	}
	defer cursor.Close(ctx)
	var rows []struct {
		Id        primitive.ObjectID `bson:"_id"`
		Name      string             `bson:"name"`
		ShortName string             `bson:"short_name"`
	}
	if err = cursor.All(ctx, &rows); err != nil {
		return nil, err
	}
	for _, row := range rows {
		result[row.Id.Hex()] = OperatingEntitySnapshot{
			Id:        row.Id.Hex(),
			Name:      strings.TrimSpace(row.Name),
			ShortName: strings.TrimSpace(row.ShortName),
		}
	}
	return result, nil
}
