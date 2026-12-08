package outbound

import (
	financeCode "api/pkg/code"
	"context"
	"strings"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
)

type distinctCollection interface {
	Distinct(context.Context, string, interface{}, ...*options.DistinctOptions) ([]interface{}, error)
}

type aggregateCollection interface {
	Aggregate(context.Context, interface{}, ...*options.AggregateOptions) (*mongo.Cursor, error)
}

// applyMaterialModelFilter resolves the outbound order codes containing the
// selected model. Kept as a thin wrapper for callers that only filter by model.
func applyMaterialModelFilter(
	ctx context.Context,
	collection distinctCollection,
	filter bson.M,
	model string,
) error {
	matched, err := applyOutboundMaterialFilter(ctx, collection, filter, model, "", "")
	if err != nil {
		return err
	}
	if !matched {
		appendAndCondition(filter, bson.M{"code": bson.M{"$in": []string{}}})
	}
	return nil
}

// applyOutboundMaterialFilter resolves outbound order predicates derived from
// outbound_material (model and pricing state). It returns matched=false when
// the material predicate matches zero orders so callers can short-circuit.
func applyOutboundMaterialFilter(
	ctx context.Context,
	collection distinctCollection,
	filter bson.M,
	model string,
	priceStatus string,
	orderType string,
) (bool, error) {
	model = strings.TrimSpace(model)
	priceStatus = strings.TrimSpace(priceStatus)
	orderType = strings.TrimSpace(orderType)

	switch priceStatus {
	case "":
		if model == "" {
			return true, nil
		}
		orderCodes, err := distinctOrderCodes(ctx, collection, bson.M{"model": model})
		if err != nil {
			return false, err
		}
		if len(orderCodes) == 0 {
			return false, nil
		}
		appendAndCondition(filter, bson.M{"code": bson.M{"$in": orderCodes}})
		return true, nil

	case financeCode.OutboundPriceFilterHasUnpriced,
		financeCode.OutboundPriceStatusUnpriced,
		financeCode.OutboundPriceStatusPartialPriced:
		// 未显式指定出库类型时，待补价筛选默认只针对计应收客户出库单（销售出库、样品出库），
		// 避免赠品、报废、损耗、生产用料等长期 0 单价单据干扰核价。
		if orderType == "" {
			appendAndCondition(filter, receivableOrderTypeFilter())
		}

		materialFilter := bson.M{"price": bson.M{"$lte": 0}}
		if model != "" {
			materialFilter["model"] = model
		}
		candidateCodes, err := distinctOrderCodes(ctx, collection, materialFilter)
		if err != nil {
			return false, err
		}
		if len(candidateCodes) == 0 {
			return false, nil
		}

		orderCodes := candidateCodes
		if priceStatus != financeCode.OutboundPriceFilterHasUnpriced {
			pricedCodes, err := distinctOrderCodes(ctx, collection, bson.M{
				"order_code": bson.M{"$in": candidateCodes},
				"price":      bson.M{"$gt": 0},
			})
			if err != nil {
				return false, err
			}
			if priceStatus == financeCode.OutboundPriceStatusPartialPriced {
				orderCodes = intersectOrderCodes(candidateCodes, pricedCodes)
			} else {
				orderCodes = excludeOrderCodes(candidateCodes, pricedCodes)
			}
			if len(orderCodes) == 0 {
				return false, nil
			}
		}

		appendAndCondition(filter, bson.M{"code": bson.M{"$in": orderCodes}})
		return true, nil

	case financeCode.OutboundPriceStatusFullyPriced:
		unpricedCodes, err := distinctOrderCodes(ctx, collection, bson.M{"price": bson.M{"$lte": 0}})
		if err != nil {
			return false, err
		}
		if model != "" {
			modelCodes, err := distinctOrderCodes(ctx, collection, bson.M{"model": model})
			if err != nil {
				return false, err
			}
			orderCodes := excludeOrderCodes(modelCodes, unpricedCodes)
			if len(orderCodes) == 0 {
				return false, nil
			}
			appendAndCondition(filter, bson.M{"code": bson.M{"$in": orderCodes}})
			return true, nil
		}
		if len(unpricedCodes) > 0 {
			appendAndCondition(filter, bson.M{"code": bson.M{"$nin": unpricedCodes}})
		}
		return true, nil

	default:
		return true, nil
	}
}

func distinctOrderCodes(
	ctx context.Context,
	collection distinctCollection,
	materialFilter bson.M,
) ([]string, error) {
	// 生产 MongoDB 集合走流式 Aggregate + $group + AllowDiskUse，避免 Distinct 命令触发 16MB 单文档响应上限。
	if agg, ok := collection.(aggregateCollection); ok {
		pipeline := mongo.Pipeline{
			{{Key: "$match", Value: materialFilter}},
			{{Key: "$group", Value: bson.D{{Key: "_id", Value: "$order_code"}}}},
		}
		cur, err := agg.Aggregate(ctx, pipeline, options.Aggregate().SetAllowDiskUse(true))
		if err != nil {
			return nil, err
		}
		defer cur.Close(ctx)

		orderCodes := make([]string, 0)
		for cur.Next(ctx) {
			var doc struct {
				ID string `bson:"_id"`
			}
			if err := cur.Decode(&doc); err != nil {
				return nil, err
			}
			if strings.TrimSpace(doc.ID) == "" {
				continue
			}
			orderCodes = append(orderCodes, doc.ID)
		}
		if err := cur.Err(); err != nil {
			return nil, err
		}
		return orderCodes, nil
	}

	values, err := collection.Distinct(ctx, "order_code", materialFilter)
	if err != nil {
		return nil, err
	}
	orderCodes := make([]string, 0, len(values))
	for _, value := range values {
		orderCode, ok := value.(string)
		if !ok || strings.TrimSpace(orderCode) == "" {
			continue
		}
		orderCodes = append(orderCodes, orderCode)
	}
	return orderCodes, nil
}

func appendAndCondition(filter bson.M, condition bson.M) {
	conditions, _ := filter["$and"].(bson.A)
	filter["$and"] = append(conditions, condition)
}

func receivableOrderTypeFilter() bson.M {
	return bson.M{
		"$or": bson.A{
			bson.M{"type_code": bson.M{"$in": []string{
				financeCode.OutboundTypeCodeSales,
				financeCode.OutboundTypeCodeSample,
			}}},
			bson.M{"type": bson.M{"$in": []string{"销售出库", "样品出库"}}},
		},
	}
}

func excludeOrderCodes(source, excluded []string) []string {
	if len(source) == 0 {
		return []string{}
	}
	if len(excluded) == 0 {
		return source
	}
	excludedSet := make(map[string]struct{}, len(excluded))
	for _, code := range excluded {
		excludedSet[code] = struct{}{}
	}
	result := make([]string, 0, len(source))
	for _, code := range source {
		if _, skip := excludedSet[code]; !skip {
			result = append(result, code)
		}
	}
	return result
}

func intersectOrderCodes(source, target []string) []string {
	if len(source) == 0 || len(target) == 0 {
		return []string{}
	}
	targetSet := make(map[string]struct{}, len(target))
	for _, code := range target {
		targetSet[code] = struct{}{}
	}
	result := make([]string, 0, len(source))
	for _, code := range source {
		if _, keep := targetSet[code]; keep {
			result = append(result, code)
		}
	}
	return result
}
