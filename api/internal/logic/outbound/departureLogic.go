package outbound

import (
	materialdelivery "api/internal/logic/material/delivery"
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"context"
	"fmt"
	"net/http"
	"strings"
	"time"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
)

type DepartureLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewDepartureLogic(ctx context.Context, svcCtx *svc.ServiceContext) *DepartureLogic {
	return &DepartureLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *DepartureLogic) Departure(req *types.OutboundOrderDepartureRequest) (resp *types.BaseResponse, err error) {
	return runOutboundMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewDepartureLogic(ctx, l.svcCtx).departure(req)
	})
}

func (l *DepartureLogic) departure(req *types.OutboundOrderDepartureRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)
	orderCode := strings.TrimSpace(req.Code)

	//1.查询出库单
	singleRes := l.svcCtx.OutboundOrderModel.FindOne(l.ctx, bson.M{"code": orderCode})
	switch singleRes.Err() {
	case nil:
	case mongo.ErrNoDocuments:
		resp.Code = http.StatusBadRequest
		resp.Msg = "出库单不存在"
		return resp, nil
	default:
		l.Errorf("查询出库单[%s]: %v", orderCode, singleRes.Err())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}

	var order model.OutboundOrder
	if err = singleRes.Decode(&order); err != nil {
		l.Errorf("解析出库单[%s]: %v", orderCode, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	//1.2 出库单状态必须是“已拣货”、“已打包”、“已称重”
	switch order.Status {
	case "预发货", "待拣货":
		resp.Msg = fmt.Sprintf("%s出库单无法出库", order.Status)
		resp.Code = http.StatusBadRequest
		return resp, nil
	case "已拣货", "已打包", "已称重":
	default:
		resp.Msg = "不能重复出库"
		resp.Code = http.StatusBadRequest
		return resp, nil
	}

	//2.承运商是否存在
	var carrier model.Carrier
	carrierIdHex := strings.TrimSpace(req.CarrierId)
	if carrierIdHex != "" {
		carrierId, idErr := primitive.ObjectIDFromHex(carrierIdHex)
		if idErr != nil {
			resp.Code = http.StatusBadRequest
			resp.Msg = "承运商参数错误"
			return resp, nil
		}
		singleRes = l.svcCtx.CarrierModel.FindOne(l.ctx, bson.M{"_id": carrierId})
		switch singleRes.Err() {
		case nil:
			if err = singleRes.Decode(&carrier); err != nil {
				l.Errorf("承运商[%s]解析: %v", carrierIdHex, err)
				resp.Code = http.StatusInternalServerError
				resp.Msg = "服务器内部错误"
				return resp, nil
			}
		case mongo.ErrNoDocuments:
			resp.Code = http.StatusBadRequest
			resp.Msg = "承运商不存在"
			return resp, nil
		default:
			l.Errorf("承运商查询[%s]: %v", carrierIdHex, singleRes.Err())
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
	}

	//3.查询发货单物料，用于重算含运费总金额及维护客户首次交付记录
	cur, err := l.svcCtx.OutboundMaterialModel.Find(l.ctx, bson.M{"order_code": orderCode})
	if err != nil {
		l.Errorf("查询出库单[%s]物料列表: %v", orderCode, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	defer cur.Close(l.ctx)

	var materials []model.OutboundOrderMaterial
	if err = cur.All(l.ctx, &materials); err != nil {
		l.Errorf("解析出库单[%s]物料列表: %v", orderCode, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	deliveredOrder := order
	deliveredOrder.Status = "已出库"
	deliveredOrder.CarrierId = carrierIdHex
	deliveredOrder.CarrierName = carrier.Name
	deliveredOrder.CarrierCost = req.CarrierCost
	deliveredOrder.OtherCost = req.OtherCost
	deliveredOrder.DepartureTime = req.DepartureTime
	totalAmount, _ := computeOutboundPricing(deliveredOrder, materials)
	deliveredOrder.TotalAmount = totalAmount.InexactFloat64()

	//4.修改发货单状态：“已拣货”、“已打包”、“已称重”->“已出库”
	update := bson.M{
		"$set": bson.M{
			"status":         "已出库",
			"carrier_id":     carrierIdHex,
			"carrier_name":   carrier.Name,
			"carrier_cost":   req.CarrierCost,
			"other_cost":     req.OtherCost,
			"total_amount":   deliveredOrder.TotalAmount,
			"departure_time": req.DepartureTime,
			"updated_at":     time.Now().Unix(),
		},
		"$inc": bson.M{"revision_no": int64(1)},
	}
	updateRes, err := l.svcCtx.OutboundOrderModel.UpdateOne(l.ctx, outboundStateFilter(order), update)
	if err != nil {
		l.Errorf("更新出库单[%s]状态(已出库): %v", orderCode, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	if updateRes.MatchedCount != 1 {
		resp.Code = http.StatusConflict
		resp.Msg = "出库单状态已变化，请刷新后重试"
		return resp, nil
	}

	if err = materialdelivery.SyncCustomerMaterialDeliveries(l.ctx, l.svcCtx, deliveredOrder, materials); err != nil {
		l.Errorf("维护出库单[%s]客户物料首次交付记录: %v", orderCode, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "维护客户物料首次交付记录失败"
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
