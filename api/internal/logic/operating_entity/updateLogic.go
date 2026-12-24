package operating_entity

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
	"context"
	"net/http"
	"strings"
	"time"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
)

type UpdateLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

// 修改经营主体
func NewUpdateLogic(ctx context.Context, svcCtx *svc.ServiceContext) *UpdateLogic {
	return &UpdateLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *UpdateLogic) Update(req *types.OperatingEntitySaveRequest) (*types.OperatingEntitySaveResponse, error) {
	return runOperatingEntitySaveMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.OperatingEntitySaveResponse, error) {
		return NewUpdateLogic(ctx, l.svcCtx).update(req)
	})
}

func (l *UpdateLogic) update(req *types.OperatingEntitySaveRequest) (*types.OperatingEntitySaveResponse, error) {
	resp := &types.OperatingEntitySaveResponse{Code: http.StatusBadRequest}

	oid, err := primitive.ObjectIDFromHex(strings.TrimSpace(req.Id))
	if err != nil {
		resp.Msg = "经营主体 ID 格式错误"
		return resp, nil
	}

	var existing model.OperatingEntity
	err = l.svcCtx.OperatingEntityModel.FindOne(l.ctx, bson.M{
		"_id":        oid,
		"is_deleted": false,
	}).Decode(&existing)
	if err == mongo.ErrNoDocuments {
		resp.Code = http.StatusNotFound
		resp.Msg = "经营主体不存在或已删除"
		return resp, nil
	}
	if err != nil {
		l.Errorf("find operating entity[%s] failed: %v", req.Id, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "查询经营主体失败"
		return resp, nil
	}

	name := strings.TrimSpace(req.Name)
	if name == "" {
		resp.Msg = "请填写经营主体全称"
		return resp, nil
	}
	shortName := strings.TrimSpace(req.ShortName)
	if shortName == "" {
		shortName = name
	}
	taxpayerType, ok := code.NormalizeTaxpayerType(req.TaxpayerType)
	if !ok {
		resp.Msg = "纳税人类型无效"
		return resp, nil
	}
	if taxpayerType == "" {
		taxpayerType = existing.TaxpayerType
	}

	entityCode := strings.TrimSpace(req.Code)
	if entityCode == "" {
		entityCode = existing.Code
	}
	usci := strings.TrimSpace(req.UnifiedSocialCreditIdentifier)
	fingerprint := code.OperatingEntityNameFingerprint(name)

	if statusCode, msg := checkOperatingEntityUniqueness(l.ctx, l.svcCtx, oid, fingerprint, entityCode, usci); statusCode != http.StatusOK {
		resp.Code = statusCode
		resp.Msg = msg
		return resp, nil
	}

	isDefault := existing.IsDefault
	if req.IsDefault && !existing.IsDefault {
		if existing.Status != code.OperatingEntityStatusActive {
			resp.Msg = "已停用的经营主体不能设为默认主体，请先启用"
			return resp, nil
		}
		if _, err = l.svcCtx.OperatingEntityModel.UpdateMany(
			l.ctx,
			bson.M{"is_deleted": false, "is_default": true, "_id": bson.M{"$ne": oid}},
			bson.M{"$set": bson.M{"is_default": false}},
		); err != nil {
			l.Errorf("clear previous default operating entity failed: %v", err)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "更新默认经营主体失败"
			return resp, nil
		}
		isDefault = true
	}

	uid, uname := currentOperator(l.ctx)
	now := time.Now().Unix()
	sortID := req.SortId
	if sortID <= 0 {
		sortID = existing.SortId
	}

	updateFields := bson.M{
		"code":                             entityCode,
		"name":                             name,
		"short_name":                       shortName,
		"taxpayer_type":                    taxpayerType,
		"unified_social_credit_identifier": usci,
		"legal_representative":             strings.TrimSpace(req.LegalRepresentative),
		"address":                          strings.TrimSpace(req.Address),
		"contact":                          strings.TrimSpace(req.Contact),
		"bank_name":                        strings.TrimSpace(req.BankName),
		"bank_account":                     strings.TrimSpace(req.BankAccount),
		"is_default":                       isDefault,
		"sort_id":                          sortID,
		"remark":                           strings.TrimSpace(req.Remark),
		"name_fingerprint":                 fingerprint,
		"editor":                           uid,
		"editor_name":                      uname,
		"updated_at":                       now,
	}

	if _, err = l.svcCtx.OperatingEntityModel.UpdateOne(l.ctx, bson.M{"_id": oid, "is_deleted": false}, bson.M{"$set": updateFields}); err != nil {
		l.Errorf("update operating entity[%s] failed: %v", req.Id, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "更新经营主体失败"
		return resp, nil
	}

	existing.Code = entityCode
	existing.Name = name
	existing.ShortName = shortName
	existing.TaxpayerType = taxpayerType
	existing.UnifiedSocialCreditIdentifier = usci
	existing.LegalRepresentative = strings.TrimSpace(req.LegalRepresentative)
	existing.Address = strings.TrimSpace(req.Address)
	existing.Contact = strings.TrimSpace(req.Contact)
	existing.BankName = strings.TrimSpace(req.BankName)
	existing.BankAccount = strings.TrimSpace(req.BankAccount)
	existing.IsDefault = isDefault
	existing.SortId = sortID
	existing.Remark = strings.TrimSpace(req.Remark)
	existing.UpdatedAt = now

	resp.Code = http.StatusOK
	resp.Msg = "修改经营主体成功"
	resp.Data = toOperatingEntityDTO(existing)
	return resp, nil
}
