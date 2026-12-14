package carrier

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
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

func (l *StatusLogic) Status(req *types.CarrierStatusRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	//1.承运商是否存在
	id, err := primitive.ObjectIDFromHex(strings.TrimSpace(req.Id))
	if err != nil {
		l.Errorf("[Error]承运商[%s]id转换：%s", req.Id, err.Error())
		resp.Code = http.StatusBadRequest
		resp.Msg = "承运商参数错误"
		return resp, nil
	}
	//排除已删除的承运商
	filter := bson.M{"_id": id, "status": bson.M{"$ne": "删除"}}
	var carrier model.Carrier
	if err = l.svcCtx.CarrierModel.FindOne(l.ctx, filter).Decode(&carrier); err != nil {
		if errors.Is(err, mongo.ErrNoDocuments) {
			resp.Code = http.StatusBadRequest
			resp.Msg = "承运商不存在"
			return resp, nil
		}
		l.Errorf("[Error]查询承运商[%s]是否存在:%s", req.Id, err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	if req.Status == "删除" {
		if math.Abs(carrier.PayableBalance) > 0.000001 || math.Abs(carrier.PrepaidBalance) > 0.000001 {
			resp.Code = http.StatusBadRequest
			resp.Msg = "承运商存在应付或预付余额，不能删除"
			return resp, nil
		}
		carrierIDHex := carrier.Id.Hex()
		refChecks := []struct {
			col    *mongo.Collection
			filter bson.M
			msg    string
		}{
			{l.svcCtx.CarrierTransactionModel, bson.M{"partner_id": carrierIDHex}, "承运商存在往来财务流水，不能删除"},
			{l.svcCtx.InboundReceiptReceiveModel, bson.M{"carrier_id": carrierIDHex}, "承运商存在入库收货记录，不能删除"},
			{l.svcCtx.OutboundOrderModel, bson.M{"carrier_id": carrierIDHex}, "承运商存在出库单记录，不能删除"},
		}
		for _, chk := range refChecks {
			if chk.col == nil {
				continue
			}
			n, countErr := chk.col.CountDocuments(l.ctx, chk.filter, options.Count().SetLimit(1))
			if countErr != nil {
				l.Errorf("[Error]校验承运商[%s]关联集合[%s]:%s", req.Id, chk.col.Name(), countErr.Error())
				resp.Code = http.StatusInternalServerError
				resp.Msg = "服务器内部错误"
				return resp, nil
			}
			if n > 0 {
				resp.Code = http.StatusBadRequest
				resp.Msg = chk.msg
				return resp, nil
			}
		}
	}

	//2.更改承运商状态（带未删除条件更新）
	var update = bson.M{
		"$set": bson.M{
			"status":     req.Status,
			"updated_at": time.Now().Unix(),
		},
	}
	res, err := l.svcCtx.CarrierModel.UpdateOne(l.ctx, filter, &update)
	if err != nil {
		l.Errorf("[Error]修改承运商[%s]状态：%s", req.Id, err.Error())
		resp.Msg = "服务器内部错误"
		resp.Code = http.StatusInternalServerError
		return resp, nil
	}
	if res.MatchedCount != 1 {
		resp.Code = http.StatusConflict
		resp.Msg = "承运商状态已变化，请刷新后重试"
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
