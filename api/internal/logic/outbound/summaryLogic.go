package outbound

import (
	"api/model"
	"context"
	"errors"
	"net/http"
	"strings"
	"time"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"

	"api/internal/svc"
	"api/internal/types"

	"github.com/zeromicro/go-zero/core/logx"
)

var shanghaiTZ = loadShanghaiLocation()

func loadShanghaiLocation() *time.Location {
	loc, err := time.LoadLocation("Asia/Shanghai")
	if err != nil {
		return time.FixedZone("CST", 8*3600)
	}
	return loc
}

type SummaryLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewSummaryLogic(ctx context.Context, svcCtx *svc.ServiceContext) *SummaryLogic {
	return &SummaryLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *SummaryLogic) Summary(req *types.OutboundSummaryRequest) (resp *types.OutboundSummaryResponse, err error) {
	resp = new(types.OutboundSummaryResponse)
	resp.Data = make([]types.OutboundOrderRecord, 0)

	//1.确定起止时间（统一按 Asia/Shanghai 业务自然日边界）
	year, month, day := time.Unix(req.StartDate, 0).In(shanghaiTZ).Date()
	startDate := time.Date(year, month, day, 0, 0, 0, 0, shanghaiTZ).Unix()
	year, month, day = time.Unix(req.EndDate, 0).In(shanghaiTZ).Date()
	endDate := time.Date(year, month, day+1, 0, 0, -1, 0, shanghaiTZ).Unix()

	//2.客户是否存在
	customerId, e := primitive.ObjectIDFromHex(req.CustomerId)
	if e != nil {
		resp.Code = http.StatusBadRequest
		resp.Msg = "客户不存在"
		return resp, nil
	}
	var customer model.Customer
	err = l.svcCtx.CustomerModel.FindOne(l.ctx, bson.M{"_id": customerId}).Decode(&customer)
	if err != nil {
		if errors.Is(err, mongo.ErrNoDocuments) {
			resp.Code = http.StatusBadRequest
			resp.Msg = "客户不存在"
			return resp, nil
		}

		l.Errorf("查询客户[%s]失败: %v", req.CustomerId, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	//3.查询出库单
	orderFilter := bson.M{
		"customer_id":  req.CustomerId,
		"receipt_time": bson.M{"$gte": startDate, "$lte": endDate},
	}
	if entityID := strings.TrimSpace(req.OperatingEntityId); entityID != "" {
		orderFilter["operating_entity_id"] = entityID
	}
	cur, err := l.svcCtx.OutboundOrderModel.Find(l.ctx, orderFilter)
	if err != nil {
		l.Errorf("查询客户[%s]出库单列表失败: %v", customer.Name, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}
	defer cur.Close(l.ctx)

	var orders = make([]model.OutboundOrder, 0)
	if err = cur.All(l.ctx, &orders); err != nil {
		l.Errorf("解析客户[%s]出库单列表失败: %v", customer.Name, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}
	if len(orders) == 0 {
		resp.Code = http.StatusOK
		resp.Msg = "成功"
		return resp, nil
	}

	var orderMap = make(map[string]model.OutboundOrder, len(orders))
	var ordersCode = make([]string, 0, len(orders))
	for _, one := range orders {
		orderMap[one.Code] = one
		ordersCode = append(ordersCode, one.Code)
	}

	//4.查询出库单物料列表
	matCur, err := l.svcCtx.OutboundMaterialModel.Find(l.ctx, bson.M{"order_code": bson.M{"$in": ordersCode}})
	if err != nil {
		l.Errorf("查询客户[%s]出库单物料列表失败: %v", customer.Name, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}
	defer matCur.Close(l.ctx)

	var materials = make([]model.OutboundOrderMaterial, 0)
	if err = matCur.All(l.ctx, &materials); err != nil {
		l.Errorf("解析客户[%s]出库单物料列表失败: %v", customer.Name, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}

	for _, material := range materials {
		ord := orderMap[material.OrderCode]
		resp.Data = append(resp.Data, types.OutboundOrderRecord{
			Code:                     material.OrderCode,
			OperatingEntityId:        ord.OperatingEntityId,
			OperatingEntityName:      ord.OperatingEntityName,
			OperatingEntityShortName: ord.OperatingEntityShortName,
			ReceiptDate:              ord.ReceiptTime,
			DepartureDate:            ord.DepartureTime,
			OutboundOrderMaterial: types.OutboundOrderMaterial{
				Id:            material.Id.Hex(),
				OrderCode:     material.OrderCode,
				MaterialId:    material.MaterialId,
				Index:         material.Index,
				Price:         material.Price,
				Name:          material.Name,
				Model:         material.Model,
				Specification: material.Specification,
				Quantity:      material.Quantity,
				Unit:          material.Unit,
				Weight:        material.Weight,
			},
		})
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
