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

	"github.com/shopspring/decimal"
	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo/options"
)

const maxInboundPriceHistoryItems = 20

type PriceHistoryLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

// 查询入库物料历史单价列表
func NewPriceHistoryLogic(ctx context.Context, svcCtx *svc.ServiceContext) *PriceHistoryLogic {
	return &PriceHistoryLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *PriceHistoryLogic) PriceHistory(req *types.InboundPriceHistoryRequest) (*types.InboundPriceHistoryResponse, error) {
	resp := &types.InboundPriceHistoryResponse{
		Code: http.StatusOK,
		Msg:  "成功",
		Data: make([]types.InboundPriceHistoryItem, 0),
	}

	materialID := strings.TrimSpace(req.MaterialId)
	if _, err := primitive.ObjectIDFromHex(materialID); err != nil {
		resp.Code = http.StatusBadRequest
		resp.Msg = "物料参数错误"
		return resp, nil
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
				"materials.id": materialID,
				"status":       bson.M{"$ne": "作废"},
				"$or": bson.A{
					bson.M{"finance_status": code.InboundFinanceStatusApproved},
					bson.M{"finance_status": ""},
					bson.M{"finance_status": bson.M{"$exists": false}},
				},
			},
			options.Find().
				SetSort(bson.D{{Key: "receiving_date", Value: -1}, {Key: "created_at", Value: -1}}).
				SetLimit(200),
		)
		if err != nil {
			l.Errorf("查询供应商[%s]物料[%s]历史入库单价失败: %v", supplierID, materialID, err)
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

		candidates := make([]types.InboundPriceHistoryItem, 0)
		for _, r := range receipts {
			if code.IsAutoInboundCode(r.Code) {
				continue
			}
			ts := r.ReceivingDate
			if ts <= 0 {
				ts = r.CreatedAt
			}
			for _, m := range r.Materials {
				if m.Id != materialID || m.Price <= 0 {
					continue
				}
				taxMode := code.EffectiveTaxMode(m.TaxMode)
				if m.TaxMode == "" {
					taxMode = code.EffectiveTaxMode(r.TaxMode)
				}
				candidates = append(candidates, types.InboundPriceHistoryItem{
					Price:       m.Price,
					Since:       ts,
					PartnerId:   r.SupplierId,
					PartnerName: r.SupplierName,
					SourceType:  "supplier_history",
					TaxMode:     taxMode,
					OrderCode:   r.Code,
					CanDelete:   false,
				})
			}
		}

		resp.Data = mergeInboundPriceHistory(candidates, maxInboundPriceHistoryItems)
		return resp, nil
	}

	if code.IsCustomerReturnInboundType(req.Type) {
		customerID := strings.TrimSpace(req.CustomerId)
		if customerID == "" {
			return resp, nil
		}
		if _, err := primitive.ObjectIDFromHex(customerID); err != nil {
			resp.Code = http.StatusBadRequest
			resp.Msg = "客户参数错误"
			return resp, nil
		}

		candidates := make([]types.InboundPriceHistoryItem, 0)

		// 1. 优先查该客户物料有效价格表（含报价单定价与历史出库成交价，非报价单可删）
		if l.svcCtx.MaterialPriceModel != nil {
			priceCur, pErr := l.svcCtx.MaterialPriceModel.Find(
				l.ctx,
				bson.M{
					"customer_id":  customerID,
					"material":     materialID,
					"source_valid": bson.M{"$ne": false},
					"price":        bson.M{"$gt": 0},
				},
				options.Find().SetSort(bson.D{{Key: "created_at", Value: -1}}),
			)
			if pErr != nil {
				l.Errorf("查询客户[%s]物料[%s]历史价格表失败: %v", customerID, materialID, pErr)
				resp.Code = http.StatusInternalServerError
				resp.Msg = "服务器内部错误"
				return resp, nil
			}
			var prices []model.MaterialPrice
			if err := priceCur.All(l.ctx, &prices); err != nil {
				_ = priceCur.Close(l.ctx)
				resp.Code = http.StatusInternalServerError
				resp.Msg = "服务器内部错误"
				return resp, nil
			}
			_ = priceCur.Close(l.ctx)

			for _, mp := range prices {
				if mp.Price <= 0 {
					continue
				}
				srcType := strings.TrimSpace(mp.SourceType)
				if srcType == "" {
					srcType = "customer_price"
				}
				candidates = append(candidates, types.InboundPriceHistoryItem{
					Price:       mp.Price,
					Since:       mp.CreatedAt,
					PartnerId:   mp.CustomerId,
					PartnerName: mp.CustomerName,
					SourceType:  srcType,
					TaxMode:     "",
					OrderCode:   "",
					CanDelete:   srcType != "material_quote" && strings.TrimSpace(mp.CustomerId) != "",
				})
			}
		}

		// 2. 若价格表无记录，兜底查该客户最近已签收出库单历史成交价
		if len(candidates) == 0 && l.svcCtx.OutboundOrderModel != nil && l.svcCtx.OutboundMaterialModel != nil {
			orderCur, oErr := l.svcCtx.OutboundOrderModel.Find(
				l.ctx,
				bson.M{"customer_id": customerID, "status": code.OutboundStatusSigned},
				options.Find().
					SetProjection(bson.M{"code": 1, "customer_name": 1, "receipt_time": 1, "departure_time": 1, "tax_mode": 1}).
					SetSort(bson.D{{Key: "receipt_time", Value: -1}, {Key: "_id", Value: -1}}).
					SetLimit(200),
			)
			if oErr == nil {
				type orderMeta struct {
					ts           int64
					taxMode      string
					customerName string
				}
				oMap := make(map[string]orderMeta)
				codes := make([]string, 0)
				for orderCur.Next(l.ctx) {
					var row struct {
						Code          string `bson:"code"`
						CustomerName  string `bson:"customer_name"`
						ReceiptTime   int64  `bson:"receipt_time"`
						DepartureTime int64  `bson:"departure_time"`
						TaxMode       string `bson:"tax_mode"`
					}
					if orderCur.Decode(&row) == nil && row.Code != "" {
						ts := row.ReceiptTime
						if ts <= 0 {
							ts = row.DepartureTime
						}
						oMap[row.Code] = orderMeta{
							ts:           ts,
							taxMode:      code.EffectiveTaxMode(row.TaxMode),
							customerName: row.CustomerName,
						}
						codes = append(codes, row.Code)
					}
				}
				_ = orderCur.Close(l.ctx)

				if len(codes) > 0 {
					matCur, mErr := l.svcCtx.OutboundMaterialModel.Find(
						l.ctx,
						bson.M{
							"order_code":  bson.M{"$in": codes},
							"material_id": materialID,
							"price":       bson.M{"$gt": 0},
						},
					)
					if mErr == nil {
						for matCur.Next(l.ctx) {
							var om model.OutboundOrderMaterial
							if matCur.Decode(&om) == nil && om.Price > 0 {
								meta := oMap[om.OrderCode]
								taxMode := code.EffectiveTaxMode(om.TaxMode)
								if om.TaxMode == "" {
									taxMode = meta.taxMode
								}
								candidates = append(candidates, types.InboundPriceHistoryItem{
									Price:       om.Price,
									Since:       meta.ts,
									PartnerId:   customerID,
									PartnerName: meta.customerName,
									SourceType:  "customer_outbound",
									TaxMode:     taxMode,
									OrderCode:   om.OrderCode,
									CanDelete:   false,
								})
							}
						}
						_ = matCur.Close(l.ctx)
					}
				}
			}
		}

		resp.Data = mergeInboundPriceHistory(candidates, maxInboundPriceHistoryItems)
		return resp, nil
	}

	return resp, nil
}

func inboundPriceHistoryKey(price float64) string {
	return decimal.NewFromFloat(price).Round(4).String()
}

func isHigherPriorityPriceHistory(candidate, existing types.InboundPriceHistoryItem) bool {
	candQuote := candidate.SourceType == "material_quote"
	existQuote := existing.SourceType == "material_quote"
	if candQuote != existQuote {
		return candQuote
	}
	if candidate.Since != existing.Since {
		return candidate.Since > existing.Since
	}
	return candidate.OrderCode > existing.OrderCode
}

func mergeInboundPriceHistory(items []types.InboundPriceHistoryItem, limit int) []types.InboundPriceHistoryItem {
	if len(items) == 0 {
		return make([]types.InboundPriceHistoryItem, 0)
	}
	dedup := make(map[string]types.InboundPriceHistoryItem, len(items))
	for _, item := range items {
		if item.Price <= 0 {
			continue
		}
		key := inboundPriceHistoryKey(item.Price)
		if prev, exists := dedup[key]; !exists || isHigherPriorityPriceHistory(item, prev) {
			dedup[key] = item
		}
	}

	result := make([]types.InboundPriceHistoryItem, 0, len(dedup))
	for _, item := range dedup {
		result = append(result, item)
	}

	sort.Slice(result, func(i, j int) bool {
		if result[i].Since != result[j].Since {
			return result[i].Since > result[j].Since
		}
		iQuote := result[i].SourceType == "material_quote"
		jQuote := result[j].SourceType == "material_quote"
		if iQuote != jQuote {
			return iQuote
		}
		if result[i].Price != result[j].Price {
			return result[i].Price > result[j].Price
		}
		return result[i].OrderCode > result[j].OrderCode
	})

	if limit > 0 && len(result) > limit {
		result = result[:limit]
	}
	return result
}
