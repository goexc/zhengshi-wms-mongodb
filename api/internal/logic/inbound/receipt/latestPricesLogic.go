package receipt

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
	"context"
	"net/http"
	"strings"

	"github.com/shopspring/decimal"
	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo/options"
)

type LatestPricesLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewLatestPricesLogic(ctx context.Context, svcCtx *svc.ServiceContext) *LatestPricesLogic {
	return &LatestPricesLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

// LatestPrices 批量查询入库参考单价（供财务核价台/一步补录自动回填）：
// - 采购/外协入库：优先匹配该供应商最近已核验且有单价的入库单记录，并计算历史均量；
// - 退货入库：优先匹配该客户最近有效报价/历史销售价（material_price）或最近已签收出库价。
func (l *LatestPricesLogic) LatestPrices(req *types.InboundLatestPricesRequest) (*types.InboundLatestPricesResponse, error) {
	resp := &types.InboundLatestPricesResponse{
		Code: http.StatusOK,
		Msg:  "成功",
		Data: make([]types.InboundLatestPriceItem, 0),
	}

	seen := make(map[string]struct{}, len(req.MaterialIds))
	matIDs := make([]string, 0, len(req.MaterialIds))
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
		matIDs = append(matIDs, id)
	}
	if len(matIDs) == 0 {
		return resp, nil
	}

	type refStat struct {
		price    float64
		taxMode  string
		source   string
		lastDate int64
		qtySum   decimal.Decimal
		count    int64
	}
	stats := make(map[string]*refStat, len(matIDs))
	ensure := func(mid string) *refStat {
		s, ok := stats[mid]
		if !ok {
			s = &refStat{taxMode: code.TaxModeIncluded}
			stats[mid] = s
		}
		return s
	}

	if code.IsSupplierPayableInboundType(req.Type) {
		supplierID := strings.TrimSpace(req.SupplierId)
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
				"supplier_id":  supplierID,
				"materials.id": bson.M{"$in": matIDs},
				"status":       bson.M{"$ne": "作废"},
				"$or": bson.A{
					bson.M{"finance_status": code.InboundFinanceStatusApproved},
					bson.M{"finance_status": ""},
					bson.M{"finance_status": bson.M{"$exists": false}},
				},
			},
			options.Find().
				SetSort(bson.D{{Key: "receiving_date", Value: -1}, {Key: "created_at", Value: -1}}).
				SetLimit(300),
		)
		if err != nil {
			l.Errorf("查询供应商[%s]参考单价失败: %v", supplierID, err)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
		defer cur.Close(l.ctx)

		var receipts []model.InboundReceipt
		if err = cur.All(l.ctx, &receipts); err != nil {
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
		for _, r := range receipts {
			if code.IsAutoInboundCode(r.Code) {
				continue
			}
			ts := r.ReceivingDate
			if ts <= 0 {
				ts = r.CreatedAt
			}
			for _, m := range r.Materials {
				if _, want := seen[m.Id]; !want {
					continue
				}
				qty := m.ActualQuantity
				if qty <= 0 {
					qty = m.EstimatedQuantity
				}
				s := ensure(m.Id)
				if qty > 0 {
					s.qtySum = s.qtySum.Add(decimal.NewFromFloat(qty))
					s.count++
				}
				if m.Price > 0 && (s.price <= 0 || ts > s.lastDate) {
					s.price = m.Price
					s.taxMode = code.EffectiveTaxMode(m.TaxMode)
					if m.TaxMode == "" {
						s.taxMode = code.EffectiveTaxMode(r.TaxMode)
					}
					s.source = "supplier_history"
					s.lastDate = ts
				}
			}
		}
	} else if code.IsCustomerReturnInboundType(req.Type) {
		customerID := strings.TrimSpace(req.CustomerId)
		if customerID == "" {
			return resp, nil
		}
		if _, err := primitive.ObjectIDFromHex(customerID); err != nil {
			resp.Code = http.StatusBadRequest
			resp.Msg = "客户参数错误"
			return resp, nil
		}
		// 1. 先查客户最近已签收出库单价
		if l.svcCtx.OutboundOrderModel != nil && l.svcCtx.OutboundMaterialModel != nil {
			orderCur, oErr := l.svcCtx.OutboundOrderModel.Find(
				l.ctx,
				bson.M{"customer_id": customerID, "status": code.OutboundStatusSigned},
				options.Find().
					SetProjection(bson.M{"code": 1, "receipt_time": 1, "departure_time": 1, "tax_mode": 1}).
					SetSort(bson.D{{Key: "receipt_time", Value: -1}, {Key: "_id", Value: -1}}).
					SetLimit(200),
			)
			if oErr == nil {
				type orderMeta struct {
					ts      int64
					taxMode string
				}
				oMap := make(map[string]orderMeta)
				codes := make([]string, 0)
				for orderCur.Next(l.ctx) {
					var row struct {
						Code          string `bson:"code"`
						ReceiptTime   int64  `bson:"receipt_time"`
						DepartureTime int64  `bson:"departure_time"`
						TaxMode       string `bson:"tax_mode"`
					}
					if orderCur.Decode(&row) == nil && row.Code != "" {
						ts := row.ReceiptTime
						if ts <= 0 {
							ts = row.DepartureTime
						}
						oMap[row.Code] = orderMeta{ts: ts, taxMode: code.EffectiveTaxMode(row.TaxMode)}
						codes = append(codes, row.Code)
					}
				}
				_ = orderCur.Close(l.ctx)

				if len(codes) > 0 {
					matCur, mErr := l.svcCtx.OutboundMaterialModel.Find(
						l.ctx,
						bson.M{"order_code": bson.M{"$in": codes}, "material_id": bson.M{"$in": matIDs}},
					)
					if mErr == nil {
						for matCur.Next(l.ctx) {
							var om model.OutboundOrderMaterial
							if matCur.Decode(&om) == nil {
								meta := oMap[om.OrderCode]
								s := ensure(om.MaterialId)
								if om.Quantity > 0 {
									s.qtySum = s.qtySum.Add(decimal.NewFromFloat(om.Quantity))
									s.count++
								}
								if om.Price > 0 && (s.price <= 0 || meta.ts > s.lastDate) {
									s.price = om.Price
									s.taxMode = code.EffectiveTaxMode(om.TaxMode)
									if om.TaxMode == "" {
										s.taxMode = meta.taxMode
									}
									s.source = "customer_outbound"
									s.lastDate = meta.ts
								}
							}
						}
						_ = matCur.Close(l.ctx)
					}
				}
			}
		}

		// 2. 兜底查客户 material_price 有效价格
		priceCur, pErr := l.svcCtx.MaterialPriceModel.Find(
			l.ctx,
			bson.M{
				"customer_id":  customerID,
				"material":     bson.M{"$in": matIDs},
				"source_valid": bson.M{"$ne": false},
				"price":        bson.M{"$gt": 0},
			},
			options.Find().SetSort(bson.D{{Key: "created_at", Value: -1}}),
		)
		if pErr == nil {
			defer priceCur.Close(l.ctx)
			for priceCur.Next(l.ctx) {
				var mp model.MaterialPrice
				if priceCur.Decode(&mp) == nil {
					s := ensure(mp.Material)
					if s.price <= 0 {
						s.price = mp.Price
						s.source = "customer_price"
						s.lastDate = mp.CreatedAt
					}
				}
			}
		}
	}

	for _, mid := range matIDs {
		s, ok := stats[mid]
		if !ok || (s.price <= 0 && s.count == 0) {
			continue
		}
		avgQty := 0.0
		if s.count > 0 {
			avgQty = s.qtySum.Div(decimal.NewFromInt(s.count)).Round(3).InexactFloat64()
		}
		resp.Data = append(resp.Data, types.InboundLatestPriceItem{
			MaterialId:  mid,
			Price:       s.price,
			TaxMode:     s.taxMode,
			Source:      s.source,
			LastDate:    s.lastDate,
			AvgQuantity: avgQty,
			Count:       s.count,
		})
	}
	return resp, nil
}
