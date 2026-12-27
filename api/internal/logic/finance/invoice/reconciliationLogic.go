package invoice

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
	"api/pkg/timex"
	"context"
	"net/http"
	"sort"
	"strings"

	"github.com/shopspring/decimal"
	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
)

type ReconciliationLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewReconciliationLogic(ctx context.Context, svcCtx *svc.ServiceContext) *ReconciliationLogic {
	return &ReconciliationLogic{Logger: logx.WithContext(ctx), ctx: ctx, svcCtx: svcCtx}
}

type partnerBucket struct {
	id                       string
	name                     string
	operatingEntityId        string
	operatingEntityName      string
	operatingEntityShortName string
	hasMatchedDocs           bool
	defaultTaxMode           string
	reconciledUntilDate      int64
	openingAsOfDate          int64
	openingMinor             int64
	openingVersion           int64
	preRangeBizMinor         int64
	preRangeInvMinor         int64
	periodBizMinor           int64
	periodInvMinor           int64
	unpricedCount            int
	months                   map[string]*monthBucket
}

type monthBucket struct {
	bizMinor      int64
	invMinor      int64
	unpricedCount int
}

func (b *partnerBucket) month(m string) *monthBucket {
	if b.months == nil {
		b.months = make(map[string]*monthBucket)
	}
	mb, ok := b.months[m]
	if !ok {
		mb = &monthBucket{}
		b.months[m] = mb
	}
	return mb
}

func (b *partnerBucket) addEvent(bizDate int64, isInvoice bool, amountMinor int64, unpriced int, rangeStartDay, rangeEndDay int) {
	if bizDate <= 0 {
		return
	}
	day := code.BeijingDayKey(bizDate)
	// 严格防重算：早于或等于该伙伴期初截点日的记录不计入
	if b.openingAsOfDate > 0 && day <= code.BeijingDayKey(b.openingAsOfDate) {
		return
	}
	if rangeEndDay > 0 && day > rangeEndDay {
		return
	}
	if rangeStartDay > 0 && day < rangeStartDay {
		if isInvoice {
			b.preRangeInvMinor += amountMinor
		} else {
			b.preRangeBizMinor += amountMinor
		}
		return
	}
	if isInvoice {
		b.periodInvMinor += amountMinor
	} else {
		b.periodBizMinor += amountMinor
		b.unpricedCount += unpriced
	}
	if mk := code.BeijingMonthKey(bizDate); mk != "" {
		mb := b.month(mk)
		if isInvoice {
			mb.invMinor += amountMinor
		} else {
			mb.bizMinor += amountMinor
			mb.unpricedCount += unpriced
		}
	}
}

func (l *ReconciliationLogic) Reconciliation(req *types.InvoiceReconciliationRequest) (*types.InvoiceReconciliationResponse, error) {
	side := strings.TrimSpace(req.Side)
	if side != code.ReconcileSideSupplier && side != code.ReconcileSideCustomer {
		return &types.InvoiceReconciliationResponse{Code: http.StatusBadRequest, Msg: "side 必须是 supplier 或 customer"}, nil
	}
	resp := &types.InvoiceReconciliationResponse{
		Data: types.InvoiceReconciliationData{Side: side, List: []types.InvoiceReconciliationPartner{}},
	}

	partnerIDFilter := strings.TrimSpace(req.PartnerId)
	entityFilter := strings.TrimSpace(req.OperatingEntityId)
	if entityFilter != "" {
		if _, e := primitive.ObjectIDFromHex(entityFilter); e != nil {
			return &types.InvoiceReconciliationResponse{Code: http.StatusBadRequest, Msg: "我方交易主体ID格式错误"}, nil
		}
	}
	keyword := strings.ToLower(strings.TrimSpace(req.Keyword))
	startUnix, endUnix, dateErr := timex.ParseDateRange(req.DateStart, req.DateEnd, false)
	if dateErr != nil {
		resp.Code = http.StatusBadRequest
		resp.Msg = "日期范围不合法"
		return resp, nil
	}
	rangeStartDay := timex.DayKey(startUnix)
	rangeEndDay := timex.DayKey(endUnix)

	buckets := make(map[string]*partnerBucket)
	ensureBucket := func(id, name string) *partnerBucket {
		b, ok := buckets[id]
		if !ok {
			b = &partnerBucket{id: id, name: name, defaultTaxMode: code.TaxModeUnset, months: map[string]*monthBucket{}}
			buckets[id] = b
		}
		return b
	}

	// 1. 加载伙伴信息
	if side == code.ReconcileSideSupplier {
		filter := bson.M{"status": bson.M{"$ne": "删除"}}
		if partnerIDFilter != "" {
			if oid, e := primitive.ObjectIDFromHex(partnerIDFilter); e == nil {
				filter["_id"] = oid
			} else {
				return &types.InvoiceReconciliationResponse{Code: http.StatusBadRequest, Msg: "供应商ID格式错误"}, nil
			}
		}
		cur, err := l.svcCtx.SupplierModel.Find(l.ctx, filter)
		if err != nil {
			return &types.InvoiceReconciliationResponse{Code: http.StatusInternalServerError, Msg: "服务器内部错误"}, nil
		}
		defer cur.Close(l.ctx)
		var rows []model.Supplier
		if err = cur.All(l.ctx, &rows); err != nil {
			return &types.InvoiceReconciliationResponse{Code: http.StatusInternalServerError, Msg: "服务器内部错误"}, nil
		}
		for _, r := range rows {
			if keyword != "" && !strings.Contains(strings.ToLower(r.Name), keyword) && !strings.Contains(strings.ToLower(r.Code), keyword) {
				continue
			}
			b := ensureBucket(r.Id.Hex(), r.Name)
			b.defaultTaxMode = code.EffectivePartnerDefaultTaxMode(r.DefaultTaxMode)
			b.reconciledUntilDate = r.ReconciledUntilDate
			b.operatingEntityId = strings.TrimSpace(r.OperatingEntityId)
			b.operatingEntityName = strings.TrimSpace(r.OperatingEntityName)
			b.operatingEntityShortName = strings.TrimSpace(r.OperatingEntityShortName)
		}
	} else {
		filter := bson.M{"is_deleted": bson.M{"$ne": true}, "status": bson.M{"$ne": "删除"}}
		if partnerIDFilter != "" {
			if oid, e := primitive.ObjectIDFromHex(partnerIDFilter); e == nil {
				filter["_id"] = oid
			} else {
				return &types.InvoiceReconciliationResponse{Code: http.StatusBadRequest, Msg: "客户ID格式错误"}, nil
			}
		}
		cur, err := l.svcCtx.CustomerModel.Find(l.ctx, filter)
		if err != nil {
			return &types.InvoiceReconciliationResponse{Code: http.StatusInternalServerError, Msg: "服务器内部错误"}, nil
		}
		defer cur.Close(l.ctx)
		var rows []model.Customer
		if err = cur.All(l.ctx, &rows); err != nil {
			return &types.InvoiceReconciliationResponse{Code: http.StatusInternalServerError, Msg: "服务器内部错误"}, nil
		}
		for _, r := range rows {
			if keyword != "" && !strings.Contains(strings.ToLower(r.Name), keyword) && !strings.Contains(strings.ToLower(r.Code), keyword) {
				continue
			}
			b := ensureBucket(r.Id.Hex(), r.Name)
			b.defaultTaxMode = code.EffectivePartnerDefaultTaxMode(r.DefaultTaxMode)
			b.reconciledUntilDate = r.ReconciledUntilDate
			b.operatingEntityId = strings.TrimSpace(r.OperatingEntityId)
			b.operatingEntityName = strings.TrimSpace(r.OperatingEntityName)
			b.operatingEntityShortName = strings.TrimSpace(r.OperatingEntityShortName)
		}
	}

	if len(buckets) == 0 {
		resp.Code = http.StatusOK
		resp.Msg = "成功"
		return resp, nil
	}

	entityIDs := make([]string, 0, len(buckets))
	for _, b := range buckets {
		if b.operatingEntityId != "" {
			entityIDs = append(entityIDs, b.operatingEntityId)
		}
	}
	if entityMap, mapErr := svc.ResolveOperatingEntityMap(l.ctx, l.svcCtx, entityIDs); mapErr == nil {
		for _, b := range buckets {
			if snap, ok := entityMap[b.operatingEntityId]; ok {
				if snap.Name != "" {
					b.operatingEntityName = snap.Name
				}
				b.operatingEntityShortName = snap.ShortName
			}
		}
	}

	partnerIDs := make([]string, 0, len(buckets))
	for id := range buckets {
		partnerIDs = append(partnerIDs, id)
	}

	// 2. 加载期初差额
	openCur, err := l.svcCtx.InvoiceOpeningBalanceModel.Find(l.ctx, bson.M{
		"partner_type": side,
		"partner_id":   bson.M{"$in": partnerIDs},
	})
	if err != nil {
		return &types.InvoiceReconciliationResponse{Code: http.StatusInternalServerError, Msg: "服务器内部错误"}, nil
	}
	defer openCur.Close(l.ctx)
	var openings []model.InvoiceOpeningBalance
	if err = openCur.All(l.ctx, &openings); err != nil {
		return &types.InvoiceReconciliationResponse{Code: http.StatusInternalServerError, Msg: "服务器内部错误"}, nil
	}
	for _, op := range openings {
		if b, ok := buckets[op.PartnerId]; ok {
			if entityFilter != "" && b.operatingEntityId != entityFilter {
				continue
			}
			b.openingAsOfDate = op.AsOfDate
			b.openingMinor = op.AmountMinor
			b.openingVersion = op.Version
		}
	}

	// 3. 聚合业务发生额 + 发票金额
	if side == code.ReconcileSideSupplier {
		if err = l.aggregateSupplierSide(buckets, partnerIDs, entityFilter, rangeStartDay, rangeEndDay); err != nil {
			l.Errorf("聚合供应商发票差额: %v", err)
			return &types.InvoiceReconciliationResponse{Code: http.StatusInternalServerError, Msg: "服务器内部错误"}, nil
		}
	} else {
		if err = l.aggregateCustomerSide(buckets, partnerIDs, entityFilter, rangeStartDay, rangeEndDay); err != nil {
			l.Errorf("聚合客户发票差额: %v", err)
			return &types.InvoiceReconciliationResponse{Code: http.StatusInternalServerError, Msg: "服务器内部错误"}, nil
		}
	}

	// 4. 组装结果与汇总
	var summary types.InvoiceReconciliationSummary
	var totalOpening, totalBiz, totalInv, totalClosing int64
	for _, b := range buckets {
		if entityFilter != "" && b.operatingEntityId != entityFilter && !b.hasMatchedDocs {
			continue
		}
		rangeStartMinor := b.openingMinor + b.preRangeBizMinor - b.preRangeInvMinor
		closingMinor := rangeStartMinor + b.periodBizMinor - b.periodInvMinor
		if req.OnlyNonzero && closingMinor == 0 && b.unpricedCount == 0 {
			continue
		}
		monthKeys := make([]string, 0, len(b.months))
		for mk := range b.months {
			monthKeys = append(monthKeys, mk)
		}
		sort.Strings(monthKeys)
		running := rangeStartMinor
		monthly := make([]types.InvoiceReconciliationMonth, 0, len(monthKeys))
		for _, mk := range monthKeys {
			mb := b.months[mk]
			delta := mb.bizMinor - mb.invMinor
			running += delta
			monthly = append(monthly, types.InvoiceReconciliationMonth{
				Month:          mk,
				BusinessAmount: code.MinorToMoney(mb.bizMinor),
				InvoiceAmount:  code.MinorToMoney(mb.invMinor),
				DeltaAmount:    code.MinorToMoney(delta),
				CumulativeGap:  code.MinorToMoney(running),
				UnpricedCount:  mb.unpricedCount,
			})
		}

		totalOpening += b.openingMinor
		totalBiz += b.periodBizMinor
		totalInv += b.periodInvMinor
		totalClosing += closingMinor
		summary.PartnerCount++
		summary.TotalUnpricedCount += b.unpricedCount

		resp.Data.List = append(resp.Data.List, types.InvoiceReconciliationPartner{
			PartnerId:                b.id,
			PartnerName:              b.name,
			OperatingEntityId:        b.operatingEntityId,
			OperatingEntityName:      b.operatingEntityName,
			OperatingEntityShortName: b.operatingEntityShortName,
			DefaultTaxMode:           b.defaultTaxMode,
			ReconciledUntilDate:  b.reconciledUntilDate,
			OpeningAsOfDate:      b.openingAsOfDate,
			OpeningBalance:       code.MinorToMoney(b.openingMinor),
			OpeningVersion:       b.openingVersion,
			RangeStartBalance:    code.MinorToMoney(rangeStartMinor),
			PeriodBusinessAmount: code.MinorToMoney(b.periodBizMinor),
			PeriodInvoiceAmount:  code.MinorToMoney(b.periodInvMinor),
			ClosingGap:           code.MinorToMoney(closingMinor),
			UnpricedCount:        b.unpricedCount,
			Monthly:              monthly,
		})
	}

	sort.Slice(resp.Data.List, func(i, j int) bool {
		if resp.Data.List[i].ClosingGap != resp.Data.List[j].ClosingGap {
			return resp.Data.List[i].ClosingGap > resp.Data.List[j].ClosingGap
		}
		return resp.Data.List[i].PartnerName < resp.Data.List[j].PartnerName
	})

	summary.TotalOpeningBalance = code.MinorToMoney(totalOpening)
	summary.TotalBusinessAmount = code.MinorToMoney(totalBiz)
	summary.TotalInvoiceAmount = code.MinorToMoney(totalInv)
	summary.TotalClosingGap = code.MinorToMoney(totalClosing)
	resp.Data.Summary = summary
	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}

func docMatchesOperatingEntity(docEntityID, partnerEntityID, filterEntityID string) bool {
	if filterEntityID == "" {
		return true
	}
	if d := strings.TrimSpace(docEntityID); d != "" {
		return d == filterEntityID
	}
	return strings.TrimSpace(partnerEntityID) == filterEntityID
}

func (l *ReconciliationLogic) aggregateSupplierSide(buckets map[string]*partnerBucket, supplierIDs []string, entityFilter string, rangeStartDay, rangeEndDay int) error {
	// 采购入库 + 外协入库（非作废、已财务核验、排除历史 AUTO_IN_）
	rcCur, err := l.svcCtx.InboundReceiptModel.Find(l.ctx, bson.M{
		"supplier_id": bson.M{"$in": supplierIDs},
		"type":        bson.M{"$in": bson.A{"采购入库", "外协入库"}},
		"status":      bson.M{"$ne": "作废"},
		"$or": bson.A{
			bson.M{"finance_status": code.InboundFinanceStatusApproved},
			bson.M{"finance_status": ""},
			bson.M{"finance_status": bson.M{"$exists": false}},
		},
	})
	if err != nil {
		return err
	}
	defer rcCur.Close(l.ctx)
	var receipts []model.InboundReceipt
	if err = rcCur.All(l.ctx, &receipts); err != nil {
		return err
	}
	receiptByID := make(map[string]model.InboundReceipt, len(receipts))
	receiptIDs := make([]string, 0, len(receipts))
	for _, r := range receipts {
		if code.IsAutoInboundCode(r.Code) {
			continue
		}
		rid := r.Id.Hex()
		receiptByID[rid] = r
		receiptIDs = append(receiptIDs, rid)
	}

	if len(receiptIDs) > 0 {
		// 双轨读取：存在历史批次子记录的旧单按旧批次聚合；无批次子记录的新版单表入库单直接按主单聚合
		legacyMatched := make(map[string]bool)
		if l.svcCtx.InboundReceiptReceiveModel != nil {
			recCur, e := l.svcCtx.InboundReceiptReceiveModel.Find(l.ctx, bson.M{
				"inbound_receipt_id": bson.M{"$in": receiptIDs},
			})
			if e != nil {
				return e
			}
			defer recCur.Close(l.ctx)
			var records []model.InboundReceive
			if e = recCur.All(l.ctx, &records); e != nil {
				return e
			}
			for _, rec := range records {
				legacyMatched[rec.InboundReceiptId] = true
				r, ok := receiptByID[rec.InboundReceiptId]
				if !ok {
					continue
				}
				b, ok := buckets[r.SupplierId]
				if !ok {
					continue
				}
				if !docMatchesOperatingEntity(r.OperatingEntityId, b.operatingEntityId, entityFilter) {
					continue
				}
				b.hasMatchedDocs = true
				billableMinor, unpriced := inboundBatchBillable(r, rec)
				bizDate := rec.ReceivingDate
				if bizDate == 0 {
					bizDate = r.ReceivingDate
				}
				b.addEvent(bizDate, false, billableMinor, unpriced, rangeStartDay, rangeEndDay)
			}
		}

		for _, rid := range receiptIDs {
			if legacyMatched[rid] {
				continue
			}
			r := receiptByID[rid]
			// 仅统计已入库/历史已收货单据，跳过历史未收货的草稿老单
			if r.Status != code.InboundStatusReceived && r.Status != "部分入库" && r.Status != "入库完成" {
				continue
			}
			b, ok := buckets[r.SupplierId]
			if !ok {
				continue
			}
			if !docMatchesOperatingEntity(r.OperatingEntityId, b.operatingEntityId, entityFilter) {
				continue
			}
			b.hasMatchedDocs = true
			billableMinor, unpriced := inboundReceiptBillable(r)
			bizDate := r.ReceivingDate
			if bizDate == 0 {
				bizDate = r.CreatedAt
			}
			b.addEvent(bizDate, false, billableMinor, unpriced, rangeStartDay, rangeEndDay)
		}
	}

	// 有效进项发票
	invCur, err := l.svcCtx.SupplierInvoiceModel.Find(l.ctx, bson.M{
		"supplier_id": bson.M{"$in": supplierIDs},
		"status":      "active",
	})
	if err != nil {
		return err
	}
	defer invCur.Close(l.ctx)
	var invoices []model.SupplierInvoice
	if err = invCur.All(l.ctx, &invoices); err != nil {
		return err
	}
	for _, inv := range invoices {
		if b, ok := buckets[inv.SupplierId]; ok {
			if !docMatchesOperatingEntity(inv.OperatingEntityId, b.operatingEntityId, entityFilter) {
				continue
			}
			b.hasMatchedDocs = true
			b.addEvent(inv.InvoiceDate, true, inv.TotalAmountMinor, 0, rangeStartDay, rangeEndDay)
		}
	}
	return nil
}

func (l *ReconciliationLogic) aggregateCustomerSide(buckets map[string]*partnerBucket, customerIDs []string, entityFilter string, rangeStartDay, rangeEndDay int) error {
	// 已签收的销售/样品出库（排除赠品）
	outCur, err := l.svcCtx.OutboundOrderModel.Find(l.ctx, bson.M{
		"customer_id": bson.M{"$in": customerIDs},
		"status":      "已签收",
	})
	if err != nil {
		return err
	}
	defer outCur.Close(l.ctx)
	var orders []model.OutboundOrder
	if err = outCur.All(l.ctx, &orders); err != nil {
		return err
	}
	for _, o := range orders {
		tc := o.TypeCode
		if tc == "" {
			tc = code.OutboundTypeCodeFromLabel(o.Type)
		}
		if !code.ShouldCreateReceivable(tc) {
			continue
		}
		b, ok := buckets[o.CustomerId]
		if !ok {
			continue
		}
		if !docMatchesOperatingEntity(o.OperatingEntityId, b.operatingEntityId, entityFilter) {
			continue
		}
		b.hasMatchedDocs = true
		billableMinor, unpriced := outboundOrderBillable(o)
		bizDate := o.ReceiptTime
		if bizDate == 0 {
			bizDate = o.DepartureTime
		}
		b.addEvent(bizDate, false, billableMinor, unpriced, rangeStartDay, rangeEndDay)
	}

	// 扣减客户退货入库（含税部分才扣减开票池；双轨兼容历史批次旧单与新版单表已核验入库单）
	retCur, err := l.svcCtx.InboundReceiptModel.Find(l.ctx, bson.M{
		"customer_id": bson.M{"$in": customerIDs},
		"type":        "退货入库",
		"status":      bson.M{"$ne": "作废"},
		"$or": bson.A{
			bson.M{"finance_status": code.InboundFinanceStatusApproved},
			bson.M{"finance_status": ""},
			bson.M{"finance_status": bson.M{"$exists": false}},
		},
	})
	if err != nil {
		return err
	}
	defer retCur.Close(l.ctx)
	var returns []model.InboundReceipt
	if err = retCur.All(l.ctx, &returns); err != nil {
		return err
	}
	retByID := make(map[string]model.InboundReceipt, len(returns))
	retIDs := make([]string, 0, len(returns))
	for _, r := range returns {
		rid := r.Id.Hex()
		retByID[rid] = r
		retIDs = append(retIDs, rid)
	}
	if len(retIDs) > 0 {
		legacyMatched := make(map[string]bool)
		if l.svcCtx.InboundReceiptReceiveModel != nil {
			recCur, e := l.svcCtx.InboundReceiptReceiveModel.Find(l.ctx, bson.M{
				"inbound_receipt_id": bson.M{"$in": retIDs},
			})
			if e != nil {
				return e
			}
			defer recCur.Close(l.ctx)
			var records []model.InboundReceive
			if e = recCur.All(l.ctx, &records); e != nil {
				return e
			}
			for _, rec := range records {
				legacyMatched[rec.InboundReceiptId] = true
				r, ok := retByID[rec.InboundReceiptId]
				if !ok {
					continue
				}
				b, ok := buckets[r.CustomerId]
				if !ok {
					continue
				}
				if !docMatchesOperatingEntity(r.OperatingEntityId, b.operatingEntityId, entityFilter) {
					continue
				}
				b.hasMatchedDocs = true
				billableMinor, unpriced := inboundBatchBillable(r, rec)
				// 退货入库金额为负（已在新逻辑中存负值），老数据可能存正值，统一确保为负值以扣减销售开票池
				if billableMinor > 0 {
					billableMinor = -billableMinor
				}
				bizDate := rec.ReceivingDate
				if bizDate == 0 {
					bizDate = r.ReceivingDate
				}
				b.addEvent(bizDate, false, billableMinor, unpriced, rangeStartDay, rangeEndDay)
			}
		}

		for _, rid := range retIDs {
			if legacyMatched[rid] {
				continue
			}
			r := retByID[rid]
			if r.Status != code.InboundStatusReceived && r.Status != "部分入库" && r.Status != "入库完成" {
				continue
			}
			b, ok := buckets[r.CustomerId]
			if !ok {
				continue
			}
			if !docMatchesOperatingEntity(r.OperatingEntityId, b.operatingEntityId, entityFilter) {
				continue
			}
			b.hasMatchedDocs = true
			billableMinor, unpriced := inboundReceiptBillable(r)
			if billableMinor > 0 {
				billableMinor = -billableMinor
			}
			bizDate := r.ReceivingDate
			if bizDate == 0 {
				bizDate = r.CreatedAt
			}
			b.addEvent(bizDate, false, billableMinor, unpriced, rangeStartDay, rangeEndDay)
		}
	}

	// 有效销售开票
	invCur, err := l.svcCtx.CustomerInvoiceModel.Find(l.ctx, bson.M{
		"customer_id": bson.M{"$in": customerIDs},
		"status":      "active",
	})
	if err != nil {
		return err
	}
	defer invCur.Close(l.ctx)
	var invoices []model.CustomerInvoice
	if err = invCur.All(l.ctx, &invoices); err != nil {
		return err
	}
	for _, inv := range invoices {
		if b, ok := buckets[inv.CustomerId]; ok {
			if !docMatchesOperatingEntity(inv.OperatingEntityId, b.operatingEntityId, entityFilter) {
				continue
			}
			b.hasMatchedDocs = true
			b.addEvent(inv.InvoiceDate, true, inv.TotalAmountMinor, 0, rangeStartDay, rangeEndDay)
		}
	}
	return nil
}

func inboundReceiptBillable(receipt model.InboundReceipt) (int64, int) {
	hasTaxMeta := receipt.TaxableAmountMinor != 0 || receipt.UnpricedLineCount > 0 || receipt.TaxMode != ""
	if !hasTaxMeta {
		for _, m := range receipt.Materials {
			if m.TaxMode != "" {
				hasTaxMeta = true
				break
			}
		}
	}
	if hasTaxMeta {
		return receipt.TaxableAmountMinor, receipt.UnpricedLineCount
	}
	unpriced := 0
	sum := decimal.Zero
	for _, m := range receipt.Materials {
		qty := m.ActualQuantity
		if qty <= 0 {
			qty = m.EstimatedQuantity
		}
		if qty > 0 && m.Price <= 0 {
			unpriced++
		}
		sum = sum.Add(decimal.NewFromFloat(qty).Mul(decimal.NewFromFloat(m.Price)))
	}
	if receipt.TotalAmount != 0 {
		return code.MoneyToMinor(receipt.TotalAmount), unpriced
	}
	return code.DecimalToMinor(sum), unpriced
}

func inboundBatchBillable(receipt model.InboundReceipt, rec model.InboundReceive) (int64, int) {
	// 若已记录计税开票池（包含未税行算出的 0），直接用行级重算结果或缓存
	hasTaxMeta := rec.TaxableAmountMinor != 0 || rec.UnpricedLineCount > 0
	if !hasTaxMeta {
		for _, m := range rec.Materials {
			if m.TaxMode != "" {
				hasTaxMeta = true
				break
			}
		}
	}
	if hasTaxMeta {
		return rec.TaxableAmountMinor, rec.UnpricedLineCount
	}
	// 兼容历史批次：默认按含税，使用批次 total_amount 或明细合计
	unpriced := 0
	sum := decimal.Zero
	for _, m := range rec.Materials {
		if m.ActualQuantity > 0 && m.Price <= 0 {
			unpriced++
		}
		sum = sum.Add(decimal.NewFromFloat(m.ActualQuantity).Mul(decimal.NewFromFloat(m.Price)))
	}
	if rec.TotalAmount != 0 {
		return code.MoneyToMinor(rec.TotalAmount), unpriced
	}
	return code.DecimalToMinor(sum), unpriced
}

func outboundOrderBillable(order model.OutboundOrder) (int64, int) {
	if order.TaxMode != "" || order.FinanceStatus == code.OutboundFinanceStatusPendingReview {
		unpriced := order.UnpricedLineCount
		if unpriced == 0 && (order.PriceStatus == code.OutboundPriceStatusUnpriced || order.PriceStatus == code.OutboundPriceStatusPartialPriced || order.FinanceStatus == code.OutboundFinanceStatusPendingReview) {
			unpriced = 1
		}
		return order.TaxableAmountMinor, unpriced
	}
	// 兼容历史出库单：缺省按含税使用 total_amount
	unpriced := 0
	if order.PriceStatus == code.OutboundPriceStatusUnpriced || order.PriceStatus == code.OutboundPriceStatusPartialPriced {
		unpriced = 1
	}
	return code.MoneyToMinor(order.TotalAmount), unpriced
}
