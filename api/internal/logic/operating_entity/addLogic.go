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
)

type AddLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

// 新增经营主体
func NewAddLogic(ctx context.Context, svcCtx *svc.ServiceContext) *AddLogic {
	return &AddLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *AddLogic) Add(req *types.OperatingEntitySaveRequest) (*types.OperatingEntitySaveResponse, error) {
	return runOperatingEntitySaveMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.OperatingEntitySaveResponse, error) {
		return NewAddLogic(ctx, l.svcCtx).add(req)
	})
}

func (l *AddLogic) add(req *types.OperatingEntitySaveRequest) (*types.OperatingEntitySaveResponse, error) {
	resp := &types.OperatingEntitySaveResponse{Code: http.StatusBadRequest}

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
		taxpayerType = code.TaxpayerTypeGeneral
	}

	entityCode := strings.TrimSpace(req.Code)
	if entityCode == "" {
		var genErr error
		entityCode, genErr = generateOperatingEntityCode(l.ctx, l.svcCtx)
		if genErr != nil {
			l.Errorf("generate operating entity code failed: %v", genErr)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "生成主体编码失败"
			return resp, nil
		}
	}
	usci := strings.TrimSpace(req.UnifiedSocialCreditIdentifier)
	fingerprint := code.OperatingEntityNameFingerprint(name)

	if statusCode, msg := checkOperatingEntityUniqueness(l.ctx, l.svcCtx, primitive.NilObjectID, fingerprint, entityCode, usci); statusCode != http.StatusOK {
		resp.Code = statusCode
		resp.Msg = msg
		return resp, nil
	}

	activeDefaultCount, err := l.svcCtx.OperatingEntityModel.CountDocuments(l.ctx, bson.M{
		"is_deleted": false,
		"status":     code.OperatingEntityStatusActive,
		"is_default": true,
	})
	if err != nil {
		l.Errorf("count default operating entities failed: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "查询默认经营主体状态失败"
		return resp, nil
	}
	isDefault := req.IsDefault || activeDefaultCount == 0
	if isDefault {
		if _, err = l.svcCtx.OperatingEntityModel.UpdateMany(
			l.ctx,
			bson.M{"is_deleted": false, "is_default": true},
			bson.M{"$set": bson.M{"is_default": false}},
		); err != nil {
			l.Errorf("clear previous default operating entity failed: %v", err)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "重置原默认经营主体失败"
			return resp, nil
		}
	}

	uid, uname := currentOperator(l.ctx)
	now := time.Now().Unix()
	sortID := req.SortId
	if sortID <= 0 {
		total, _ := l.svcCtx.OperatingEntityModel.CountDocuments(l.ctx, bson.M{"is_deleted": false})
		sortID = total + 1
	}

	doc := model.OperatingEntity{
		Id:                            primitive.NewObjectID(),
		Code:                          entityCode,
		Name:                          name,
		ShortName:                     shortName,
		TaxpayerType:                  taxpayerType,
		UnifiedSocialCreditIdentifier: usci,
		LegalRepresentative:           strings.TrimSpace(req.LegalRepresentative),
		Address:                       strings.TrimSpace(req.Address),
		Contact:                       strings.TrimSpace(req.Contact),
		BankName:                      strings.TrimSpace(req.BankName),
		BankAccount:                   strings.TrimSpace(req.BankAccount),
		IsDefault:                     isDefault,
		Status:                        code.OperatingEntityStatusActive,
		SortId:                        sortID,
		Remark:                        strings.TrimSpace(req.Remark),
		IsDeleted:                     false,
		NameFingerprint:               fingerprint,
		Creator:                       uid,
		CreatorName:                   uname,
		Editor:                        uid,
		EditorName:                    uname,
		CreatedAt:                     now,
		UpdatedAt:                     now,
	}

	if _, err = l.svcCtx.OperatingEntityModel.InsertOne(l.ctx, doc); err != nil {
		l.Errorf("insert operating entity failed: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "保存经营主体失败"
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "新增经营主体成功"
	resp.Data = toOperatingEntityDTO(doc)
	return resp, nil
}
