package receipt

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
	"context"
	"net/http"
	"sort"
	"strings"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo/options"
)

type PartnerMaterialsLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewPartnerMaterialsLogic(ctx context.Context, svcCtx *svc.ServiceContext) *PartnerMaterialsLogic {
	return &PartnerMaterialsLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

// PartnerMaterials 查询往来单位历史常供/常退货物料（供仓库录单快捷勾选）：
// - 采购/外协入库（或提供 supplier_id）：按供应商历史入库单统计频次与最近入库时间；
// - 退货入库（或提供 customer_id）：按客户历史出库单（优先已签收）统计频次与最近交付时间。
func (l *PartnerMaterialsLogic) PartnerMaterials(req *types.InboundPartnerMaterialsRequest) (*types.InboundPartnerMaterialsResponse, error) {
	resp := &types.InboundPartnerMaterialsResponse{
		Code: http.StatusOK,
		Msg:  "成功",
		Data: make([]types.InboundPartnerMaterialItem, 0),
	}

	limit := req.Limit
	if limit <= 0 {
		limit = 60
	}
	if limit > 200 {
		limit = 200
	}
	kw := strings.ToLower(strings.TrimSpace(req.Keyword))

	type stat struct {
		count    int64
		lastTime int64
	}
	stats := make(map[string]*stat)

	supplierID := strings.TrimSpace(req.SupplierId)
	customerID := strings.TrimSpace(req.CustomerId)
	isReturn := code.IsCustomerReturnInboundType(req.Type) || (supplierID == "" && customerID != "")

	if isReturn {
		if customerID == "" {
			return resp, nil
		}
		if _, err := primitive.ObjectIDFromHex(customerID); err != nil {
			resp.Code = http.StatusBadRequest
			resp.Msg = "客户参数错误"
			return resp, nil
		}
		// 查客户历史出库单（最多近 300 张，按时间倒序）
		orderCur, err := l.svcCtx.OutboundOrderModel.Find(
			l.ctx,
			bson.M{"customer_id": customerID},
			options.Find().
				SetProjection(bson.M{"code": 1, "receipt_time": 1, "departure_time": 1, "created_at": 1}).
				SetSort(bson.D{{Key: "departure_time", Value: -1}, {Key: "_id", Value: -1}}).
				SetLimit(300),
		)
		if err != nil {
			l.Errorf("查询客户[%s]历史出库单失败: %v", customerID, err)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
		orderTimeMap := make(map[string]int64)
		orderCodes := make([]string, 0)
		for orderCur.Next(l.ctx) {
			var row struct {
				Code          string `bson:"code"`
				ReceiptTime   int64  `bson:"receipt_time"`
				DepartureTime int64  `bson:"departure_time"`
				CreatedAt     int64  `bson:"created_at"`
			}
			if orderCur.Decode(&row) == nil && row.Code != "" {
				ts := row.ReceiptTime
				if ts <= 0 {
					ts = row.DepartureTime
				}
				if ts <= 0 {
					ts = row.CreatedAt
				}
				orderTimeMap[row.Code] = ts
				orderCodes = append(orderCodes, row.Code)
			}
		}
		_ = orderCur.Close(l.ctx)

		if len(orderCodes) > 0 {
			matCur, err := l.svcCtx.OutboundMaterialModel.Find(
				l.ctx,
				bson.M{"order_code": bson.M{"$in": orderCodes}},
				options.Find().SetProjection(bson.M{"material_id": 1, "order_code": 1}),
			)
			if err != nil {
				l.Errorf("查询客户[%s]历史出库物料失败: %v", customerID, err)
				resp.Code = http.StatusInternalServerError
				resp.Msg = "服务器内部错误"
				return resp, nil
			}
			for matCur.Next(l.ctx) {
				var row struct {
					MaterialId string `bson:"material_id"`
					OrderCode  string `bson:"order_code"`
				}
				if matCur.Decode(&row) == nil && row.MaterialId != "" {
					s, ok := stats[row.MaterialId]
					if !ok {
						s = &stat{}
						stats[row.MaterialId] = s
					}
					s.count++
					if ts := orderTimeMap[row.OrderCode]; ts > s.lastTime {
						s.lastTime = ts
					}
				}
			}
			_ = matCur.Close(l.ctx)
		}
	} else {
		if supplierID == "" {
			return resp, nil
		}
		if _, err := primitive.ObjectIDFromHex(supplierID); err != nil {
			resp.Code = http.StatusBadRequest
			resp.Msg = "供应商参数错误"
			return resp, nil
		}
		cur, err := l.svcCtx.InboundReceiptModel.Find(
			l.ctx,
			bson.M{
				"supplier_id": supplierID,
				"status":      bson.M{"$ne": "作废"},
			},
			options.Find().
				SetProjection(bson.M{"materials.id": 1, "receiving_date": 1, "created_at": 1}).
				SetSort(bson.D{{Key: "receiving_date", Value: -1}, {Key: "_id", Value: -1}}).
				SetLimit(300),
		)
		if err != nil {
			l.Errorf("查询供应商[%s]历史入库单失败: %v", supplierID, err)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
		for cur.Next(l.ctx) {
			var row struct {
				ReceivingDate int64 `bson:"receiving_date"`
				CreatedAt     int64 `bson:"created_at"`
				Materials     []struct {
					Id string `bson:"id"`
				} `bson:"materials"`
			}
			if cur.Decode(&row) == nil {
				ts := row.ReceivingDate
				if ts <= 0 {
					ts = row.CreatedAt
				}
				for _, m := range row.Materials {
					mid := strings.TrimSpace(m.Id)
					if mid == "" {
						continue
					}
					s, ok := stats[mid]
					if !ok {
						s = &stat{}
						stats[mid] = s
					}
					s.count++
					if ts > s.lastTime {
						s.lastTime = ts
					}
				}
			}
		}
		_ = cur.Close(l.ctx)
	}

	if len(stats) == 0 {
		return resp, nil
	}

	oids := make([]primitive.ObjectID, 0, len(stats))
	for mid := range stats {
		if oid, err := primitive.ObjectIDFromHex(mid); err == nil {
			oids = append(oids, oid)
		}
	}
	if len(oids) == 0 {
		return resp, nil
	}

	matCur, err := l.svcCtx.MaterialModel.Find(l.ctx, bson.M{"_id": bson.M{"$in": oids}})
	if err != nil {
		l.Errorf("查询往来常用物料档案失败: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	defer matCur.Close(l.ctx)
	var mats []model.Material
	if err = matCur.All(l.ctx, &mats); err != nil {
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	items := make([]types.InboundPartnerMaterialItem, 0, len(mats))
	for _, m := range mats {
		if kw != "" {
			haystack := strings.ToLower(m.Name + " " + m.Model + " " + m.Specification + " " + m.Material)
			if !strings.Contains(haystack, kw) {
				continue
			}
		}
		s := stats[m.Id.Hex()]
		items = append(items, types.InboundPartnerMaterialItem{
			MaterialId:       m.Id.Hex(),
			Name:             m.Name,
			Model:            m.Model,
			Specification:    m.Specification,
			Unit:             m.Unit,
			Material:         m.Material,
			SurfaceTreatment: m.SurfaceTreatment,
			StrengthGrade:    m.StrengthGrade,
			LastInboundTime:  s.lastTime,
			InboundCount:     s.count,
		})
	}

	sort.Slice(items, func(i, j int) bool {
		if items[i].LastInboundTime != items[j].LastInboundTime {
			return items[i].LastInboundTime > items[j].LastInboundTime
		}
		if items[i].InboundCount != items[j].InboundCount {
			return items[i].InboundCount > items[j].InboundCount
		}
		return items[i].Name < items[j].Name
	})
	if int64(len(items)) > limit {
		items = items[:limit]
	}

	resp.Data = items
	return resp, nil
}
