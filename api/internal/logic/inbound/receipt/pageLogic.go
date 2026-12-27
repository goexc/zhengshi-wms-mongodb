package receipt

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	financeCode "api/pkg/code"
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

func (l *PageLogic) Page(req *types.InboundReceiptsRequest) (resp *types.InboundReceiptsResponse, err error) {
	resp = new(types.InboundReceiptsResponse)

	andClauses := make(bson.A, 0, 8)
	if codeFilter := strings.TrimSpace(req.Code); codeFilter != "" {
		andClauses = append(andClauses, bson.M{"code": bson.M{"$regex": primitive.Regex{Pattern: regexp.QuoteMeta(codeFilter), Options: "i"}}})
	} else {
		andClauses = append(andClauses, bson.M{"code": bson.M{"$not": primitive.Regex{Pattern: "^" + financeCode.AutoInboundCodePrefix}}})
	}

	if status := strings.TrimSpace(req.Status); status != "" {
		andClauses = append(andClauses, bson.M{"status": status})
	}

	financeStatus := strings.TrimSpace(req.FinanceStatus)
	if req.PendingFinance == 1 {
		financeStatus = financeCode.InboundFinanceStatusPendingReview
	}
	switch financeStatus {
	case financeCode.InboundFinanceStatusPendingReview:
		andClauses = append(andClauses, bson.M{"finance_status": financeCode.InboundFinanceStatusPendingReview})
	case financeCode.InboundFinanceStatusApproved:
		andClauses = append(andClauses, bson.M{
			"$or": bson.A{
				bson.M{"finance_status": financeCode.InboundFinanceStatusApproved},
				bson.M{"finance_status": ""},
				bson.M{"finance_status": bson.M{"$exists": false}},
			},
		})
	}

	switch strings.TrimSpace(req.PriceStatus) {
	case financeCode.OutboundPriceFilterHasUnpriced:
		andClauses = append(andClauses, bson.M{
			"$or": bson.A{
				bson.M{"unpriced_line_count": bson.M{"$gt": 0}},
				bson.M{"price_status": bson.M{"$in": bson.A{financeCode.OutboundPriceStatusUnpriced, financeCode.OutboundPriceStatusPartialPriced}}},
			},
		})
	case financeCode.OutboundPriceStatusUnpriced, financeCode.OutboundPriceStatusPartialPriced, financeCode.OutboundPriceStatusFullyPriced:
		andClauses = append(andClauses, bson.M{"price_status": strings.TrimSpace(req.PriceStatus)})
	}

	if typ := strings.TrimSpace(req.Type); typ != "" {
		andClauses = append(andClauses, bson.M{"type": typ})
	}
	if sid := strings.TrimSpace(req.SupplierId); sid != "" {
		andClauses = append(andClauses, bson.M{"supplier_id": sid})
	}
	if cid := strings.TrimSpace(req.CustomerId); cid != "" {
		andClauses = append(andClauses, bson.M{"customer_id": cid})
	}
	if eid := strings.TrimSpace(req.OperatingEntityId); eid != "" {
		andClauses = append(andClauses, bson.M{"operating_entity_id": eid})
	}
	if modelKw := strings.TrimSpace(req.Model); modelKw != "" {
		andClauses = append(andClauses, bson.M{
			"materials.model": bson.M{"$regex": primitive.Regex{Pattern: regexp.QuoteMeta(modelKw), Options: "i"}},
		})
	}
	startUnix, endUnix, dateErr := timex.ParseDateRange(req.StartTime, req.EndTime, false)
	if dateErr != nil {
		resp.Code = http.StatusBadRequest
		resp.Msg = dateErr.Error()
		return resp, nil
	}
	if startUnix > 0 || endUnix > 0 {
		timeRange := bson.M{}
		if startUnix > 0 {
			timeRange["$gte"] = startUnix
		}
		if endUnix > 0 {
			timeRange["$lte"] = endUnix
		}
		andClauses = append(andClauses, bson.M{"receiving_date": timeRange})
	}

	filter := bson.M{}
	if len(andClauses) == 1 {
		if m, ok := andClauses[0].(bson.M); ok {
			filter = m
		}
	} else if len(andClauses) > 1 {
		filter["$and"] = andClauses
	}

	opt := options.Find().
		SetSort(bson.D{{Key: "receiving_date", Value: -1}, {Key: "created_at", Value: -1}, {Key: "_id", Value: -1}}).
		SetSkip((req.Page - 1) * req.Size).
		SetLimit(req.Size)

	cur, err := l.svcCtx.InboundReceiptModel.Find(l.ctx, filter, opt)
	if err != nil {
		l.Errorf("[Error]查询入库单分页:%s", err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	defer cur.Close(l.ctx)

	receipts := make([]model.InboundReceipt, 0)
	if err = cur.All(l.ctx, &receipts); err != nil {
		l.Errorf("[Error]解析入库单分页:%s", err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	// 批量探测是否存在历史分批收货记录（用于前端仅对旧单显示“历史批次”只读入口）
	legacyRecordSet := make(map[string]bool)
	if len(receipts) > 0 && l.svcCtx.InboundReceiptReceiveModel != nil {
		ids := make([]string, 0, len(receipts))
		for _, r := range receipts {
			ids = append(ids, r.Id.Hex())
		}
		recCur, recErr := l.svcCtx.InboundReceiptReceiveModel.Find(
			l.ctx,
			bson.M{"inbound_receipt_id": bson.M{"$in": ids}},
			options.Find().SetProjection(bson.M{"inbound_receipt_id": 1}),
		)
		if recErr == nil {
			defer recCur.Close(l.ctx)
			for recCur.Next(l.ctx) {
				var row struct {
					InboundReceiptId string `bson:"inbound_receipt_id"`
				}
				if recCur.Decode(&row) == nil && row.InboundReceiptId != "" {
					legacyRecordSet[row.InboundReceiptId] = true
				}
			}
		}
	}

	supplierTaxMap := make(map[string]string)
	customerTaxMap := make(map[string]string)
	if len(receipts) > 0 {
		supOIDs := make([]primitive.ObjectID, 0)
		cusOIDs := make([]primitive.ObjectID, 0)
		seenSup := make(map[string]struct{})
		seenCus := make(map[string]struct{})
		for _, r := range receipts {
			if sid := strings.TrimSpace(r.SupplierId); sid != "" {
				if _, dup := seenSup[sid]; !dup {
					seenSup[sid] = struct{}{}
					if oid, e := primitive.ObjectIDFromHex(sid); e == nil && !oid.IsZero() {
						supOIDs = append(supOIDs, oid)
					}
				}
			}
			if cid := strings.TrimSpace(r.CustomerId); cid != "" {
				if _, dup := seenCus[cid]; !dup {
					seenCus[cid] = struct{}{}
					if oid, e := primitive.ObjectIDFromHex(cid); e == nil && !oid.IsZero() {
						cusOIDs = append(cusOIDs, oid)
					}
				}
			}
		}
		if len(supOIDs) > 0 && l.svcCtx.SupplierModel != nil {
			if sCur, sErr := l.svcCtx.SupplierModel.Find(
				l.ctx,
				bson.M{"_id": bson.M{"$in": supOIDs}},
				options.Find().SetProjection(bson.M{"_id": 1, "default_tax_mode": 1}),
			); sErr == nil {
				defer sCur.Close(l.ctx)
				for sCur.Next(l.ctx) {
					var row struct {
						Id             primitive.ObjectID `bson:"_id"`
						DefaultTaxMode string             `bson:"default_tax_mode"`
					}
					if sCur.Decode(&row) == nil {
						supplierTaxMap[row.Id.Hex()] = financeCode.EffectivePartnerDefaultTaxMode(row.DefaultTaxMode)
					}
				}
			}
		}
		if len(cusOIDs) > 0 && l.svcCtx.CustomerModel != nil {
			if cCur, cErr := l.svcCtx.CustomerModel.Find(
				l.ctx,
				bson.M{"_id": bson.M{"$in": cusOIDs}},
				options.Find().SetProjection(bson.M{"_id": 1, "default_tax_mode": 1}),
			); cErr == nil {
				defer cCur.Close(l.ctx)
				for cCur.Next(l.ctx) {
					var row struct {
						Id             primitive.ObjectID `bson:"_id"`
						DefaultTaxMode string             `bson:"default_tax_mode"`
					}
					if cCur.Decode(&row) == nil {
						customerTaxMap[row.Id.Hex()] = financeCode.EffectivePartnerDefaultTaxMode(row.DefaultTaxMode)
					}
				}
			}
		}
	}

	list := make([]types.InboundReceipt, 0, len(receipts))
	for _, one := range receipts {
		unpriced := one.UnpricedLineCount
		priceStatus := strings.TrimSpace(one.PriceStatus)
		if priceStatus == "" && len(one.Materials) > 0 {
			u := 0
			for _, m := range one.Materials {
				if m.Price <= 0 {
					u++
				}
			}
			unpriced = u
			priceStatus = financeCode.ComputeInboundPriceStatus(len(one.Materials), u)
		}
		typeCode := strings.TrimSpace(one.TypeCode)
		if typeCode == "" {
			typeCode = financeCode.InboundTypeCodeFromLabel(one.Type)
		}
		partnerTaxMode := financeCode.TaxModeUnset
		if financeCode.IsCustomerReturnInboundType(one.Type) {
			if tm, ok := customerTaxMap[strings.TrimSpace(one.CustomerId)]; ok {
				partnerTaxMode = tm
			}
		} else if tm, ok := supplierTaxMap[strings.TrimSpace(one.SupplierId)]; ok {
			partnerTaxMode = tm
		}
		financeStatus := financeCode.EffectiveInboundFinanceStatus(one.FinanceStatus)
		headerTaxMode := financeCode.EffectiveTaxMode(one.TaxMode)
		if financeStatus == financeCode.InboundFinanceStatusPendingReview {
			// 尚未财务核价的入库草稿实时跟随往来单位最新默认计税方式。
			headerTaxMode = financeCode.ResolveDraftDocumentTaxMode(partnerTaxMode)
		}

		receipt := types.InboundReceipt{
			Id:                one.Id.Hex(),
			Code:              one.Code,
			Status:            one.Status,
			Type:              one.Type,
			TypeCode:          typeCode,
			SupplierId:        one.SupplierId,
			SupplierName:      one.SupplierName,
			CustomerId:               one.CustomerId,
			CustomerName:             one.CustomerName,
			OperatingEntityId:        one.OperatingEntityId,
			OperatingEntityName:      one.OperatingEntityName,
			OperatingEntityShortName: one.OperatingEntityShortName,
			CarrierId:                one.CarrierId,
			CarrierName:       one.CarrierName,
			CarrierCost:       one.CarrierCost,
			OtherCost:         one.OtherCost,
			ReceivingDate:     one.ReceivingDate,
			TotalAmount:       one.TotalAmount,
			TaxMode:               headerTaxMode,
			PartnerDefaultTaxMode: partnerTaxMode,
			TaxableAmount:         financeCode.MinorToMoney(one.TaxableAmountMinor),
			UnpricedLineCount: unpriced,
			PriceStatus:       priceStatus,
			LedgerStatus:      one.LedgerStatus,
			FinanceStatus:     financeStatus,
			ApprovedAt:        one.ApprovedAt,
			ApprovedBy:        one.ApprovedBy,
			RejectReason:      one.RejectReason,
			RevisionNo:        one.RevisionNo,
			LockFlags:         one.LockFlags,
			LockedAt:          one.LockedAt,
			LockedBy:          one.LockedBy,
			LockRemark:        one.LockRemark,
			HasLegacyRecords:  legacyRecordSet[one.Id.Hex()],
			CreatorName:       one.CreatorName,
			CreatedAt:         one.CreatedAt,
			Annex:             one.Annex,
			Remark:            one.Remark,
			Materials:         make([]types.InboundMaterialItem, 0, len(one.Materials)),
		}

		for _, material := range one.Materials {
			qty := material.ActualQuantity
			if qty <= 0 {
				qty = material.EstimatedQuantity
			}
			lineTaxMode := financeCode.EffectiveTaxMode(material.TaxMode)
			if financeStatus == financeCode.InboundFinanceStatusPendingReview {
				lineTaxMode = headerTaxMode
			}
			receipt.Materials = append(receipt.Materials, types.InboundMaterialItem{
				Index:             material.Index,
				Id:                material.Id,
				Name:              material.Name,
				Status:            material.Status,
				Model:             material.Model,
				Specification:     material.Specification,
				Unit:              material.Unit,
				Price:             material.Price,
				TaxMode:           lineTaxMode,
				BillableAmount:    financeCode.MinorToMoney(material.BillableAmountMinor),
				Quantity:          qty,
				EstimatedQuantity: material.EstimatedQuantity,
				ActualQuantity:    material.ActualQuantity,
			})
		}

		list = append(list, receipt)
	}

	resp.Data.List = list
	resp.Data.Total, err = l.svcCtx.InboundReceiptModel.CountDocuments(l.ctx, filter)
	if err != nil {
		l.Errorf("[Error]查询入库单数量:%s", err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
