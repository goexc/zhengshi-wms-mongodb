package customer

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	financeCode "api/pkg/code"
	"context"
	"errors"
	"math"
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

type StatusLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewStatusLogic(ctx context.Context, svcCtx *svc.ServiceContext) *StatusLogic {
	return &StatusLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *StatusLogic) Status(req *types.CustomerStatusRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	id, err := primitive.ObjectIDFromHex(strings.TrimSpace(req.Id))
	if err != nil {
		l.Errorf("客户[%s]id转换: %v", req.Id, err)
		resp.Code = http.StatusBadRequest
		resp.Msg = "客户参数错误"
		return resp, nil
	}

	if req.Status != "删除" {
		update := bson.M{
			"$set": bson.M{
				"status":      req.Status,
				"status_code": financeCode.CustomerStatusCodeFromLabel(req.Status),
				"is_deleted":  false,
				"updated_at":  time.Now().Unix(),
			},
		}
		updateRes, e := l.svcCtx.CustomerModel.UpdateOne(l.ctx, bson.M{"_id": id, "is_deleted": bson.M{"$ne": true}, "status": bson.M{"$ne": "删除"}}, &update)
		if e != nil {
			l.Errorf("修改客户[%s]状态: %v", req.Id, e)
			resp.Msg = "服务器内部错误"
			resp.Code = http.StatusInternalServerError
			return resp, nil
		}
		if updateRes.MatchedCount != 1 {
			resp.Code = http.StatusBadRequest
			resp.Msg = "客户不存在"
			return resp, nil
		}

		resp.Code = http.StatusOK
		resp.Msg = "成功"
		return resp, nil
	}

	session, err := l.svcCtx.DBClient.StartSession()
	if err != nil {
		l.Errorf("删除客户[%s]创建事务: %v", req.Id, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	defer session.EndSession(l.ctx)

	txnOpts := options.Transaction().
		SetReadConcern(readconcern.Snapshot()).
		SetWriteConcern(writeconcern.Majority())

	var response *types.BaseResponse
	_, err = session.WithTransaction(l.ctx, func(dbCtx mongo.SessionContext) (interface{}, error) {
		res := new(types.BaseResponse)

		filter := bson.M{"_id": id, "is_deleted": bson.M{"$ne": true}, "status": bson.M{"$ne": "删除"}}
		var customer model.Customer
		singleRes := l.svcCtx.CustomerModel.FindOne(dbCtx, filter)
		switch singleRes.Err() {
		case nil:
			if decodeErr := singleRes.Decode(&customer); decodeErr != nil {
				l.Errorf("解析客户[%s]: %v", req.Id, decodeErr)
				res.Code = http.StatusInternalServerError
				res.Msg = "服务器内部错误"
				response = res
				return nil, errCustomerMutationRejected
			}
		case mongo.ErrNoDocuments:
			res.Code = http.StatusBadRequest
			res.Msg = "客户不存在"
			response = res
			return nil, errCustomerMutationRejected
		default:
			l.Errorf("查询客户[%s]是否存在: %v", req.Id, singleRes.Err())
			res.Code = http.StatusInternalServerError
			res.Msg = "服务器内部错误"
			response = res
			return nil, errCustomerMutationRejected
		}

		customerIDHex := customer.Id.Hex()
		if math.Abs(customer.ReceivableBalance) > 0.000001 || math.Abs(customer.CreditBalance) > 0.000001 {
			res.Code = http.StatusBadRequest
			res.Msg = "客户存在应收账款或贷项余额，不能删除"
			response = res
			return nil, errCustomerMutationRejected
		}

		// 跨集合引用校验拦截：避免孤儿单据、报价与首次交付脏数据
		refChecks := []struct {
			col *mongo.Collection
			msg string
		}{
			{l.svcCtx.CustomerTransactionModel, "客户存在交易流水，不能删除"},
			{l.svcCtx.CustomerModel.Database().Collection("customer_acceptance"), "客户存在承兑记录，不能删除"},
			{l.svcCtx.CustomerModel.Database().Collection("customer_invoice"), "客户存在开票记录，不能删除"},
			{l.svcCtx.OutboundOrderModel, "客户存在出库单记录，不能删除"},
			{l.svcCtx.InboundReceiptModel, "客户存在退货入库单记录，不能删除"},
			{l.svcCtx.MaterialQuoteModel, "客户存在物料报价单记录，不能删除"},
			{l.svcCtx.CustomerMaterialDeliveryModel, "客户存在首次交付记录，不能删除"},
			{l.svcCtx.PlanModel, "客户存在生产/发货计划记录，不能删除"},
		}
		for _, chk := range refChecks {
			if chk.col == nil {
				continue
			}
			count, countErr := chk.col.CountDocuments(dbCtx, bson.M{"customer_id": customerIDHex})
			if countErr != nil {
				l.Errorf("查询客户[%s]关联集合[%s]: %v", req.Id, chk.col.Name(), countErr)
				res.Code = http.StatusInternalServerError
				res.Msg = "服务器内部错误"
				response = res
				return nil, errCustomerMutationRejected
			}
			if count > 0 {
				res.Code = http.StatusBadRequest
				res.Msg = chk.msg
				response = res
				return nil, errCustomerMutationRejected
			}
		}

		update := bson.M{
			"$set": bson.M{
				"status":      req.Status,
				"status_code": financeCode.CustomerStatusCodeFromLabel(req.Status),
				"is_deleted":  true,
				"updated_at":  time.Now().Unix(),
			},
		}
		updateFilter := bson.M{
			"_id":        id,
			"is_deleted": bson.M{"$ne": true},
			"status":     bson.M{"$ne": "删除"},
			"$and": []bson.M{
				{"$or": []bson.M{
					{"receivable_balance": bson.M{"$gte": -0.000001, "$lte": 0.000001}},
					{"receivable_balance": bson.M{"$exists": false}},
				}},
				{"$or": []bson.M{
					{"credit_balance": bson.M{"$gte": -0.000001, "$lte": 0.000001}},
					{"credit_balance": bson.M{"$exists": false}},
				}},
			},
		}
		updateRes, updateErr := l.svcCtx.CustomerModel.UpdateOne(dbCtx, updateFilter, &update)
		if updateErr != nil {
			l.Errorf("修改客户[%s]状态: %v", req.Id, updateErr)
			return nil, updateErr
		}
		if updateRes.MatchedCount != 1 {
			res.Code = http.StatusConflict
			res.Msg = "客户状态或余额已变化，请刷新后重试"
			response = res
			return nil, errCustomerMutationRejected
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
		l.Errorf("删除客户[%s]提交事务: %v", req.Id, err)
		return &types.BaseResponse{Code: http.StatusInternalServerError, Msg: "服务器内部错误"}, nil
	}
	return response, nil
}
