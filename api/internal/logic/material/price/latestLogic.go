package price

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	financeCode "api/pkg/code"
	"context"
	"net/http"
	"sort"
	"strings"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
)

type LatestLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewLatestLogic(ctx context.Context, svcCtx *svc.ServiceContext) *LatestLogic {
	return &LatestLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

// Latest 批量查询某客户一批物料的最优参考单价（优先有效报价单，其次最新有效历史价）及历史均量。
func (l *LatestLogic) Latest(req *types.MaterialLatestPricesRequest) (*types.MaterialLatestPricesResponse, error) {
	resp := &types.MaterialLatestPricesResponse{
		Data: make([]types.MaterialLatestPriceItem, 0),
	}

	customerId := strings.TrimSpace(req.CustomerId)
	if _, err := primitive.ObjectIDFromHex(customerId); err != nil {
		resp.Code = http.StatusBadRequest
		resp.Msg = "客户参数错误"
		return resp, nil
	}

	uniqueIDs := make([]string, 0, len(req.MaterialIds))
	seen := make(map[string]struct{}, len(req.MaterialIds))
	for _, raw := range req.MaterialIds {
		id := strings.TrimSpace(raw)
		if id == "" {
			continue
		}
		if _, err := primitive.ObjectIDFromHex(id); err != nil {
			resp.Code = http.StatusBadRequest
			resp.Msg = "物料参数错误"
			return resp, nil
		}
		if _, dup := seen[id]; dup {
			continue
		}
		seen[id] = struct{}{}
		uniqueIDs = append(uniqueIDs, id)
	}
	if len(uniqueIDs) == 0 {
		resp.Code = http.StatusOK
		resp.Msg = "成功"
		return resp, nil
	}

	// 1. 批量读取客户有效价格记录
	priceCur, err := l.svcCtx.MaterialPriceModel.Find(l.ctx, bson.M{
		"customer_id":  customerId,
		"material":     bson.M{"$in": uniqueIDs},
		"source_valid": bson.M{"$ne": false},
		"price":        bson.M{"$gt": 0},
	})
	if err != nil {
		l.Errorf("批量查询客户[%s]参考单价失败: %v", customerId, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	defer priceCur.Close(l.ctx)

	var priceRows []model.MaterialPrice
	if err = priceCur.All(l.ctx, &priceRows); err != nil {
		l.Errorf("解析参考单价失败: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	pricesByMat := make(map[string][]model.MaterialPrice, len(uniqueIDs))
	for _, row := range priceRows {
		pricesByMat[row.Material] = append(pricesByMat[row.Material], row)
	}

	// 2. 批量查询该客户近期的历史发货均量（基于已签收订单，供核价异常数量提示）
	type qtyAgg struct {
		MaterialId string  `bson:"_id"`
		AvgQty     float64 `bson:"avg_qty"`
		Count      int64   `bson:"count"`
	}
	qtyStats := make(map[string]qtyAgg, len(uniqueIDs))
	if l.svcCtx.OutboundOrderModel != nil && l.svcCtx.OutboundMaterialModel != nil {
		orderCur, oErr := l.svcCtx.OutboundOrderModel.Find(l.ctx, bson.M{
			"customer_id": customerId,
			"status":      financeCode.OutboundStatusSigned,
		})
		if oErr == nil {
			defer orderCur.Close(l.ctx)
			var orderCodes []string
			for orderCur.Next(l.ctx) {
				var row struct {
					Code string `bson:"code"`
				}
				if orderCur.Decode(&row) == nil && row.Code != "" {
					orderCodes = append(orderCodes, row.Code)
				}
			}
			if len(orderCodes) > 0 {
				pipeline := mongo.Pipeline{
					{{Key: "$match", Value: bson.M{
						"order_code":  bson.M{"$in": orderCodes},
						"material_id": bson.M{"$in": uniqueIDs},
						"quantity":    bson.M{"$gt": 0},
					}}},
					{{Key: "$group", Value: bson.D{
						{Key: "_id", Value: "$material_id"},
						{Key: "avg_qty", Value: bson.D{{Key: "$avg", Value: "$quantity"}}},
						{Key: "count", Value: bson.D{{Key: "$sum", Value: 1}}},
					}}},
				}
				if aggCur, aErr := l.svcCtx.OutboundMaterialModel.Aggregate(l.ctx, pipeline); aErr == nil {
					defer aggCur.Close(l.ctx)
					var aggs []qtyAgg
					if aggCur.All(l.ctx, &aggs) == nil {
						for _, a := range aggs {
							qtyStats[a.MaterialId] = a
						}
					}
				}
			}
		}
	}

	// 3. 按每项物料选出最佳参考价（优先有效报价单，其次最新有效历史价）
	for _, mid := range uniqueIDs {
		item := types.MaterialLatestPriceItem{MaterialId: mid}
		if st, ok := qtyStats[mid]; ok {
			item.AvgQuantity = st.AvgQty
			item.DeliveryCount = st.Count
		}
		if best, ok := pickBestCustomerMaterialPrice(pricesByMat[mid]); ok {
			item.HasPrice = true
			item.Price = best.Price
			item.Since = best.CreatedAt
			item.SourceType = best.SourceType
			item.SourceQuoteId = best.SourceQuoteId
		}
		resp.Data = append(resp.Data, item)
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}

func pickBestCustomerMaterialPrice(list []model.MaterialPrice) (model.MaterialPrice, bool) {
	if len(list) == 0 {
		return model.MaterialPrice{}, false
	}
	quotes := make([]model.MaterialPrice, 0, len(list))
	others := make([]model.MaterialPrice, 0, len(list))
	for _, item := range list {
		if item.Price <= 0 {
			continue
		}
		if item.SourceType == financeCode.MaterialPriceSourceMaterialQuote {
			quotes = append(quotes, item)
		} else {
			others = append(others, item)
		}
	}
	sortByNewest := func(rows []model.MaterialPrice) {
		sort.Slice(rows, func(i, j int) bool {
			if rows[i].CreatedAt != rows[j].CreatedAt {
				return rows[i].CreatedAt > rows[j].CreatedAt
			}
			return rows[i].Id.Timestamp().After(rows[j].Id.Timestamp())
		})
	}
	if len(quotes) > 0 {
		sortByNewest(quotes)
		return quotes[0], true
	}
	if len(others) > 0 {
		sortByNewest(others)
		return others[0], true
	}
	return model.MaterialPrice{}, false
}
