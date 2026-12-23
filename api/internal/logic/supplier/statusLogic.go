package supplier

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

func (l *StatusLogic) Status(req *types.SupplierStatusRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	//1.供应商是否存在
	id, err := primitive.ObjectIDFromHex(strings.TrimSpace(req.Id))
	if err != nil {
		l.Errorf("[Error]供应商[%s]id转换：%s", req.Id, err.Error())
		resp.Code = http.StatusBadRequest
		resp.Msg = "供应商参数错误"
		return resp, nil
	}
	//排除已删除的供应商
	filter := bson.M{"_id": id, "status": bson.M{"$ne": "删除"}}
	var supplier model.Supplier
	if err = l.svcCtx.SupplierModel.FindOne(l.ctx, filter).Decode(&supplier); err != nil {
		if errors.Is(err, mongo.ErrNoDocuments) {
			resp.Code = http.StatusBadRequest
			resp.Msg = "供应商不存在"
			return resp, nil
		}
		l.Errorf("[Error]查询供应商[%s]是否存在:%s", req.Id, err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	if req.Status == "删除" {
		if math.Abs(supplier.PayableBalance) > 0.000001 || math.Abs(supplier.PrepaidBalance) > 0.000001 {
			resp.Code = http.StatusBadRequest
			resp.Msg = "供应商存在应付或预付余额，不能删除"
			return resp, nil
		}
		supplierIDHex := supplier.Id.Hex()
		refChecks := []struct {
			col    *mongo.Collection
			filter bson.M
			msg    string
		}{
			{l.svcCtx.SupplierTransactionModel, bson.M{"partner_id": supplierIDHex}, "供应商存在往来财务流水，不能删除"},
			{l.svcCtx.SupplierInvoiceModel, bson.M{"supplier_id": supplierIDHex}, "供应商存在进项发票记录，不能删除"},
			{l.svcCtx.InboundReceiptModel, bson.M{"supplier_id": supplierIDHex}, "供应商存在入库单记录，不能删除"},
			{l.svcCtx.OutboundOrderModel, bson.M{"supplier_id": supplierIDHex}, "供应商存在出库单记录，不能删除"},
			{l.svcCtx.PlanModel, bson.M{"supplier_id": supplierIDHex}, "供应商存在计划记录，不能删除"},
		}
		for _, chk := range refChecks {
			if chk.col == nil {
				continue
			}
			n, countErr := chk.col.CountDocuments(l.ctx, chk.filter, options.Count().SetLimit(1))
			if countErr != nil {
				l.Errorf("[Error]校验供应商[%s]关联集合[%s]:%s", req.Id, chk.col.Name(), countErr.Error())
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

	//2.更改供应商状态（带未删除条件更新）
	var update = bson.M{
		"$set": bson.M{
			"status":     req.Status,
			"updated_at": time.Now().Unix(),
		},
	}
	res, err := l.svcCtx.SupplierModel.UpdateOne(l.ctx, filter, &update)
	if err != nil {
		l.Errorf("[Error]修改供应商[%s]状态：%s", req.Id, err.Error())
		resp.Msg = "服务器内部错误"
		resp.Code = http.StatusInternalServerError
		return resp, nil
	}
	if res.MatchedCount != 1 {
		resp.Code = http.StatusConflict
		resp.Msg = "供应商状态已变化，请刷新后重试"
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
