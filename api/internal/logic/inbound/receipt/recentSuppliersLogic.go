package receipt

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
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
	defaultRecentSupplierDays  int64 = 5
	maxRecentSupplierDays      int64 = 90
	defaultRecentSupplierLimit int64 = 5
	maxRecentSupplierLimit     int64 = 20
)

type recentSupplierAgg struct {
	SupplierId    string `bson:"_id"`
	ReceiptCount  int64  `bson:"receipt_count"`
	LastCreatedAt int64  `bson:"last_created_at"`
}

type RecentSuppliersLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
	nowFn  func() int64
}

// 近N天高频录入供应商列表（全公司口径，按入库单创建时间 created_at 统计，供仓库一步入库与财务一步录单第一步快捷点选）
func NewRecentSuppliersLogic(ctx context.Context, svcCtx *svc.ServiceContext) *RecentSuppliersLogic {
	return &RecentSuppliersLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
		nowFn:  func() int64 { return time.Now().Unix() },
	}
}

func normalizeRecentSupplierParams(days, limit int64) (int64, int64) {
	if days <= 0 {
		days = defaultRecentSupplierDays
	} else if days > maxRecentSupplierDays {
		days = maxRecentSupplierDays
	}
	if limit <= 0 {
		limit = defaultRecentSupplierLimit
	} else if limit > maxRecentSupplierLimit {
		limit = maxRecentSupplierLimit
	}
	return days, limit
}

// recentSupplierWindowStartUnix 返回包含今天在内的近 days 个北京时间自然日零点（UTC+8）。
func recentSupplierWindowStartUnix(now int64, days int64) int64 {
	if days <= 0 {
		days = defaultRecentSupplierDays
	}
	t := time.Unix(now, 0).In(inboundBeijingZone)
	todayStart := time.Date(t.Year(), t.Month(), t.Day(), 0, 0, 0, 0, inboundBeijingZone)
	return todayStart.AddDate(0, 0, -int(days-1)).Unix()
}

func assembleRecentSupplierItems(
	stats []recentSupplierAgg,
	supplierMap map[string]model.Supplier,
	limit int64,
) []types.InboundRecentSupplierItem {
	items := make([]types.InboundRecentSupplierItem, 0, limit)
	for _, st := range stats {
		if int64(len(items)) >= limit {
			break
		}
		sid := strings.TrimSpace(st.SupplierId)
		sup, ok := supplierMap[sid]
		if !ok {
			continue
		}
		items = append(items, types.InboundRecentSupplierItem{
			SupplierId:               sup.Id.Hex(),
			SupplierName:             sup.Name,
			SupplierCode:             sup.Code,
			DefaultTaxMode:           code.EffectivePartnerDefaultTaxMode(sup.DefaultTaxMode),
			OperatingEntityId:        sup.OperatingEntityId,
			OperatingEntityName:      sup.OperatingEntityName,
			OperatingEntityShortName: sup.OperatingEntityShortName,
			ReceiptCount:             st.ReceiptCount,
			LastCreatedAt:            st.LastCreatedAt,
		})
	}
	return items
}

func (l *RecentSuppliersLogic) RecentSuppliers(req *types.InboundRecentSuppliersRequest) (*types.InboundRecentSuppliersResponse, error) {
	resp := &types.InboundRecentSuppliersResponse{
		Data: make([]types.InboundRecentSupplierItem, 0),
	}

	var reqDays, reqLimit int64
	if req != nil {
		reqDays = req.Days
		reqLimit = req.Limit
	}
	days, limit := normalizeRecentSupplierParams(reqDays, reqLimit)

	now := time.Now().Unix()
	if l.nowFn != nil {
		now = l.nowFn()
	}
	windowStart := recentSupplierWindowStartUnix(now, days)
	candidateLimit := limit*2 + 5

	pipeline := mongo.Pipeline{
		{{Key: "$match", Value: bson.D{
			{Key: "created_at", Value: bson.D{{Key: "$gte", Value: windowStart}}},
			{Key: "supplier_id", Value: bson.D{{Key: "$gt", Value: ""}}},
			{Key: "status", Value: bson.D{{Key: "$ne", Value: "作废"}}},
		}}},
		{{Key: "$group", Value: bson.D{
			{Key: "_id", Value: "$supplier_id"},
			{Key: "receipt_count", Value: bson.D{{Key: "$sum", Value: 1}}},
			{Key: "last_created_at", Value: bson.D{{Key: "$max", Value: "$created_at"}}},
		}}},
		{{Key: "$sort", Value: bson.D{
			{Key: "receipt_count", Value: -1},
			{Key: "last_created_at", Value: -1},
			{Key: "_id", Value: 1},
		}}},
		{{Key: "$limit", Value: candidateLimit}},
	}

	cur, err := l.svcCtx.InboundReceiptModel.Aggregate(l.ctx, pipeline)
	if err != nil {
		l.Errorf("查询近%d天高频录入供应商聚合失败: %v", days, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	defer cur.Close(l.ctx)

	var stats []recentSupplierAgg
	if err = cur.All(l.ctx, &stats); err != nil {
		l.Errorf("解析近%d天高频录入供应商聚合结果失败: %v", days, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	if len(stats) == 0 {
		resp.Code = http.StatusOK
		resp.Msg = "成功"
		return resp, nil
	}

	supplierOIDs := make([]primitive.ObjectID, 0, len(stats))
	for _, st := range stats {
		if oid, oidErr := primitive.ObjectIDFromHex(strings.TrimSpace(st.SupplierId)); oidErr == nil && !oid.IsZero() {
			supplierOIDs = append(supplierOIDs, oid)
		}
	}
	if len(supplierOIDs) == 0 {
		resp.Code = http.StatusOK
		resp.Msg = "成功"
		return resp, nil
	}

	sCur, err := l.svcCtx.SupplierModel.Find(l.ctx, bson.M{
		"_id":    bson.M{"$in": supplierOIDs},
		"status": bson.M{"$ne": "删除"},
	})
	if err != nil {
		l.Errorf("回查高频供应商档案失败: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	defer sCur.Close(l.ctx)

	var suppliers []model.Supplier
	if err = sCur.All(l.ctx, &suppliers); err != nil {
		l.Errorf("解析高频供应商档案失败: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	supplierMap := make(map[string]model.Supplier, len(suppliers))
	for _, s := range suppliers {
		supplierMap[s.Id.Hex()] = s
	}

	resp.Data = assembleRecentSupplierItems(stats, supplierMap, limit)
	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
