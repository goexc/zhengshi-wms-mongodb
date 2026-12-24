package operating_entity

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
	"context"
	"errors"
	"fmt"
	"net/http"
	"strings"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
	"go.mongodb.org/mongo-driver/mongo/readconcern"
	"go.mongodb.org/mongo-driver/mongo/writeconcern"
)

var errOperatingEntityMutationRejected = errors.New("operating entity mutation rejected")

func runOperatingEntityMutation(ctx context.Context, svcCtx *svc.ServiceContext, apply func(context.Context) (*types.BaseResponse, error)) (*types.BaseResponse, error) {
	session, err := svcCtx.DBClient.StartSession()
	if err != nil {
		logx.WithContext(ctx).Errorf("start operating entity mutation: %v", err)
		return &types.BaseResponse{Code: http.StatusInternalServerError, Msg: "创建经营主体事务失败"}, nil
	}
	defer session.EndSession(ctx)
	txnOpts := options.Transaction().
		SetReadConcern(readconcern.Snapshot()).
		SetWriteConcern(writeconcern.Majority())
	var response *types.BaseResponse
	_, err = session.WithTransaction(ctx, func(sc mongo.SessionContext) (interface{}, error) {
		var applyErr error
		response, applyErr = apply(sc)
		if applyErr != nil {
			return nil, applyErr
		}
		if response == nil || response.Code != http.StatusOK {
			return nil, errOperatingEntityMutationRejected
		}
		return nil, nil
	}, txnOpts)
	if errors.Is(err, errOperatingEntityMutationRejected) && response != nil {
		return response, nil
	}
	if err != nil {
		logx.WithContext(ctx).Errorf("commit operating entity mutation: %v", err)
		return &types.BaseResponse{Code: http.StatusInternalServerError, Msg: "经营主体操作未确认完成，请刷新后重试"}, nil
	}
	return response, nil
}

func runOperatingEntitySaveMutation(ctx context.Context, svcCtx *svc.ServiceContext, apply func(context.Context) (*types.OperatingEntitySaveResponse, error)) (*types.OperatingEntitySaveResponse, error) {
	session, err := svcCtx.DBClient.StartSession()
	if err != nil {
		logx.WithContext(ctx).Errorf("start operating entity save mutation: %v", err)
		return &types.OperatingEntitySaveResponse{Code: http.StatusInternalServerError, Msg: "创建经营主体事务失败"}, nil
	}
	defer session.EndSession(ctx)
	txnOpts := options.Transaction().
		SetReadConcern(readconcern.Snapshot()).
		SetWriteConcern(writeconcern.Majority())
	var response *types.OperatingEntitySaveResponse
	_, err = session.WithTransaction(ctx, func(sc mongo.SessionContext) (interface{}, error) {
		var applyErr error
		response, applyErr = apply(sc)
		if applyErr != nil {
			return nil, applyErr
		}
		if response == nil || response.Code != http.StatusOK {
			return nil, errOperatingEntityMutationRejected
		}
		return nil, nil
	}, txnOpts)
	if errors.Is(err, errOperatingEntityMutationRejected) && response != nil {
		return response, nil
	}
	if err != nil {
		logx.WithContext(ctx).Errorf("commit operating entity save mutation: %v", err)
		return &types.OperatingEntitySaveResponse{Code: http.StatusInternalServerError, Msg: "保存经营主体未确认完成，请刷新后重试"}, nil
	}
	return response, nil
}

func toOperatingEntityDTO(item model.OperatingEntity) types.OperatingEntity {
	return types.OperatingEntity{
		Id:                            item.Id.Hex(),
		Code:                          item.Code,
		Name:                          item.Name,
		ShortName:                     item.ShortName,
		TaxpayerType:                  item.TaxpayerType,
		TaxpayerTypeLabel:             code.TaxpayerTypeLabel(item.TaxpayerType),
		UnifiedSocialCreditIdentifier: item.UnifiedSocialCreditIdentifier,
		LegalRepresentative:           item.LegalRepresentative,
		Address:                       item.Address,
		Contact:                       item.Contact,
		BankName:                      item.BankName,
		BankAccount:                   item.BankAccount,
		IsDefault:                     item.IsDefault,
		Status:                        item.Status,
		StatusLabel:                   code.OperatingEntityStatusLabel(item.Status),
		SortId:                        item.SortId,
		Remark:                        item.Remark,
		CreatorName:                   item.CreatorName,
		CreatedAt:                     item.CreatedAt,
		UpdatedAt:                     item.UpdatedAt,
	}
}

func toOperatingEntityOptionDTO(item model.OperatingEntity) types.OperatingEntityOption {
	return types.OperatingEntityOption{
		Id:           item.Id.Hex(),
		Code:         item.Code,
		Name:         item.Name,
		ShortName:    item.ShortName,
		TaxpayerType: item.TaxpayerType,
		IsDefault:    item.IsDefault,
		Status:       item.Status,
		SortId:       item.SortId,
	}
}

func checkOperatingEntityUniqueness(ctx context.Context, svcCtx *svc.ServiceContext, excludeID primitive.ObjectID, nameFingerprint, entityCode, usci string) (int, string) {
	baseFilter := func(extra bson.M) bson.M {
		f := bson.M{"is_deleted": false}
		if !excludeID.IsZero() {
			f["_id"] = bson.M{"$ne": excludeID}
		}
		for k, v := range extra {
			f[k] = v
		}
		return f
	}

	if cnt, err := svcCtx.OperatingEntityModel.CountDocuments(ctx, baseFilter(bson.M{"name_fingerprint": nameFingerprint})); err != nil {
		logx.WithContext(ctx).Errorf("check operating entity name uniqueness: %v", err)
		return http.StatusInternalServerError, "校验经营主体名称失败"
	} else if cnt > 0 {
		return http.StatusConflict, "已存在同名的经营主体"
	}

	if entityCode != "" {
		if cnt, err := svcCtx.OperatingEntityModel.CountDocuments(ctx, baseFilter(bson.M{"code": entityCode})); err != nil {
			logx.WithContext(ctx).Errorf("check operating entity code uniqueness: %v", err)
			return http.StatusInternalServerError, "校验主体编码失败"
		} else if cnt > 0 {
			return http.StatusConflict, "该主体编码已被占用"
		}
	}

	if usci != "" {
		if cnt, err := svcCtx.OperatingEntityModel.CountDocuments(ctx, baseFilter(bson.M{"unified_social_credit_identifier": usci})); err != nil {
			logx.WithContext(ctx).Errorf("check operating entity usci uniqueness: %v", err)
			return http.StatusInternalServerError, "校验统一社会信用代码失败"
		} else if cnt > 0 {
			return http.StatusConflict, "该统一社会信用代码已被其他经营主体使用"
		}
	}

	return http.StatusOK, ""
}

func generateOperatingEntityCode(ctx context.Context, svcCtx *svc.ServiceContext) (string, error) {
	total, err := svcCtx.OperatingEntityModel.CountDocuments(ctx, bson.M{})
	if err != nil {
		return "", err
	}
	for seq := total + 1; seq <= total+50; seq++ {
		candidate := fmt.Sprintf("OE-%03d", seq)
		cnt, cntErr := svcCtx.OperatingEntityModel.CountDocuments(ctx, bson.M{
			"is_deleted": false,
			"code":       candidate,
		})
		if cntErr != nil {
			return "", cntErr
		}
		if cnt == 0 {
			return candidate, nil
		}
	}
	return fmt.Sprintf("OE-%s", strings.ToUpper(primitive.NewObjectID().Hex()[18:])), nil
}

func checkOperatingEntityReferences(ctx context.Context, svcCtx *svc.ServiceContext, entityID string) (string, error) {
	checks := []struct {
		label  string
		coll   *mongo.Collection
		filter bson.M
	}{
		{"客户档案", svcCtx.CustomerModel, bson.M{"is_deleted": false, "operating_entity_id": entityID}},
		{"供应商档案", svcCtx.SupplierModel, bson.M{"status": bson.M{"$ne": "删除"}, "operating_entity_id": entityID}},
		{"承运商档案", svcCtx.CarrierModel, bson.M{"status": bson.M{"$ne": "删除"}, "operating_entity_id": entityID}},
		{"出库单", svcCtx.OutboundOrderModel, bson.M{"operating_entity_id": entityID}},
		{"入库单", svcCtx.InboundReceiptModel, bson.M{"operating_entity_id": entityID}},
		{"销售开票记录", svcCtx.CustomerInvoiceModel, bson.M{"operating_entity_id": entityID}},
		{"客户承兑记录", svcCtx.CustomerAcceptanceModel, bson.M{"operating_entity_id": entityID}},
		{"进项发票记录", svcCtx.SupplierInvoiceModel, bson.M{"operating_entity_id": entityID}},
	}
	for _, chk := range checks {
		if chk.coll == nil {
			continue
		}
		cnt, err := chk.coll.CountDocuments(ctx, chk.filter)
		if err != nil {
			return "", err
		}
		if cnt > 0 {
			return chk.label, nil
		}
	}
	return "", nil
}

func currentOperator(ctx context.Context) (string, string) {
	uid, _ := ctx.Value("uid").(string)
	name, _ := ctx.Value("name").(string)
	return strings.TrimSpace(uid), strings.TrimSpace(name)
}
