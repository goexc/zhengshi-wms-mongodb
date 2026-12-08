package quote

import (
	"net/http"
	"strings"
	"time"

	"api/internal/types"
	"api/model"
	quoteCode "api/pkg/code"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
)

func (l *quoteService) save(req *types.MaterialQuoteSaveRequest) (resp *types.MaterialQuoteResponse, err error) {
	resp = new(types.MaterialQuoteResponse)
	if msg := validateQuoteSave(req); msg != "" {
		resp.Code = http.StatusBadRequest
		resp.Msg = msg
		return resp, nil
	}
	if strings.TrimSpace(req.Id) == "" {
		return l.create(req)
	}
	return l.update(req)
}

func (l *quoteService) create(req *types.MaterialQuoteSaveRequest) (*types.MaterialQuoteResponse, error) {
	resp := new(types.MaterialQuoteResponse)
	delivery, ok := l.findDelivery(req.DeliveryId, resp)
	if !ok {
		return resp, nil
	}

	calculation, msg := buildQuoteCalculation(req)
	if msg != "" {
		resp.Code = http.StatusBadRequest
		resp.Msg = msg
		return resp, nil
	}

	now := time.Now().Unix()
	quote := model.MaterialQuote{
		Id:                    primitive.NewObjectID(),
		QuoteNo:               newQuoteNo(),
		CustomerId:            delivery.CustomerId,
		CustomerName:          delivery.CustomerName,
		MaterialId:            delivery.MaterialId,
		MaterialName:          delivery.MaterialName,
		MaterialModel:         delivery.MaterialModel,
		MaterialSpecification: delivery.MaterialSpecification,
		MaterialUnit:          delivery.MaterialUnit,
		DeliveryId:            delivery.Id.Hex(),
		SourceOrderCode:       delivery.FirstDeliveryOrderCode,
		QuoteMode:             strings.TrimSpace(req.QuoteMode),
		Status:                quoteCode.MaterialQuoteStatusDraft,
		SourceValid:           true,
		Currency:              quoteCurrency(req.Currency),
		CostItems:             calculation.costItems,
		SimplePrice:           calculation.simplePrice,
		TotalCost:             calculation.totalCost,
		ProfitRate:            calculation.profitRate,
		ProfitAmount:          calculation.profitAmount,
		TaxRate:               req.TaxRate,
		TaxAmount:             calculation.taxAmount,
		FinalPrice:            calculation.finalPrice,
		TotalAmount:           calculation.totalAmount,
		ValidFrom:             req.ValidFrom,
		ValidTo:               req.ValidTo,
		Remark:                strings.TrimSpace(req.Remark),
		CreatorId:             contextString(l.ctx, "uid"),
		CreatorName:           contextString(l.ctx, "name"),
		CreatedAt:             now,
		UpdatedAt:             now,
	}
	if err := withTransaction(l.ctx, l.svcCtx, func(dbCtx mongo.SessionContext) error {
		var current model.CustomerMaterialDelivery
		if err := l.svcCtx.CustomerMaterialDeliveryModel.FindOne(dbCtx, bson.M{
			"_id": delivery.Id, "$or": activeQuoteSourceClauses(),
			"first_delivery_order_code": quote.SourceOrderCode,
		}).Decode(&current); err != nil {
			if err == mongo.ErrNoDocuments {
				return businessError{message: "首次交付来源已变化，请刷新后重新生成报价"}
			}
			return err
		}
		var sourceOrder model.OutboundOrder
		if err := l.svcCtx.OutboundOrderModel.FindOne(dbCtx, bson.M{
			"code": quote.SourceOrderCode, "is_deleted": bson.M{"$ne": true},
			"customer_id": quote.CustomerId,
			"status":      bson.M{"$in": []string{"已出库", "已签收"}},
		}).Decode(&sourceOrder); err != nil {
			if err == mongo.ErrNoDocuments {
				return businessError{message: "来源出库单已删除、失效或客户不一致，不能生成报价"}
			}
			return err
		}
		if err := l.svcCtx.OutboundMaterialModel.FindOne(dbCtx, bson.M{
			"order_code": sourceOrder.Code, "material_id": quote.MaterialId,
		}).Err(); err != nil {
			if err == mongo.ErrNoDocuments {
				return businessError{message: "来源出库单不包含当前报价物料，请刷新后重新生成报价"}
			}
			return err
		}
		quote.SourceOrderId = sourceOrder.Id.Hex()
		if _, err := l.svcCtx.MaterialQuoteModel.InsertOne(dbCtx, &quote); err != nil {
			return err
		}
		return refreshDeliveryQuoteState(dbCtx, l.svcCtx, quote.DeliveryId)
	}); err != nil {
		logx.WithContext(l.ctx).Errorf("创建物料报价单失败: %v", err)
		fillMutationError(resp, err)
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	resp.Data = toTypeQuote(quote)
	return resp, nil
}

func (l *quoteService) update(req *types.MaterialQuoteSaveRequest) (*types.MaterialQuoteResponse, error) {
	resp := new(types.MaterialQuoteResponse)
	quote, ok := findQuoteById(l.ctx, l.svcCtx, req.Id, resp)
	if !ok {
		return resp, nil
	}
	if msg, e := l.validateQuoteActive(quote); e != nil {
		logx.WithContext(l.ctx).Errorf("校验物料报价单[%s]来源首次交付记录失败: %v", req.Id, e)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	} else if msg != "" {
		resp.Code = http.StatusBadRequest
		resp.Msg = msg
		return resp, nil
	}
	if quote.Status == quoteCode.MaterialQuoteStatusPriced || quote.Status == quoteCode.MaterialQuoteStatusVoid {
		resp.Code = http.StatusBadRequest
		resp.Msg = "已定价或已作废的报价单不能修改"
		return resp, nil
	}

	calculation, msg := buildQuoteCalculation(req)
	if msg != "" {
		resp.Code = http.StatusBadRequest
		resp.Msg = msg
		return resp, nil
	}

	now := time.Now().Unix()
	update := bson.M{
		"$set": bson.M{
			"quote_mode":    strings.TrimSpace(req.QuoteMode),
			"status":        quoteCode.MaterialQuoteStatusDraft,
			"currency":      quoteCurrency(req.Currency),
			"cost_items":    calculation.costItems,
			"simple_price":  calculation.simplePrice,
			"total_cost":    calculation.totalCost,
			"profit_rate":   calculation.profitRate,
			"profit_amount": calculation.profitAmount,
			"tax_rate":      req.TaxRate,
			"tax_amount":    calculation.taxAmount,
			"final_price":   calculation.finalPrice,
			"total_amount":  calculation.totalAmount,
			"valid_from":    req.ValidFrom,
			"valid_to":      req.ValidTo,
			"remark":        strings.TrimSpace(req.Remark),
			"updated_at":    now,
		},
	}
	if err := withTransaction(l.ctx, l.svcCtx, func(dbCtx mongo.SessionContext) error {
		result, err := l.svcCtx.MaterialQuoteModel.UpdateOne(dbCtx, bson.M{
			"_id":    quote.Id,
			"status": bson.M{"$nin": []string{quoteCode.MaterialQuoteStatusPriced, quoteCode.MaterialQuoteStatusVoid}},
			"$or":    activeQuoteSourceClauses(),
		}, update)
		if err != nil {
			return err
		}
		if result.MatchedCount == 0 {
			return businessError{message: "报价单状态已变化，不能修改"}
		}
		return refreshDeliveryQuoteState(dbCtx, l.svcCtx, quote.DeliveryId)
	}); err != nil {
		logx.WithContext(l.ctx).Errorf("更新物料报价单[%s]失败: %v", req.Id, err)
		fillMutationError(resp, err)
		return resp, nil
	}

	quote.QuoteMode = strings.TrimSpace(req.QuoteMode)
	quote.Status = quoteCode.MaterialQuoteStatusDraft
	quote.Currency = quoteCurrency(req.Currency)
	quote.CostItems = calculation.costItems
	quote.SimplePrice = calculation.simplePrice
	quote.TotalCost = calculation.totalCost
	quote.ProfitRate = calculation.profitRate
	quote.ProfitAmount = calculation.profitAmount
	quote.TaxRate = req.TaxRate
	quote.TaxAmount = calculation.taxAmount
	quote.FinalPrice = calculation.finalPrice
	quote.TotalAmount = calculation.totalAmount
	quote.ValidFrom = req.ValidFrom
	quote.ValidTo = req.ValidTo
	quote.Remark = strings.TrimSpace(req.Remark)
	quote.UpdatedAt = now

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	resp.Data = toTypeQuote(quote)
	return resp, nil
}

func (l *quoteService) submit(req *types.MaterialQuoteIdRequest) (resp *types.MaterialQuoteResponse, err error) {
	resp = new(types.MaterialQuoteResponse)
	quote, ok := findQuoteById(l.ctx, l.svcCtx, req.Id, resp)
	if !ok {
		return resp, nil
	}
	if msg, e := l.validateQuoteActive(quote); e != nil {
		logx.WithContext(l.ctx).Errorf("校验物料报价单[%s]来源首次交付记录失败: %v", req.Id, e)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	} else if msg != "" {
		resp.Code = http.StatusBadRequest
		resp.Msg = msg
		return resp, nil
	}
	if quote.Status == quoteCode.MaterialQuoteStatusVoid {
		resp.Code = http.StatusBadRequest
		resp.Msg = "已作废的报价单不能提交"
		return resp, nil
	}
	if quote.Status == quoteCode.MaterialQuoteStatusPriced {
		resp.Code = http.StatusBadRequest
		resp.Msg = "已定价的报价单不能重复提交"
		return resp, nil
	}

	now := time.Now().Unix()
	if err := withTransaction(l.ctx, l.svcCtx, func(dbCtx mongo.SessionContext) error {
		result, err := l.svcCtx.MaterialQuoteModel.UpdateOne(dbCtx, bson.M{
			"_id":    quote.Id,
			"status": bson.M{"$nin": []string{quoteCode.MaterialQuoteStatusPriced, quoteCode.MaterialQuoteStatusVoid}},
			"$or":    activeQuoteSourceClauses(),
		}, bson.M{
			"$set": bson.M{
				"status":     quoteCode.MaterialQuoteStatusQuoted,
				"updated_at": now,
			},
		})
		if err != nil {
			return err
		}
		if result.MatchedCount == 0 {
			return businessError{message: "报价单状态已变化，不能提交"}
		}
		quote.Status = quoteCode.MaterialQuoteStatusQuoted
		quote.UpdatedAt = now
		return refreshDeliveryQuoteState(dbCtx, l.svcCtx, quote.DeliveryId)
	}); err != nil {
		logx.WithContext(l.ctx).Errorf("提交物料报价单[%s]失败: %v", req.Id, err)
		fillMutationError(resp, err)
		return resp, nil
	}
	quote.Status = quoteCode.MaterialQuoteStatusQuoted
	quote.UpdatedAt = now

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	resp.Data = toTypeQuote(quote)
	return resp, nil
}

func (l *quoteService) void(req *types.MaterialQuoteIdRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)
	quote, ok := findQuoteById(l.ctx, l.svcCtx, req.Id, &types.MaterialQuoteResponse{})
	if !ok {
		resp.Code = http.StatusBadRequest
		resp.Msg = "报价单不存在"
		return resp, nil
	}
	if quote.Status == quoteCode.MaterialQuoteStatusPriced {
		resp.Code = http.StatusBadRequest
		resp.Msg = "已定价的报价单不能作废"
		return resp, nil
	}
	if quote.Status == quoteCode.MaterialQuoteStatusVoid {
		resp.Code = http.StatusOK
		resp.Msg = "成功"
		return resp, nil
	}

	if err := withTransaction(l.ctx, l.svcCtx, func(dbCtx mongo.SessionContext) error {
		result, err := l.svcCtx.MaterialQuoteModel.UpdateOne(dbCtx, bson.M{
			"_id":    quote.Id,
			"status": bson.M{"$nin": []string{quoteCode.MaterialQuoteStatusPriced, quoteCode.MaterialQuoteStatusVoid}},
		}, bson.M{
			"$set": bson.M{
				"status":     quoteCode.MaterialQuoteStatusVoid,
				"updated_at": time.Now().Unix(),
			},
		})
		if err != nil {
			return err
		}
		if result.MatchedCount == 0 {
			return businessError{message: "报价单状态已变化，不能作废"}
		}
		return refreshDeliveryQuoteState(dbCtx, l.svcCtx, quote.DeliveryId)
	}); err != nil {
		logx.WithContext(l.ctx).Errorf("作废物料报价单[%s]失败: %v", req.Id, err)
		if isBusinessError(err) {
			resp.Code = http.StatusBadRequest
			resp.Msg = err.Error()
		} else {
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
		}
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
