package outbound

import (
	customerfinance "api/internal/logic/customer/finance"
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	financeCode "api/pkg/code"
	"context"
	"fmt"
	"net/http"
	"strings"
	"time"

	"github.com/shopspring/decimal"
	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
)

type ReviseLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewReviseLogic(ctx context.Context, svcCtx *svc.ServiceContext) *ReviseLogic {
	return &ReviseLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *ReviseLogic) Revise(req *types.OutboundOrderReviseRequest) (resp *types.BaseResponse, err error) {
	return runOutboundMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewReviseLogic(ctx, l.svcCtx).revise(req)
	})
}

func (l *ReviseLogic) revise(req *types.OutboundOrderReviseRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	order, err := l.findOutboundOrder(l.ctx, strings.TrimSpace(req.Code))
	if err != nil {
		if err == mongo.ErrNoDocuments {
			resp.Code = http.StatusBadRequest
			resp.Msg = "出库单不存在"
			return resp, nil
		}
		l.Errorf("查询出库单[%s]: %v", req.Code, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	if strings.TrimSpace(req.CustomerId) != order.CustomerId {
		resp.Code = http.StatusBadRequest
		resp.Msg = "出库单与客户不匹配"
		return resp, nil
	}

	bizDate := order.ReceiptTime
	if bizDate == 0 {
		bizDate = order.DepartureTime
	}
	if lockReason, lockErr := customerfinance.CheckDocumentLock(l.ctx, l.svcCtx, customerfinance.DocumentLockCheck{
		DocType:   financeCode.RevisionDocOutbound,
		DocCode:   order.Code,
		PartnerId: order.CustomerId,
		PartnerIs: "customer",
		BizDate:   bizDate,
		LockFlags: order.LockFlags,
	}); lockErr != nil {
		return nil, lockErr
	} else if lockReason != "" {
		resp.Code = http.StatusConflict
		resp.Msg = lockReason
		return resp, nil
	}

	materials, err := l.outboundMaterials(l.ctx, order.Code)
	if err != nil {
		l.Errorf("查询出库单[%s]物料列表: %v", order.Code, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	materialsMap := make(map[string]model.OutboundOrderMaterial, len(materials))
	for _, one := range materials {
		materialsMap[one.MaterialId] = one
	}

	pricePatch := make(map[string]float64, len(req.MaterialsPrice))
	for _, one := range req.MaterialsPrice {
		if _, exists := pricePatch[one.MaterialId]; exists {
			resp.Code = http.StatusBadRequest
			resp.Msg = "物料价格不允许重复提交"
			return resp, nil
		}
		if _, ok := materialsMap[one.MaterialId]; !ok {
			resp.Code = http.StatusBadRequest
			resp.Msg = "缺少部分物料的价格"
			return resp, nil
		}
		pricePatch[one.MaterialId] = one.Price
	}
	if len(materials) < len(req.MaterialsPrice) {
		resp.Code = http.StatusBadRequest
		resp.Msg = "请勿提供多余物料"
		return resp, nil
	}

	// 价格补丁先写入，再在同一事务内重读完整物料清单，避免并发补价时用旧快照计算应收。
	if err = l.patchMaterialPrices(l.ctx, order.Code, materialsMap, order.TaxMode, req.MaterialsPrice); err != nil {
		l.Errorf("批量更新出库单[%s]物料单价: %v", order.Code, err)
		return nil, err
	}

	if err = l.upsertCustomerMaterialPrices(l.ctx, req.CustomerId, order.CustomerName, materialsMap, req.MaterialsPrice); err != nil {
		return nil, err
	}

	materials, err = l.outboundMaterials(l.ctx, order.Code)
	if err != nil {
		l.Errorf("重读出库单[%s]物料列表: %v", order.Code, err)
		return nil, err
	}

	amount, priceStatus := computeOutboundPricing(order, materials)
	outboundTypeCode := order.TypeCode
	if outboundTypeCode == "" {
		outboundTypeCode = financeCode.OutboundTypeCodeFromLabel(order.Type)
	}

	revisionNo := order.RevisionNo + 1
	nextARStatus := financeCode.OutboundARStatusNotApplicable
	shouldCreateAR := financeCode.ShouldCreateReceivable(outboundTypeCode)
	if shouldCreateAR {
		nextARStatus = financeCode.OutboundARStatusPending
	}

	// 已签收出库单只能通过追加流水修正应收，保留完整审计链。
	if order.Status == "已签收" && shouldCreateAR {
		postedAmount, originalTransactionId, hasAdjustment, e := l.orderPostedAmount(l.ctx, order)
		if e != nil {
			if msg, isBusiness := customerfinance.IsBusinessError(e); isBusiness {
				resp.Code = http.StatusBadRequest
				resp.Msg = msg
				return resp, nil
			}
			l.Errorf("查询出库单[%s]应收流水: %v", order.Code, e)
			return nil, e
		}

		if priceStatus != financeCode.OutboundPriceStatusFullyPriced {
			if !postedAmount.IsZero() {
				resp.Code = http.StatusBadRequest
				resp.Msg = "已入账出库单不能改为未定价或部分定价"
				return resp, nil
			}
		} else {
			insertedAdjustment := false
			amountDelta := amount.Sub(postedAmount)
			if !amountDelta.IsZero() {
				transactionType := financeCode.TransactionTypeARAdjustment
				direction := financeCode.TransactionDirectionIncrease
				remark := fmt.Sprintf("出库单[%s]核价调整", order.Code)
				idempotencyKey := financeCode.IdempotencyKey(financeCode.TransactionTypeARAdjustment, order.Id.Hex(), fmt.Sprintf("%d", revisionNo))
				if amountDelta.IsNegative() {
					direction = financeCode.TransactionDirectionDecrease
				}
				if originalTransactionId == "" && amountDelta.IsPositive() {
					transactionType = financeCode.TransactionTypeOutboundAR
					direction = financeCode.TransactionDirectionIncrease
					remark = "补齐价格后生成应收"
					idempotencyKey = financeCode.IdempotencyKey(financeCode.TransactionTypeOutboundAR, order.Id.Hex())
				}
				if transactionType == financeCode.TransactionTypeARAdjustment {
					insertedAdjustment = true
				}

				now := time.Now().Unix()
				uid, uname := ctxActor(l.ctx)
				if _, err = customerfinance.PostTransaction(l.ctx, l.svcCtx, customerfinance.PostTransactionRequest{
					TransactionType:       transactionType,
					Direction:             direction,
					Status:                financeCode.TransactionStatusConfirmed,
					Code:                  financeCode.NextCustomerTransactionCode(),
					OrderCode:             order.Code,
					SourceType:            financeCode.SourceTypeOutboundOrder,
					SourceId:              order.Id.Hex(),
					SourceCode:            order.Code,
					IdempotencyKey:        idempotencyKey,
					OriginalTransactionId: originalTransactionId,
					CustomerId:            order.CustomerId,
					CustomerName:          order.CustomerName,
					Amount:                amountDelta.Abs().InexactFloat64(),
					Annex:                 order.Annex,
					Remark:                remark,
					Time:                  now,
					Creator:               uid,
					CreatorName:           uname,
					CreatedAt:             now,
				}); err != nil {
					if msg, isBusiness := customerfinance.IsBusinessError(err); isBusiness {
						resp.Code = http.StatusBadRequest
						resp.Msg = msg
						return resp, nil
					}
					l.Errorf("新增出库单[%s]核价调整流水: %v", order.Code, err)
					return nil, err
				}
			}

			nextARStatus = financeCode.OutboundARStatusPosted
			if hasAdjustment || insertedAdjustment {
				nextARStatus = financeCode.OutboundARStatusAdjusted
			}
		}
	}

	var taxableMinor int64
	unpricedCount := 0
	for _, m := range materials {
		taxableMinor += financeCode.BillableLineAmountMinor(m.TaxMode, m.Quantity, m.Price)
		if m.Price <= 0 {
			unpricedCount++
		}
	}
	nextHeaderTaxMode := resolveRevisedHeaderTaxMode(order.TaxMode, materials)
	update := bson.M{
		"$set": bson.M{
			"total_amount":         amount.InexactFloat64(),
			"tax_mode":             nextHeaderTaxMode,
			"taxable_amount_minor": taxableMinor,
			"unpriced_line_count":  unpricedCount,
			"type_code":            outboundTypeCode,
			"price_status":         priceStatus,
			"ar_status":            nextARStatus,
			"revision_no":          revisionNo,
			"updated_at":           time.Now().Unix(),
		},
	}
	// 同时校验 status 与 revision_no，防止核价与签收/状态变更并发交叉
	updateRes, err := l.svcCtx.OutboundOrderModel.UpdateOne(l.ctx, outboundStateFilter(order), update)
	if err != nil {
		l.Errorf("更新出库单[%s]财务状态: %v", order.Code, err)
		return nil, err
	}
	if updateRes.MatchedCount != 1 {
		resp.Code = http.StatusConflict
		resp.Msg = "出库单已被其他操作修改，请刷新后重试"
		return resp, nil
	}

	uid, uname := ctxActor(l.ctx)
	_ = customerfinance.WriteRevisionLog(l.ctx, l.svcCtx, model.OrderRevisionLog{
		DocType:      financeCode.RevisionDocOutbound,
		DocId:        order.Id.Hex(),
		DocCode:      order.Code,
		Action:       financeCode.RevisionActionRevise,
		RevisionNo:   revisionNo,
		Reason:       "核价与计税修正",
		Before:       bson.M{"total_amount": order.TotalAmount, "tax_mode": financeCode.EffectiveTaxMode(order.TaxMode), "taxable_amount_minor": order.TaxableAmountMinor},
		After:        bson.M{"total_amount": amount.InexactFloat64(), "tax_mode": nextHeaderTaxMode, "taxable_amount_minor": taxableMinor},
		Operator:     uid,
		OperatorName: uname,
		CreatedAt:    time.Now().Unix(),
	})

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}

func (l *ReviseLogic) findOutboundOrder(ctx context.Context, code string) (model.OutboundOrder, error) {
	var order model.OutboundOrder
	err := l.svcCtx.OutboundOrderModel.FindOne(ctx, bson.M{"code": code}).Decode(&order)
	return order, err
}

func (l *ReviseLogic) outboundMaterials(ctx context.Context, orderCode string) ([]model.OutboundOrderMaterial, error) {
	cur, err := l.svcCtx.OutboundMaterialModel.Find(ctx, bson.M{"order_code": orderCode})
	if err != nil {
		return nil, err
	}
	defer cur.Close(ctx)

	var materials []model.OutboundOrderMaterial
	if err = cur.All(ctx, &materials); err != nil {
		return nil, err
	}
	return materials, nil
}

func (l *ReviseLogic) patchMaterialPrices(ctx context.Context, orderCode string, materialsMap map[string]model.OutboundOrderMaterial, headerTaxMode string, prices []types.OutboundMaterialPrice) error {
	bulkWrites := make([]mongo.WriteModel, 0, len(prices))
	for _, one := range prices {
		orig := materialsMap[one.MaterialId]
		lineTaxMode := financeCode.EffectiveTaxMode(orig.TaxMode)
		if orig.TaxMode == "" {
			lineTaxMode = financeCode.EffectiveTaxMode(headerTaxMode)
		}
		if strings.TrimSpace(one.TaxMode) != "" {
			lineTaxMode = financeCode.EffectiveTaxMode(one.TaxMode)
		}
		billableMinor := financeCode.BillableLineAmountMinor(lineTaxMode, orig.Quantity, one.Price)
		bulkWrite := mongo.NewUpdateOneModel()
		bulkWrite.SetFilter(bson.D{{Key: "order_code", Value: orderCode}, {Key: "material_id", Value: one.MaterialId}})
		bulkWrite.SetUpdate(bson.D{{Key: "$set", Value: bson.D{
			{Key: "price", Value: one.Price},
			{Key: "tax_mode", Value: lineTaxMode},
			{Key: "billable_amount_minor", Value: billableMinor},
		}}})
		bulkWrites = append(bulkWrites, bulkWrite)
	}
	if len(bulkWrites) == 0 {
		return nil
	}
	bulkRes, err := l.svcCtx.OutboundMaterialModel.BulkWrite(ctx, bulkWrites, &options.BulkWriteOptions{})
	if err != nil {
		return err
	}
	if bulkRes.MatchedCount != int64(len(bulkWrites)) {
		return fmt.Errorf("物料价格更新数量不匹配")
	}
	return nil
}

func (l *ReviseLogic) upsertCustomerMaterialPrices(ctx context.Context, customerId, customerName string, materialsMap map[string]model.OutboundOrderMaterial, prices []types.OutboundMaterialPrice) error {
	uid, uname := ctxActor(ctx)
	for _, one := range prices {
		if one.Price <= 0 {
			continue
		}
		update := bson.M{
			"$set": bson.M{
				"material":              one.MaterialId,
				"customer_id":           customerId,
				"customer_name":         customerName,
				"price":                 one.Price,
				"creator":               uid,
				"creator_name":          uname,
				"source_type":           financeCode.MaterialPriceSourceOutbound,
				"source_quote_id":       "",
				"source_delivery_id":    "",
				"source_valid":          true,
				"source_invalid_reason": "",
			},
			// 复用已有价格时保留首次创建时间，避免旧价被重新排到最新。
			"$setOnInsert": bson.M{"created_at": time.Now().Unix()},
		}
		if _, err := l.svcCtx.MaterialPriceModel.UpdateOne(
			ctx,
			bson.M{"material": one.MaterialId, "customer_id": customerId, "price": one.Price},
			update,
			options.Update().SetUpsert(true),
		); err != nil {
			material := materialsMap[one.MaterialId]
			l.Errorf("存储客户[%s]物料[%s][%s]单价: %v", customerId, one.MaterialId, material.Model, err)
			return err
		}
	}
	return nil
}

func (l *ReviseLogic) orderPostedAmount(ctx context.Context, order model.OutboundOrder) (decimal.Decimal, string, bool, error) {
	orderCount, err := l.svcCtx.OutboundOrderModel.CountDocuments(ctx, bson.M{"code": order.Code})
	if err != nil {
		return decimal.Zero, "", false, err
	}
	if orderCount != 1 {
		return decimal.Zero, "", false, removalError("出库单号无法唯一定位明细及历史流水，请先核对")
	}
	transactionFilter := bson.M{
		"$or": []bson.M{
			{"source_id": order.Id.Hex()},
			{"order_code": order.Code},
			{"source_code": order.Code},
		},
	}
	txCur, err := l.svcCtx.CustomerTransactionModel.Find(ctx, transactionFilter)
	if err != nil {
		return decimal.Zero, "", false, err
	}
	defer txCur.Close(ctx)

	var transactions []model.CustomerTransaction
	if err = txCur.All(ctx, &transactions); err != nil {
		return decimal.Zero, "", false, err
	}
	// Repricing and deletion must agree on ownership before calculating an AR
	// delta; a matching display code never overrides an explicit source ID.
	transactions, err = selectRemovalTransactions(order, transactions, true)
	if err != nil {
		return decimal.Zero, "", false, err
	}

	postedAmount := decimal.Zero
	originalTransactionId := ""
	hasAdjustment := false
	for _, record := range transactions {
		typeCode := customerfinance.TransactionType(record)
		if typeCode != financeCode.TransactionTypeOutboundAR && typeCode != financeCode.TransactionTypeARAdjustment {
			continue
		}
		if !financeCode.TransactionStatusCountsInBalance(record.Status) {
			continue
		}
		if originalTransactionId == "" && typeCode == financeCode.TransactionTypeOutboundAR {
			originalTransactionId = record.Id.Hex()
		}
		if typeCode == financeCode.TransactionTypeARAdjustment {
			hasAdjustment = true
		}
		delta, err := customerfinance.TransactionNet(record)
		if err != nil {
			return decimal.Zero, "", false, err
		}
		postedAmount = postedAmount.Add(delta)
	}
	return postedAmount, originalTransactionId, hasAdjustment, nil
}

func resolveRevisedHeaderTaxMode(existingHeaderTaxMode string, materials []model.OutboundOrderMaterial) string {
	if len(materials) == 0 {
		return financeCode.EffectiveTaxMode(existingHeaderTaxMode)
	}
	allIncluded := true
	allExcluded := true
	for _, m := range materials {
		if financeCode.EffectiveTaxMode(m.TaxMode) == financeCode.TaxModeExcluded {
			allIncluded = false
		} else {
			allExcluded = false
		}
	}
	switch {
	case allExcluded:
		return financeCode.TaxModeExcluded
	case allIncluded:
		return financeCode.TaxModeIncluded
	default:
		return financeCode.EffectiveTaxMode(existingHeaderTaxMode)
	}
}

func computeOutboundPricing(order model.OutboundOrder, materials []model.OutboundOrderMaterial) (decimal.Decimal, string) {
	amount := decimal.NewFromFloat(order.CarrierCost).Add(decimal.NewFromFloat(order.OtherCost))
	if len(materials) == 0 {
		return amount, financeCode.OutboundPriceStatusUnpriced
	}

	unpricedCount := 0
	for _, one := range materials {
		if one.Price <= 0 {
			unpricedCount++
		}
		amount = decimal.NewFromFloat(one.Quantity).Mul(decimal.NewFromFloat(one.Price)).Add(amount)
	}

	switch {
	case unpricedCount == len(materials):
		return amount, financeCode.OutboundPriceStatusUnpriced
	case unpricedCount > 0:
		return amount, financeCode.OutboundPriceStatusPartialPriced
	default:
		return amount, financeCode.OutboundPriceStatusFullyPriced
	}
}

func outboundRevisionFilter(orderId primitive.ObjectID, revisionNo int64) bson.M {
	if revisionNo == 0 {
		return bson.M{
			"_id": orderId,
			"$or": []bson.M{
				{"revision_no": int64(0)},
				{"revision_no": bson.M{"$exists": false}},
			},
		}
	}
	return bson.M{"_id": orderId, "revision_no": revisionNo}
}
