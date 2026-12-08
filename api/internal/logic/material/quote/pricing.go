package quote

import (
	"context"
	"net/http"
	"strings"
	"time"

	"api/internal/svc"
	"api/internal/types"
	"api/model"
	quoteCode "api/pkg/code"

	"github.com/shopspring/decimal"
	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
)

func (l *quoteService) price(req *types.MaterialQuotePriceRequest) (resp *types.MaterialQuoteResponse, err error) {
	resp = new(types.MaterialQuoteResponse)
	if req.FinalPrice <= 0 {
		resp.Code = http.StatusBadRequest
		resp.Msg = "最终定价必须大于0"
		return resp, nil
	}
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
		resp.Msg = "已作废的报价单不能定价"
		return resp, nil
	}
	if quote.Status == quoteCode.MaterialQuoteStatusPriced {
		resp.Code = http.StatusBadRequest
		resp.Msg = "报价单已定价"
		return resp, nil
	}
	if quote.Status != quoteCode.MaterialQuoteStatusQuoted {
		resp.Code = http.StatusBadRequest
		resp.Msg = "请先提交报价后再转最终定价"
		return resp, nil
	}

	now := time.Now().Unix()
	effectiveAt := req.EffectiveAt
	if effectiveAt <= 0 {
		effectiveAt = now
	}
	totalAmount := roundMoney(req.FinalPrice)
	priceUpdate := bson.M{
		"$set": bson.M{
			"material":              quote.MaterialId,
			"customer_id":           quote.CustomerId,
			"customer_name":         quote.CustomerName,
			"price":                 req.FinalPrice,
			"creator":               contextString(l.ctx, "uid"),
			"creator_name":          contextString(l.ctx, "name"),
			"source_type":           quoteCode.MaterialPriceSourceMaterialQuote,
			"source_quote_id":       quote.Id.Hex(),
			"source_delivery_id":    quote.DeliveryId,
			"source_valid":          true,
			"source_invalid_reason": "",
			"created_at":            effectiveAt,
		},
	}
	updateSet := bson.M{
		"status":       quoteCode.MaterialQuoteStatusPriced,
		"final_price":  req.FinalPrice,
		"total_amount": totalAmount,
		"updated_at":   now,
	}
	if strings.TrimSpace(req.Remark) != "" {
		updateSet["remark"] = strings.TrimSpace(req.Remark)
		quote.Remark = strings.TrimSpace(req.Remark)
	}
	quote.Status = quoteCode.MaterialQuoteStatusPriced
	quote.FinalPrice = req.FinalPrice
	quote.TotalAmount = totalAmount
	quote.UpdatedAt = now
	if err := withTransaction(l.ctx, l.svcCtx, func(dbCtx mongo.SessionContext) error {
		// 防止同一首次交付记录被多张报价单重复转定价
		otherPricedCount, err := l.svcCtx.MaterialQuoteModel.CountDocuments(dbCtx, bson.M{
			"_id":         bson.M{"$ne": quote.Id},
			"delivery_id": quote.DeliveryId,
			"status":      quoteCode.MaterialQuoteStatusPriced,
			"$or":         activeQuoteSourceClauses(),
		})
		if err != nil {
			return err
		}
		if otherPricedCount > 0 {
			return businessError{message: "该交付记录已存在有效已定价报价单，不能重复定价"}
		}
		result, err := l.svcCtx.MaterialQuoteModel.UpdateOne(dbCtx, bson.M{
			"_id":    quote.Id,
			"status": quoteCode.MaterialQuoteStatusQuoted,
			"$or":    activeQuoteSourceClauses(),
		}, bson.M{"$set": updateSet})
		if err != nil {
			return err
		}
		if result.MatchedCount == 0 {
			return businessError{message: "报价单状态已变化，不能定价"}
		}
		if _, err := l.svcCtx.MaterialPriceModel.UpdateOne(
			dbCtx,
			bson.M{"source_quote_id": quote.Id.Hex()},
			priceUpdate,
			options.Update().SetUpsert(true),
		); err != nil {
			return err
		}
		return updateDeliveryFromQuote(dbCtx, l.svcCtx, quote, quoteCode.QuoteStatusPriced)
	}); err != nil {
		logx.WithContext(l.ctx).Errorf("报价转最终定价失败: %v", err)
		fillMutationError(resp, err)
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	resp.Data = toTypeQuote(quote)
	return resp, nil
}

func validateQuoteSave(req *types.MaterialQuoteSaveRequest) string {
	if !quoteCode.ValidQuoteMode(req.QuoteMode) {
		return "报价方式不正确"
	}
	if req.ValidFrom > 0 && req.ValidTo > 0 && req.ValidTo < req.ValidFrom {
		return "报价有效期结束时间不能早于开始时间"
	}
	if req.ProfitAmount < 0 || req.TaxRate < 0 {
		return "利润金额和税率不能小于0"
	}
	return ""
}

func buildQuoteCalculation(req *types.MaterialQuoteSaveRequest) (quoteCalculation, string) {
	var result quoteCalculation
	if req.QuoteMode == quoteCode.QuoteModeSimple {
		simplePrice := decimal.NewFromFloat(req.SimplePrice)
		if !simplePrice.GreaterThan(decimal.Zero) {
			return result, "简单报价必须填写大于0的报价"
		}
		taxAmount := simplePrice.Mul(decimal.NewFromFloat(req.TaxRate))
		computedFinalPrice := simplePrice.Add(taxAmount)
		finalPrice := computedFinalPrice
		if req.FinalPrice > 0 {
			finalPrice = decimal.NewFromFloat(req.FinalPrice)
		}
		if !finalPrice.GreaterThan(decimal.Zero) {
			return result, "简单报价最终定价必须大于0"
		}
		result.simplePrice = roundMoney(simplePrice.InexactFloat64())
		result.taxAmount = roundMoney(taxAmount.InexactFloat64())
		result.finalPrice = roundMoney(finalPrice.InexactFloat64())
		result.totalAmount = roundMoney(finalPrice.InexactFloat64())
		return result, ""
	}

	items, totalCost, msg := buildModelCostItems(req.CostItems)
	if msg != "" {
		return result, msg
	}
	totalCostDecimal := decimal.NewFromFloat(totalCost)
	profitAmount := decimal.NewFromFloat(req.ProfitAmount)
	taxAmount := totalCostDecimal.Add(profitAmount).Mul(decimal.NewFromFloat(req.TaxRate))
	computedFinalPrice := totalCostDecimal.Add(profitAmount).Add(taxAmount)
	finalPrice := computedFinalPrice
	if req.FinalPrice > 0 {
		finalPrice = decimal.NewFromFloat(req.FinalPrice)
	}
	if !finalPrice.GreaterThan(decimal.Zero) {
		return result, "详细报价必须存在启用成本项或填写最终报价"
	}

	result.costItems = items
	result.totalCost = roundMoney(totalCost)
	result.profitRate = profitRateFromAmounts(totalCost, req.ProfitAmount)
	result.profitAmount = roundMoney(profitAmount.InexactFloat64())
	result.taxAmount = roundMoney(taxAmount.InexactFloat64())
	result.finalPrice = roundMoney(finalPrice.InexactFloat64())
	result.totalAmount = roundMoney(finalPrice.InexactFloat64())
	return result, ""
}

func buildModelCostItems(input []types.MaterialQuoteCostItem) ([]model.MaterialQuoteCostItem, float64, string) {
	result := make([]model.MaterialQuoteCostItem, 0, len(input))
	totalCost := decimal.Zero
	for _, one := range input {
		if one.Amount < 0 {
			return nil, 0, "成本项金额不能小于0"
		}
		if one.Enabled && strings.TrimSpace(one.Name) == "" {
			return nil, 0, "启用的成本项必须填写名称"
		}
		amount := decimal.NewFromFloat(one.Amount)
		item := model.MaterialQuoteCostItem{
			Index:        one.Index,
			CategoryCode: strings.TrimSpace(one.CategoryCode),
			CategoryName: strings.TrimSpace(one.CategoryName),
			Name:         strings.TrimSpace(one.Name),
			Enabled:      one.Enabled,
			Custom:       one.Custom,
			Amount:       roundMoney(amount.InexactFloat64()),
			Remark:       strings.TrimSpace(one.Remark),
		}
		if item.CategoryCode == "" {
			item.CategoryCode = "other"
		}
		if item.CategoryName == "" {
			item.CategoryName = categoryName(item.CategoryCode)
		}
		if item.Enabled {
			totalCost = totalCost.Add(decimal.NewFromFloat(item.Amount))
		}
		result = append(result, item)
	}
	sortModelCostItems(result)
	return result, roundMoney(totalCost.InexactFloat64()), ""
}

func refreshDeliveryQuoteState(ctx context.Context, svcCtx *svc.ServiceContext, deliveryId string) error {
	opts := options.FindOne().SetSort(bson.D{{Key: "updated_at", Value: -1}, {Key: "created_at", Value: -1}})
	// 优先保留有效“已定价”报价单状态，避免新建/修改草稿或待定报价把已定价交付降级
	var latestPriced model.MaterialQuote
	pricedErr := svcCtx.MaterialQuoteModel.FindOne(ctx, bson.M{
		"delivery_id": deliveryId,
		"status":      quoteCode.MaterialQuoteStatusPriced,
		"$or":         activeQuoteSourceClauses(),
	}, opts).Decode(&latestPriced)
	if pricedErr == nil {
		return updateDeliveryFromQuote(ctx, svcCtx, latestPriced, quoteCode.QuoteStatusPriced)
	}
	if pricedErr != mongo.ErrNoDocuments {
		return pricedErr
	}

	var latest model.MaterialQuote
	err := svcCtx.MaterialQuoteModel.FindOne(ctx, bson.M{
		"delivery_id": deliveryId,
		"status":      bson.M{"$ne": quoteCode.MaterialQuoteStatusVoid},
		"$or":         activeQuoteSourceClauses(),
	}, opts).Decode(&latest)
	switch err {
	case nil:
		return updateDeliveryFromQuote(ctx, svcCtx, latest, deliveryQuoteStatus(latest.Status))
	case mongo.ErrNoDocuments:
		deliveryObjectId, e := primitive.ObjectIDFromHex(deliveryId)
		if e != nil {
			return e
		}
		_, e = svcCtx.CustomerMaterialDeliveryModel.UpdateByID(ctx, deliveryObjectId, bson.M{
			"$set": bson.M{
				"quote_status":    quoteCode.QuoteStatusUnquoted,
				"latest_quote_id": "",
				"latest_quote_no": "",
				"latest_price":    float64(0),
				"updated_at":      time.Now().Unix(),
			},
		})
		return e
	default:
		return err
	}
}

func updateDeliveryFromQuote(ctx context.Context, svcCtx *svc.ServiceContext, quote model.MaterialQuote, quoteStatus string) error {
	deliveryId, err := primitive.ObjectIDFromHex(quote.DeliveryId)
	if err != nil {
		return err
	}
	latestPrice := quote.FinalPrice
	if latestPrice <= 0 {
		latestPrice = quote.SimplePrice
	}
	_, err = svcCtx.CustomerMaterialDeliveryModel.UpdateByID(ctx, deliveryId, bson.M{
		"$set": bson.M{
			"quote_status":    quoteStatus,
			"latest_quote_id": quote.Id.Hex(),
			"latest_quote_no": quote.QuoteNo,
			"latest_price":    latestPrice,
			"updated_at":      time.Now().Unix(),
		},
	})
	return err
}

// Legacy documents may have no validity fields (or false with no reason). Only
// an explicit invalid source with a reason is rejected, matching read validation.
func activeQuoteSourceClauses() []bson.M {
	return []bson.M{
		{"source_valid": bson.M{"$ne": false}},
		{"source_invalid_reason": bson.M{"$in": []interface{}{"", nil}}},
	}
}

func deliveryQuoteStatus(quoteStatus string) string {
	switch quoteStatus {
	case quoteCode.MaterialQuoteStatusQuoted:
		return quoteCode.QuoteStatusQuoted
	case quoteCode.MaterialQuoteStatusPriced:
		return quoteCode.QuoteStatusPriced
	default:
		return quoteCode.QuoteStatusQuoting
	}
}
