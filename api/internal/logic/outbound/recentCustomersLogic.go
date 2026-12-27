package outbound

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	financeCode "api/pkg/code"
	"context"
	"net/http"
	"strings"
	"time"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
)

const (
	defaultRecentCustomerDays  int64 = 5
	maxRecentCustomerDays      int64 = 90
	defaultRecentCustomerLimit int64 = 5
	maxRecentCustomerLimit     int64 = 20
)

type recentCustomerAgg struct {
	CustomerId    string `bson:"_id"`
	OrderCount    int64  `bson:"order_count"`
	LastCreatedAt int64  `bson:"last_created_at"`
}

type RecentCustomersLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
	nowFn  func() int64
}

// 近N天高频录入客户列表（全公司口径，按出库单创建时间 created_at 统计，供极速开单与极速签收第一步快捷点选）
func NewRecentCustomersLogic(ctx context.Context, svcCtx *svc.ServiceContext) *RecentCustomersLogic {
	return &RecentCustomersLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
		nowFn:  func() int64 { return time.Now().Unix() },
	}
}

func normalizeRecentCustomerParams(days, limit int64) (int64, int64) {
	if days <= 0 {
		days = defaultRecentCustomerDays
	} else if days > maxRecentCustomerDays {
		days = maxRecentCustomerDays
	}
	if limit <= 0 {
		limit = defaultRecentCustomerLimit
	} else if limit > maxRecentCustomerLimit {
		limit = maxRecentCustomerLimit
	}
	return days, limit
}

// recentCustomerWindowStartUnix 返回包含今天在内的近 days 个北京时间自然日零点（UTC+8）。
func recentCustomerWindowStartUnix(now int64, days int64) int64 {
	if days <= 0 {
		days = defaultRecentCustomerDays
	}
	t := time.Unix(now, 0).In(outboundBeijingZone)
	todayStart := time.Date(t.Year(), t.Month(), t.Day(), 0, 0, 0, 0, outboundBeijingZone)
	return todayStart.AddDate(0, 0, -int(days-1)).Unix()
}

func assembleRecentCustomerItems(
	stats []recentCustomerAgg,
	customerMap map[string]model.Customer,
	limit int64,
) []types.OutboundRecentCustomerItem {
	items := make([]types.OutboundRecentCustomerItem, 0, limit)
	for _, st := range stats {
		if int64(len(items)) >= limit {
			break
		}
		cid := strings.TrimSpace(st.CustomerId)
		cust, ok := customerMap[cid]
		if !ok {
			continue
		}
		items = append(items, types.OutboundRecentCustomerItem{
			CustomerId:               cust.Id.Hex(),
			CustomerName:             cust.Name,
			CustomerCode:             cust.Code,
			DefaultTaxMode:           financeCode.EffectivePartnerDefaultTaxMode(cust.DefaultTaxMode),
			OperatingEntityId:        cust.OperatingEntityId,
			OperatingEntityName:      cust.OperatingEntityName,
			OperatingEntityShortName: cust.OperatingEntityShortName,
			OrderCount:               st.OrderCount,
			LastCreatedAt:            st.LastCreatedAt,
		})
	}
	return items
}

func (l *RecentCustomersLogic) RecentCustomers(req *types.OutboundRecentCustomersRequest) (*types.OutboundRecentCustomersResponse, error) {
	resp := &types.OutboundRecentCustomersResponse{
		Data: make([]types.OutboundRecentCustomerItem, 0),
	}

	var reqDays, reqLimit int64
	if req != nil {
		reqDays = req.Days
		reqLimit = req.Limit
	}
	days, limit := normalizeRecentCustomerParams(reqDays, reqLimit)

	now := time.Now().Unix()
	if l.nowFn != nil {
		now = l.nowFn()
	}
	windowStart := recentCustomerWindowStartUnix(now, days)
	candidateLimit := limit*2 + 5

	pipeline := mongo.Pipeline{
		{{Key: "$match", Value: bson.D{
			{Key: "created_at", Value: bson.D{{Key: "$gte", Value: windowStart}}},
			{Key: "customer_id", Value: bson.D{{Key: "$gt", Value: ""}}},
		}}},
		{{Key: "$group", Value: bson.D{
			{Key: "_id", Value: "$customer_id"},
			{Key: "order_count", Value: bson.D{{Key: "$sum", Value: 1}}},
			{Key: "last_created_at", Value: bson.D{{Key: "$max", Value: "$created_at"}}},
		}}},
		{{Key: "$sort", Value: bson.D{
			{Key: "order_count", Value: -1},
			{Key: "last_created_at", Value: -1},
			{Key: "_id", Value: 1},
		}}},
		{{Key: "$limit", Value: candidateLimit}},
	}

	cur, err := l.svcCtx.OutboundOrderModel.Aggregate(l.ctx, pipeline)
	if err != nil {
		l.Errorf("查询近%d天高频录入客户聚合失败: %v", days, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	defer cur.Close(l.ctx)

	var stats []recentCustomerAgg
	if err = cur.All(l.ctx, &stats); err != nil {
		l.Errorf("解析近%d天高频录入客户聚合结果失败: %v", days, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	if len(stats) == 0 {
		resp.Code = http.StatusOK
		resp.Msg = "成功"
		return resp, nil
	}

	customerOIDs := make([]primitive.ObjectID, 0, len(stats))
	for _, st := range stats {
		if oid, oidErr := primitive.ObjectIDFromHex(strings.TrimSpace(st.CustomerId)); oidErr == nil && !oid.IsZero() {
			customerOIDs = append(customerOIDs, oid)
		}
	}
	if len(customerOIDs) == 0 {
		resp.Code = http.StatusOK
		resp.Msg = "成功"
		return resp, nil
	}

	cCur, err := l.svcCtx.CustomerModel.Find(l.ctx, bson.M{
		"_id":        bson.M{"$in": customerOIDs},
		"is_deleted": bson.M{"$ne": true},
		"status":     bson.M{"$ne": "删除"},
	})
	if err != nil {
		l.Errorf("回查高频客户档案失败: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	defer cCur.Close(l.ctx)

	var customers []model.Customer
	if err = cCur.All(l.ctx, &customers); err != nil {
		l.Errorf("解析高频客户档案失败: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	customerMap := make(map[string]model.Customer, len(customers))
	for _, c := range customers {
		customerMap[c.Id.Hex()] = c
	}

	resp.Data = assembleRecentCustomerItems(stats, customerMap, limit)
	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
