package outbound

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
	"api/pkg/timex"
	"context"
	"net/http"
	"strings"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/mongo/options"
)

type Page2Logic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewPage2Logic(ctx context.Context, svcCtx *svc.ServiceContext) *Page2Logic {
	return &Page2Logic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *Page2Logic) Page2(req *types.OutboundOrdersRequest) (resp *types.OutboundOrdersResponse, err error) {
	resp = new(types.OutboundOrdersResponse)

	if _, _, rangeErr := timex.ParseDateRange(req.StartTime, req.EndTime, false); rangeErr != nil {
		resp.Code = http.StatusBadRequest
		resp.Msg = rangeErr.Error()
		return resp, nil
	}

	filter, sortOrder, matched, err := buildOutboundListFilterAndSort(l.ctx, l.svcCtx, req)
	if err != nil {
		l.Errorf("按物料条件筛选出库单失败: %s", err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	if !matched {
		resp.Data.List = make([]types.OutboundOrderItem, 0)
		resp.Data.Total = 0
		resp.Code = http.StatusOK
		resp.Msg = "成功"
		return resp, nil
	}

	opt := options.Find().
		SetSort(sortOrder).
		SetSkip((req.Page - 1) * req.Size).
		SetLimit(req.Size)

	cur, err := l.svcCtx.OutboundOrderModel.Find(l.ctx, filter, opt)
	if err != nil {
		l.Errorf("查询出库单分页: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	defer cur.Close(l.ctx)

	var receipts = make([]model.OutboundOrder, 0)
	if err = cur.All(l.ctx, &receipts); err != nil {
		l.Errorf("解析出库单分页: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	customerIDs := make([]string, 0, len(receipts))
	for _, one := range receipts {
		customerIDs = append(customerIDs, one.CustomerId)
	}
	customerTaxMap := resolveCustomerDefaultTaxModes(l.ctx, l.svcCtx, customerIDs)

	list := make([]types.OutboundOrderItem, 0, len(receipts))
	codes := make([]string, 0, len(receipts))
	pendingDraftTaxModes := make(map[string]string, len(receipts))
	for _, one := range receipts {
		item := toOutboundOrderItem(one, customerTaxMap[strings.TrimSpace(one.CustomerId)])
		if item.FinanceStatus == code.OutboundFinanceStatusPendingReview {
			pendingDraftTaxModes[one.Code] = item.TaxMode
		}
		list = append(list, item)
		codes = append(codes, one.Code)
	}

	if len(codes) > 0 {
		mOpt := options.Find().SetSort(bson.D{{Key: "index", Value: 1}})
		mCur, mErr := l.svcCtx.OutboundMaterialModel.Find(l.ctx, bson.M{"order_code": bson.M{"$in": codes}}, mOpt)
		if mErr != nil {
			l.Errorf("查询出库单物料明细: %v", mErr)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
		defer mCur.Close(l.ctx)

		var ms []model.OutboundOrderMaterial
		if mErr = mCur.All(l.ctx, &ms); mErr != nil {
			l.Errorf("解析出库单物料明细: %v", mErr)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}

		byCode := make(map[string][]types.OutboundOrderMaterial, len(codes))
		for _, m := range ms {
			matTaxMode := code.EffectiveTaxMode(m.TaxMode)
			if draftTaxMode, isPending := pendingDraftTaxModes[m.OrderCode]; isPending {
				matTaxMode = draftTaxMode
			}
			byCode[m.OrderCode] = append(byCode[m.OrderCode], types.OutboundOrderMaterial{
				Id:             m.Id.Hex(),
				OrderCode:      m.OrderCode,
				MaterialId:     m.MaterialId,
				Index:          m.Index,
				Name:           m.Name,
				Model:          m.Model,
				Specification:  m.Specification,
				Price:          m.Price,
				TaxMode:        matTaxMode,
				BillableAmount: code.MinorToMoney(m.BillableAmountMinor),
				Quantity:       m.Quantity,
				Weight:         m.Weight,
				Unit:           m.Unit,
			})
		}
		for idx := range list {
			if rows, ok := byCode[list[idx].Code]; ok {
				list[idx].Materials = rows
			}
		}
	}

	resp.Data.List = list

	resp.Data.Total, err = l.svcCtx.OutboundOrderModel.CountDocuments(l.ctx, filter)
	if err != nil {
		l.Errorf("查询出库单数量: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
