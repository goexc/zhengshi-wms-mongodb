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
	"time"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
)

type SummaryLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewSummaryLogic(ctx context.Context, svcCtx *svc.ServiceContext) *SummaryLogic {
	return &SummaryLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

// Summary 入库对账汇总报表：
// 按 Asia/Shanghai 自然日边界统计已核验非作废非 AUTO_IN_ 入库明细；
// 兼容历史分批收货旧单（按批次实收日期与明细汇总）与新版单表入库单（按主单入库日期与明细汇总）。
func (l *SummaryLogic) Summary(req *types.InboundSummaryRequest) (*types.InboundSummaryResponse, error) {
	resp := &types.InboundSummaryResponse{
		Code: http.StatusOK,
		Msg:  "成功",
		Data: make([]types.InboundSummaryRecord, 0),
	}

	y1, m1, d1 := time.Unix(req.StartDate, 0).In(inboundBeijingZone).Date()
	startDate := time.Date(y1, m1, d1, 0, 0, 0, 0, inboundBeijingZone).Unix()
	y2, m2, d2 := time.Unix(req.EndDate, 0).In(inboundBeijingZone).Date()
	endDate := time.Date(y2, m2, d2+1, 0, 0, -1, 0, inboundBeijingZone).Unix()
	if startDate > endDate {
		resp.Code = http.StatusBadRequest
		resp.Msg = "起止日期不合法"
		return resp, nil
	}

	side := strings.TrimSpace(req.Side)
	supplierID := strings.TrimSpace(req.SupplierId)
	customerID := strings.TrimSpace(req.CustomerId)
	typ := strings.TrimSpace(req.Type)

	if side == "" {
		if customerID != "" || typ == "退货入库" {
			side = code.ReconcileSideCustomer
		} else {
			side = code.ReconcileSideSupplier
		}
	}

	filter := bson.M{
		"status": bson.M{"$ne": "作废"},
		"$or": bson.A{
			bson.M{"finance_status": code.InboundFinanceStatusApproved},
			bson.M{"finance_status": ""},
			bson.M{"finance_status": bson.M{"$exists": false}},
		},
	}

	if side == code.ReconcileSideCustomer {
		if customerID != "" {
			if _, err := primitive.ObjectIDFromHex(customerID); err != nil {
				resp.Code = http.StatusBadRequest
				resp.Msg = "客户参数错误"
				return resp, nil
			}
			filter["customer_id"] = customerID
		}
		filter["type"] = "退货入库"
	} else {
		if supplierID != "" {
			if _, err := primitive.ObjectIDFromHex(supplierID); err != nil {
				resp.Code = http.StatusBadRequest
				resp.Msg = "供应商参数错误"
				return resp, nil
			}
			filter["supplier_id"] = supplierID
		}
		if typ == "采购入库" || typ == "外协入库" {
			filter["type"] = typ
		} else {
			filter["type"] = bson.M{"$in": bson.A{"采购入库", "外协入库"}}
		}
	}

	if entityID := strings.TrimSpace(req.OperatingEntityId); entityID != "" {
		filter["operating_entity_id"] = entityID
	}

	cur, err := l.svcCtx.InboundReceiptModel.Find(l.ctx, filter)
	if err != nil {
		l.Errorf("查询入库汇总单据失败: %v", err)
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
	if len(receipts) == 0 {
		return resp, nil
	}

	receiptByID := make(map[string]model.InboundReceipt, len(receipts))
	receiptIDs := make([]string, 0, len(receipts))
	for _, r := range receipts {
		if code.IsAutoInboundCode(r.Code) {
			continue
		}
		// 跳过历史未实际收货的草稿/未审核旧单
		if r.Status == "待审核" || r.Status == "审核不通过" || r.Status == "审核通过" || r.Status == "未发货" || r.Status == "在途" {
			continue
		}
		rid := r.Id.Hex()
		receiptByID[rid] = r
		receiptIDs = append(receiptIDs, rid)
	}
	if len(receiptIDs) == 0 {
		return resp, nil
	}

	// 探测历史分批收货记录，双轨输出明细
	legacyByReceipt := make(map[string][]model.InboundReceive)
	if l.svcCtx.InboundReceiptReceiveModel != nil {
		recCur, recErr := l.svcCtx.InboundReceiptReceiveModel.Find(l.ctx, bson.M{
			"inbound_receipt_id": bson.M{"$in": receiptIDs},
		})
		if recErr != nil {
			l.Errorf("查询历史入库批次失败: %v", recErr)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
		var recs []model.InboundReceive
		if decErr := recCur.All(l.ctx, &recs); decErr != nil {
			_ = recCur.Close(l.ctx)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
		_ = recCur.Close(l.ctx)
		for _, rec := range recs {
			legacyByReceipt[rec.InboundReceiptId] = append(legacyByReceipt[rec.InboundReceiptId], rec)
		}
	}

	for _, rid := range receiptIDs {
		r := receiptByID[rid]
		partnerName := r.SupplierName
		if code.IsCustomerReturnInboundType(r.Type) {
			partnerName = r.CustomerName
		}

		if legacyRecs, hasLegacy := legacyByReceipt[rid]; hasLegacy && len(legacyRecs) > 0 {
			for _, rec := range legacyRecs {
				bizDate := rec.ReceivingDate
				if bizDate <= 0 {
					bizDate = r.ReceivingDate
				}
				if bizDate < startDate || bizDate > endDate {
					continue
				}
				for _, m := range rec.Materials {
					if m.ActualQuantity <= 0 {
						continue
					}
					tMode := code.EffectiveTaxMode(m.TaxMode)
					if m.TaxMode == "" {
						tMode = code.EffectiveTaxMode(r.TaxMode)
					}
					billable := code.MinorToMoney(m.BillableAmountMinor)
					if m.BillableAmountMinor == 0 && tMode == code.TaxModeIncluded && m.Price > 0 {
						billable = code.MinorToMoney(code.BillableLineAmountMinor(tMode, m.ActualQuantity, m.Price))
						if code.IsCustomerReturnInboundType(r.Type) {
							billable = -billable
						}
					}
					resp.Data = append(resp.Data, types.InboundSummaryRecord{
						Code:                     r.Code,
						Type:                     r.Type,
						PartnerName:              partnerName,
						OperatingEntityId:        r.OperatingEntityId,
						OperatingEntityName:      r.OperatingEntityName,
						OperatingEntityShortName: r.OperatingEntityShortName,
						ReceivingDate:            bizDate,
						MaterialId:     m.Id,
						Index:          m.Index,
						Name:           m.Name,
						Model:          m.Model,
						Unit:           m.Unit,
						Quantity:       m.ActualQuantity,
						Price:          m.Price,
						TaxMode:        tMode,
						BillableAmount: billable,
						Remark:         r.Remark,
					})
				}
			}
			continue
		}

		bizDate := r.ReceivingDate
		if bizDate <= 0 {
			bizDate = r.CreatedAt
		}
		if bizDate < startDate || bizDate > endDate {
			continue
		}
		for _, m := range r.Materials {
			qty := m.ActualQuantity
			if qty <= 0 {
				qty = m.EstimatedQuantity
			}
			if qty <= 0 {
				continue
			}
			tMode := code.EffectiveTaxMode(m.TaxMode)
			if m.TaxMode == "" {
				tMode = code.EffectiveTaxMode(r.TaxMode)
			}
			billable := code.MinorToMoney(m.BillableAmountMinor)
			resp.Data = append(resp.Data, types.InboundSummaryRecord{
				Code:                     r.Code,
				Type:                     r.Type,
				PartnerName:              partnerName,
				OperatingEntityId:        r.OperatingEntityId,
				OperatingEntityName:      r.OperatingEntityName,
				OperatingEntityShortName: r.OperatingEntityShortName,
				ReceivingDate:            bizDate,
				MaterialId:     m.Id,
				Index:          m.Index,
				Name:           m.Name,
				Model:          m.Model,
				Specification:  m.Specification,
				Unit:           m.Unit,
				Quantity:       qty,
				Price:          m.Price,
				TaxMode:        tMode,
				BillableAmount: billable,
				Remark:         r.Remark,
			})
		}
	}

	sort.Slice(resp.Data, func(i, j int) bool {
		if resp.Data[i].ReceivingDate != resp.Data[j].ReceivingDate {
			return resp.Data[i].ReceivingDate < resp.Data[j].ReceivingDate
		}
		if resp.Data[i].Code != resp.Data[j].Code {
			return resp.Data[i].Code < resp.Data[j].Code
		}
		return resp.Data[i].Index < resp.Data[j].Index
	})

	return resp, nil
}
