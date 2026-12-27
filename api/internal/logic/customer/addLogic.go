package customer

import (
	customerfinance "api/internal/logic/customer/finance"
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	financeCode "api/pkg/code"
	"context"
	"errors"
	"net/http"
	"strings"
	"time"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
	"go.mongodb.org/mongo-driver/mongo/readconcern"
	"go.mongodb.org/mongo-driver/mongo/writeconcern"
)

var errCustomerMutationRejected = errors.New("customer mutation rejected")

type AddLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewAddLogic(ctx context.Context, svcCtx *svc.ServiceContext) *AddLogic {
	return &AddLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *AddLogic) Add(req *types.CustomerRequest) (resp *types.BaseResponse, err error) {
	uid, _ := l.ctx.Value("uid").(string)
	uname, _ := l.ctx.Value("name").(string)
	uid = strings.TrimSpace(uid)
	uObjectID, err := primitive.ObjectIDFromHex(uid)
	if err != nil {
		l.Errorf("uid[%s]id转换失败: %v", uid, err)
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "参数错误"}, nil
	}

	session, err := l.svcCtx.DBClient.StartSession()
	if err != nil {
		l.Errorf("客户[%s]入库创建事务失败: %v", req.Name, err)
		return &types.BaseResponse{Code: http.StatusInternalServerError, Msg: "服务器内部错误"}, nil
	}
	defer session.EndSession(l.ctx)

	txnOpts := options.Transaction().
		SetReadConcern(readconcern.Snapshot()).
		SetWriteConcern(writeconcern.Majority())

	name := strings.TrimSpace(req.Name)
	code := strings.TrimSpace(req.Code)
	usci := strings.TrimSpace(req.UnifiedSocialCreditIdentifier)

	var response *types.BaseResponse
	_, err = session.WithTransaction(l.ctx, func(dbCtx mongo.SessionContext) (interface{}, error) {
		res := new(types.BaseResponse)

		// 1. 客户判重放在事务内执行
		filter := bson.M{
			"$or": []bson.M{
				{"name": name},
				{"code": code},
				{"unified_social_credit_identifier": usci},
			},
			"is_deleted": bson.M{"$ne": true},
			"status":     bson.M{"$ne": "删除"},
		}
		singleRes := l.svcCtx.CustomerModel.FindOne(dbCtx, filter)
		switch singleRes.Err() {
		case nil:
			var one model.Customer
			if decodeErr := singleRes.Decode(&one); decodeErr != nil {
				l.Errorf("解析重复客户: %v", decodeErr)
				res.Code = http.StatusInternalServerError
				res.Msg = "服务器内部错误"
				response = res
				return nil, errCustomerMutationRejected
			}
			switch {
			case one.Name == name:
				res.Msg = "客户名称已占用"
			case one.Code == code:
				res.Msg = "客户编号已占用"
			case one.UnifiedSocialCreditIdentifier == usci:
				res.Msg = "客户统一社会信用代码已占用"
			default:
				res.Msg = "客户信息冲突，请检查后重试"
			}
			res.Code = http.StatusBadRequest
			response = res
			return nil, errCustomerMutationRejected
		case mongo.ErrNoDocuments:
		default:
			l.Errorf("查询重复客户: %v", singleRes.Err())
			res.Code = http.StatusInternalServerError
			res.Msg = "服务器内部错误"
			response = res
			return nil, errCustomerMutationRejected
		}

		// 1.5 校验并解析我方交易主体
		entitySnap, entityStatus, entityMsg := svc.ResolvePartnerOperatingEntity(dbCtx, l.svcCtx, req.OperatingEntityId, "")
		if entityStatus != http.StatusOK {
			res.Code = entityStatus
			res.Msg = entityMsg
			response = res
			return nil, errCustomerMutationRejected
		}

		// 2. 添加客户
		now := time.Now().Unix()
		customer := model.Customer{
			Id:                            primitive.NewObjectID(),
			Type:                          req.Type,
			Code:                          code,
			Image:                         strings.TrimSpace(req.Image),
			LegalRepresentative:           strings.TrimSpace(req.LegalRepresentative),
			UnifiedSocialCreditIdentifier: usci,
			Name:                          name,
			NameFingerprint:               financeCode.CustomerNameFingerprint(name),
			Address:                       strings.TrimSpace(req.Address),
			Contact:                       strings.TrimSpace(req.Contact),
			Manager:                       strings.TrimSpace(req.Manager),
			Status:                        "潜在",
			StatusCode:                    "",
			IsDeleted:                     false,
			Email:                         strings.TrimSpace(req.Email),
			Remark:                        strings.TrimSpace(req.Remark),
			ReceivableBalance:             0,
			CreditBalance:                 0,
			DefaultTaxMode:                financeCode.EffectivePartnerDefaultTaxMode(req.DefaultTaxMode),
			OperatingEntityId:             entitySnap.Id,
			OperatingEntityName:           entitySnap.Name,
			OperatingEntityShortName:      entitySnap.ShortName,
			Creator:                       uObjectID,
			CreatedAt:                     now,
			UpdatedAt:                     now,
		}
		if _, insertErr := l.svcCtx.CustomerModel.InsertOne(dbCtx, &customer); insertErr != nil {
			l.Errorf("客户[%s]入库: %v", name, insertErr)
			if mongo.IsDuplicateKeyError(insertErr) {
				res.Code = http.StatusBadRequest
				res.Msg = "客户编号、名称或统一社会信用代码已占用"
				response = res
				return nil, errCustomerMutationRejected
			}
			return nil, insertErr
		}

		if req.ReceivableBalance > 0 {
			if _, txErr := customerfinance.PostTransaction(dbCtx, l.svcCtx, customerfinance.PostTransactionRequest{
				TransactionType: financeCode.TransactionTypeOpeningAR,
				Status:          financeCode.TransactionStatusConfirmed,
				Code:            financeCode.NextCustomerTransactionCode(),
				OrderCode:       customer.Code,
				SourceType:      financeCode.SourceTypeOpening,
				SourceId:        customer.Id.Hex(),
				SourceCode:      customer.Code,
				IdempotencyKey:  financeCode.IdempotencyKey(financeCode.TransactionTypeOpeningAR, customer.Id.Hex()),
				CustomerId:      customer.Id.Hex(),
				CustomerName:    customer.Name,
				Amount:          req.ReceivableBalance,
				Remark:          "期初应收",
				Time:            now,
				Creator:         uid,
				CreatorName:     strings.TrimSpace(uname),
				CreatedAt:       now,
			}); txErr != nil {
				l.Errorf("客户[%s]期初应收流水入库: %v", name, txErr)
				if msg, isBusiness := customerfinance.IsBusinessError(txErr); isBusiness {
					res.Code = http.StatusBadRequest
					res.Msg = msg
					response = res
					return nil, errCustomerMutationRejected
				}
				return nil, txErr
			}
		}

		res.Code = http.StatusOK
		res.Msg = "成功"
		response = res
		return nil, nil
	}, txnOpts)

	if errors.Is(err, errCustomerMutationRejected) && response != nil {
		return response, nil
	}
	if err != nil {
		l.Errorf("客户[%s]入库提交事务失败: %v", name, err)
		return &types.BaseResponse{Code: http.StatusInternalServerError, Msg: "服务器内部错误"}, nil
	}
	return response, nil
}
