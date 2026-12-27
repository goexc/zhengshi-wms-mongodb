package outbound

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
	"api/pkg/timex"
	"context"
	"net/http"
	"regexp"
	"strings"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo/options"
)

type PageLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewPageLogic(ctx context.Context, svcCtx *svc.ServiceContext) *PageLogic {
	return &PageLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func buildOutboundListFilterAndSort(
	ctx context.Context,
	svcCtx *svc.ServiceContext,
	req *types.OutboundOrdersRequest,
) (bson.M, bson.D, bool, error) {
	filter := bson.M{}
	if strings.TrimSpace(req.Code) != "" {
		regex := bson.M{"$regex": primitive.Regex{Pattern: regexp.QuoteMeta(strings.TrimSpace(req.Code)), Options: "i"}}
		filter["code"] = regex
	}

	if req.PendingFinance == 1 {
		// 待核价队列：已签收 且（尚未财务核验 或 属于应计类型且仍存在未定价行）
		filter["status"] = code.OutboundStatusSigned
		appendAndCondition(filter, bson.M{
			"$or": bson.A{
				bson.M{"finance_status": code.OutboundFinanceStatusPendingReview},
				bson.M{
					"$and": bson.A{
						receivableOrderTypeFilter(),
						bson.M{"$or": bson.A{
							bson.M{"price_status": bson.M{"$in": []string{code.OutboundPriceStatusUnpriced, code.OutboundPriceStatusPartialPriced}}},
							bson.M{"unpriced_line_count": bson.M{"$gt": 0}},
						}},
					},
				},
			},
		})
	} else if statuses := code.OutboundStatusRange(req.Status); statuses != nil {
		filter["status"] = bson.M{"$in": statuses}
	}

	switch strings.TrimSpace(req.FinanceStatus) {
	case code.OutboundFinanceStatusPendingReview:
		appendAndCondition(filter, bson.M{"finance_status": code.OutboundFinanceStatusPendingReview})
	case code.OutboundFinanceStatusApproved:
		appendAndCondition(filter, bson.M{
			"$or": bson.A{
				bson.M{"finance_status": code.OutboundFinanceStatusApproved},
				bson.M{"finance_status": bson.M{"$exists": false}},
				bson.M{"finance_status": ""},
			},
		})
	}

	if strings.TrimSpace(req.Type) != "" {
		filter["type"] = strings.TrimSpace(req.Type)
	}

	if strings.TrimSpace(req.CustomerId) != "" {
		filter["customer_id"] = strings.TrimSpace(req.CustomerId)
	}
	if entityID := strings.TrimSpace(req.OperatingEntityId); entityID != "" {
		filter["operating_entity_id"] = entityID
	}

	matched, err := applyOutboundMaterialFilter(ctx, svcCtx.OutboundMaterialModel, filter, req.Model, req.PriceStatus, req.Type)
	if err != nil {
		return nil, nil, false, err
	}
	if !matched {
		return nil, nil, false, nil
	}

	startUnix, endUnix, err := timex.ParseDateRange(req.StartTime, req.EndTime, false)
	if err != nil {
		return nil, nil, false, err
	}
	switch {
	case startUnix > 0 && endUnix > 0:
		filter["receipt_time"] = bson.M{"$gte": startUnix, "$lte": endUnix}
	case startUnix == 0 && endUnix > 0:
		filter["receipt_time"] = bson.M{"$lte": endUnix}
	case startUnix > 0 && endUnix == 0:
		filter["receipt_time"] = bson.M{"$gte": startUnix}
	}

	sortOrder := bson.D{{Key: "receipt_time", Value: -1}, {Key: "created_at", Value: -1}, {Key: "_id", Value: -1}}
	if strings.TrimSpace(req.Status) == code.OutboundStatusDispatched {
		sortOrder = bson.D{{Key: "departure_time", Value: -1}, {Key: "created_at", Value: -1}, {Key: "_id", Value: -1}}
	}
	return filter, sortOrder, true, nil
}

func (l *PageLogic) Page(req *types.OutboundOrdersRequest) (resp *types.OutboundOrdersResponse, err error) {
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
	for _, one := range receipts {
		list = append(list, toOutboundOrderItem(one, customerTaxMap[strings.TrimSpace(one.CustomerId)]))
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

func splitNonEmptyAnnex(raw string) []string {
	raw = strings.TrimSpace(raw)
	if raw == "" {
		return nil
	}
	parts := strings.Split(raw, ",")
	out := make([]string, 0, len(parts))
	for _, p := range parts {
		if trimmed := strings.TrimSpace(p); trimmed != "" {
			out = append(out, trimmed)
		}
	}
	if len(out) == 0 {
		return nil
	}
	return out
}
