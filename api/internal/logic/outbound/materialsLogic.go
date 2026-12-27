package outbound

import (
	"api/model"
	financeCode "api/pkg/code"
	"context"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
	"net/http"
	"strings"

	"api/internal/svc"
	"api/internal/types"

	"github.com/zeromicro/go-zero/core/logx"
)

type MaterialsLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewMaterialsLogic(ctx context.Context, svcCtx *svc.ServiceContext) *MaterialsLogic {
	return &MaterialsLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *MaterialsLogic) Materials(req *types.OutboundOrderMaterialsRequest) (resp *types.OutboundOrderMaterialsResponse, err error) {
	resp = new(types.OutboundOrderMaterialsResponse)

	//1.出库单号是否存在（同时读取 finance_status 与 customer_id，使未核价草稿明细实时跟随客户最新默认计税）
	var order model.OutboundOrder
	err = l.svcCtx.OutboundOrderModel.FindOne(
		l.ctx,
		bson.M{"code": req.OrderCode},
		options.FindOne().SetProjection(bson.M{"finance_status": 1, "customer_id": 1}),
	).Decode(&order)
	if err != nil {
		if err == mongo.ErrNoDocuments {
			resp.Code = http.StatusBadRequest
			resp.Msg = "出库单不存在"
			return resp, nil
		}
		l.Errorf("[Error]查询出库单号[%s]：%s", req.OrderCode, err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	isPendingReview := financeCode.EffectiveOutboundFinanceStatus(order.FinanceStatus) == financeCode.OutboundFinanceStatusPendingReview
	draftTaxMode := ""
	if isPendingReview {
		customerTaxMap := resolveCustomerDefaultTaxModes(l.ctx, l.svcCtx, []string{order.CustomerId})
		draftTaxMode = financeCode.ResolveDraftDocumentTaxMode(customerTaxMap[strings.TrimSpace(order.CustomerId)])
	}

	//2.查询物料列表
	opt := options.Find().SetSort(bson.D{{"index", 1}})
	cur, err := l.svcCtx.OutboundMaterialModel.Find(l.ctx, bson.M{"order_code": req.OrderCode}, opt)
	if err != nil {
		l.Errorf("[Error]查询入库单[%s]物料:%s", req.OrderCode, err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	defer cur.Close(l.ctx)

	var materials = make([]model.OutboundOrderMaterial, 0)
	if err = cur.All(l.ctx, &materials); err != nil {
		l.Errorf("[Error]解析入库单[%s]物料：%s", req.OrderCode, err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	for _, one := range materials {
		matTaxMode := financeCode.EffectiveTaxMode(one.TaxMode)
		if isPendingReview {
			matTaxMode = draftTaxMode
		}
		resp.Data = append(resp.Data, types.OutboundOrderMaterial{
			Id:             one.Id.Hex(),
			OrderCode:      one.OrderCode,
			MaterialId:     one.MaterialId,
			Index:          one.Index,
			Price:          one.Price,
			TaxMode:        matTaxMode,
			BillableAmount: financeCode.MinorToMoney(one.BillableAmountMinor),
			Name:           one.Name,
			Model:         one.Model,
			Specification: one.Specification,
			Quantity:      one.Quantity,
			Unit:          one.Unit,
			Weight:        one.Weight,
		})
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
