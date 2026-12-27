package outbound

import (
	customerfinance "api/internal/logic/customer/finance"
	materialdelivery "api/internal/logic/material/delivery"
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	financeCode "api/pkg/code"
	"context"
	"fmt"
	"math"
	"net/http"
	"strings"
	"time"

	"github.com/shopspring/decimal"
	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
)

type CorrectLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewCorrectLogic(ctx context.Context, svcCtx *svc.ServiceContext) *CorrectLogic {
	return &CorrectLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

// Correct 在保留原出库单 _id 与纸质单号 code 的前提下，原位修正数量、物料、客户、单价与计税方式。
// 仅适用于未锁定且未扣减历史库存的出库单。
func (l *CorrectLogic) Correct(req *types.OutboundOrderCorrectRequest) (*types.BaseResponse, error) {
	return runOutboundMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewCorrectLogic(ctx, l.svcCtx).correct(req)
	})
}

func (l *CorrectLogic) correct(req *types.OutboundOrderCorrectRequest) (*types.BaseResponse, error) {
	orderCode := strings.TrimSpace(req.Code)
	reason := strings.TrimSpace(req.Reason)
	if orderCode == "" {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "出库单号不能为空"}, nil
	}
	if reason == "" {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "请填写修正原因"}, nil
	}
	if len(req.Materials) == 0 {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "出库物料明细不能为空"}, nil
	}

	var order model.OutboundOrder
	if err := l.svcCtx.OutboundOrderModel.FindOne(l.ctx, bson.M{"code": orderCode}).Decode(&order); err != nil {
		if err == mongo.ErrNoDocuments {
			return &types.BaseResponse{Code: http.StatusNotFound, Msg: "出库单不存在"}, nil
		}
		return nil, fmt.Errorf("查询出库单[%s]: %w", orderCode, err)
	}
	if req.RevisionNo > 0 && req.RevisionNo != order.RevisionNo {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "出库单已被他人修改，请刷新后重试"}, nil
	}

	bizDate := order.ReceiptTime
	if bizDate == 0 {
		bizDate = order.DepartureTime
	}
	if lockReason, err := customerfinance.CheckDocumentLock(l.ctx, l.svcCtx, customerfinance.DocumentLockCheck{
		DocType:   financeCode.RevisionDocOutbound,
		DocCode:   order.Code,
		PartnerId: order.CustomerId,
		PartnerIs: "customer",
		BizDate:   bizDate,
		LockFlags: order.LockFlags,
	}); err != nil {
		return nil, fmt.Errorf("校验出库单锁状态: %w", err)
	} else if lockReason != "" {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: lockReason}, nil
	}

	// 查询现有明细
	oldCur, err := l.svcCtx.OutboundMaterialModel.Find(l.ctx, bson.M{"order_code": order.Code})
	if err != nil {
		return nil, fmt.Errorf("查询原出库明细: %w", err)
	}
	defer oldCur.Close(l.ctx)
	var oldMaterials []model.OutboundOrderMaterial
	if err = oldCur.All(l.ctx, &oldMaterials); err != nil {
		return nil, fmt.Errorf("解析原出库明细: %w", err)
	}

	// 历史上真实锁/扣过库存批次的旧单禁止原位修正，避免混入脏库存状态
	if order.InventoryDeducted {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "该历史出库单曾实际扣减库存，禁止直接修正；如需调整请走删除或退货入库"}, nil
	}
	for _, m := range oldMaterials {
		if len(m.Inventorys) > 0 {
			return &types.BaseResponse{Code: http.StatusConflict, Msg: "该历史出库单关联旧库存批次，禁止直接修正；如需调整请走删除或退货入库"}, nil
		}
	}

	// 校验新客户
	newCustomerID, err := primitive.ObjectIDFromHex(strings.TrimSpace(req.CustomerId))
	if err != nil || newCustomerID.IsZero() {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "客户ID格式错误"}, nil
	}
	var newCustomer model.Customer
	if err = l.svcCtx.CustomerModel.FindOne(l.ctx, bson.M{
		"_id":        newCustomerID,
		"is_deleted": bson.M{"$ne": true},
		"status":     bson.M{"$ne": "删除"},
	}).Decode(&newCustomer); err != nil {
		if err == mongo.ErrNoDocuments {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "目标客户不存在"}, nil
		}
		return nil, fmt.Errorf("查询目标客户: %w", err)
	}
	customerChanged := newCustomer.Id.Hex() != order.CustomerId
	if customerChanged {
		if lockReason, lockErr := customerfinance.CheckDocumentLock(l.ctx, l.svcCtx, customerfinance.DocumentLockCheck{
			DocType:   financeCode.RevisionDocOutbound,
			DocCode:   order.Code,
			PartnerId: newCustomer.Id.Hex(),
			PartnerIs: "customer",
			BizDate:   bizDate,
		}); lockErr != nil {
			return nil, lockErr
		} else if lockReason != "" {
			return &types.BaseResponse{Code: http.StatusConflict, Msg: "目标客户不可修正至此日期：" + lockReason}, nil
		}
	}

	// 校验新明细与物料
	seenMat := make(map[string]struct{}, len(req.Materials))
	newMatIDs := make([]primitive.ObjectID, 0, len(req.Materials))
	for _, line := range req.Materials {
		mid := strings.TrimSpace(line.MaterialId)
		oid, e := primitive.ObjectIDFromHex(mid)
		if e != nil || oid.IsZero() {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "物料ID格式错误"}, nil
		}
		if _, dup := seenMat[mid]; dup {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "修正后物料不允许重复"}, nil
		}
		seenMat[mid] = struct{}{}
		if line.Quantity <= 0 || math.IsNaN(line.Quantity) || math.IsInf(line.Quantity, 0) {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "物料数量必须大于0"}, nil
		}
		if line.Price < 0 || math.IsNaN(line.Price) || math.IsInf(line.Price, 0) {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "物料单价不能小于0"}, nil
		}
		if strings.TrimSpace(line.TaxMode) != "" {
			if _, ok := financeCode.ParseExplicitTaxMode(line.TaxMode); !ok {
				return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "物料计税方式不合法"}, nil
			}
		}
		newMatIDs = append(newMatIDs, oid)
	}

	// 检查若更换客户或移除物料，是否会悬空引用有效报价单
	removedAnyMaterial := false
	for _, om := range oldMaterials {
		if _, kept := seenMat[om.MaterialId]; !kept {
			removedAnyMaterial = true
			break
		}
	}
	if customerChanged || removedAnyMaterial {
		referenced, qErr := materialdelivery.HasOutboundQuoteReference(l.ctx, l.svcCtx, order.Code)
		if qErr != nil {
			return nil, fmt.Errorf("检查报价单引用: %w", qErr)
		}
		if referenced {
			return &types.BaseResponse{Code: http.StatusConflict, Msg: "该出库单已被历史报价单引用，不能更换客户或删除已引用物料"}, nil
		}
	}

	matCur, err := l.svcCtx.MaterialModel.Find(l.ctx, bson.M{"_id": bson.M{"$in": newMatIDs}})
	if err != nil {
		return nil, fmt.Errorf("查询物料信息: %w", err)
	}
	defer matCur.Close(l.ctx)
	var ms []model.Material
	if err = matCur.All(l.ctx, &ms); err != nil {
		return nil, fmt.Errorf("解析物料信息: %w", err)
	}
	matMap := make(map[string]model.Material, len(ms))
	for _, m := range ms {
		matMap[m.Id.Hex()] = m
	}
	if len(matMap) != len(req.Materials) {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "部分物料不存在"}, nil
	}

	// 计税与金额重算
	nextType := strings.TrimSpace(req.Type)
	if nextType == "" {
		nextType = order.Type
	}
	nextTypeCode := financeCode.OutboundTypeCodeFromLabel(nextType)
	if nextTypeCode == "" {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "不支持的出库类型"}, nil
	}
	headerTaxMode, taxErrMsg := financeCode.ResolveCorrectDocumentTaxMode(
		req.TaxMode,
		order.TaxMode,
		newCustomer.DefaultTaxMode,
		customerChanged,
		financeCode.ShouldCreateReceivable(nextTypeCode),
	)
	if taxErrMsg != "" {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: taxErrMsg}, nil
	}

	newMaterialDocs := make([]model.OutboundOrderMaterial, 0, len(req.Materials))
	newMaterialIfaces := make([]interface{}, 0, len(req.Materials))
	totalAmount := decimal.Zero
	var taxableMinor int64
	unpricedCount := 0
	for idx, line := range req.Materials {
		mid := strings.TrimSpace(line.MaterialId)
		m := matMap[mid]
		lineTaxMode := headerTaxMode
		if strings.TrimSpace(line.TaxMode) != "" {
			lineTaxMode = financeCode.EffectiveTaxMode(line.TaxMode)
		}
		if line.Price <= 0 {
			unpricedCount++
		}
		billableMinor := financeCode.BillableLineAmountMinor(lineTaxMode, line.Quantity, line.Price)
		taxableMinor += billableMinor
		totalAmount = totalAmount.Add(decimal.NewFromFloat(line.Quantity).Mul(decimal.NewFromFloat(line.Price)))

		doc := model.OutboundOrderMaterial{
			Id:                  primitive.NewObjectID(),
			OrderCode:           order.Code,
			MaterialId:          mid,
			Index:               idx + 1,
			Name:                m.Name,
			Model:               m.Model,
			Specification:       m.Specification,
			Price:               line.Price,
			TaxMode:             lineTaxMode,
			BillableAmountMinor: billableMinor,
			Quantity:            line.Quantity,
			Unit:                m.Unit,
			Inventorys:          []model.OutboundMaterialInventory{},
		}
		newMaterialDocs = append(newMaterialDocs, doc)
		newMaterialIfaces = append(newMaterialIfaces, doc)
	}

	priceStatus := financeCode.OutboundPriceStatusFullyPriced
	switch {
	case unpricedCount == len(newMaterialDocs):
		priceStatus = financeCode.OutboundPriceStatusUnpriced
	case unpricedCount > 0:
		priceStatus = financeCode.OutboundPriceStatusPartialPriced
	}

	revisionNo := order.RevisionNo + 1
	now := time.Now().Unix()
	uid, uname := ctxActor(l.ctx)

	entitySnap, entityStatus, entityMsg := svc.ResolveDocumentOperatingEntity(
		l.ctx,
		l.svcCtx,
		req.OperatingEntityId,
		newCustomer.OperatingEntityId,
		order.OperatingEntityId,
		order.OperatingEntityName,
		order.OperatingEntityShortName,
		customerChanged,
	)
	if entityStatus != http.StatusOK {
		return &types.BaseResponse{Code: entityStatus, Msg: entityMsg}, nil
	}

	// 记录 before 快照
	beforeSnapshot := bson.M{
		"customer_id":           order.CustomerId,
		"customer_name":         order.CustomerName,
		"operating_entity_id":   order.OperatingEntityId,
		"operating_entity_name": order.OperatingEntityName,
		"type":                  order.Type,
		"tax_mode":              financeCode.EffectiveTaxMode(order.TaxMode),
		"total_amount":          order.TotalAmount,
		"taxable_amount_minor":  order.TaxableAmountMinor,
		"remark":                order.Remark,
		"materials":             oldMaterials,
	}

	// 替换明细（保留原 order_code）
	if _, err = l.svcCtx.OutboundMaterialModel.DeleteMany(l.ctx, bson.M{"order_code": order.Code}); err != nil {
		return nil, fmt.Errorf("清理原出库明细: %w", err)
	}
	if _, err = l.svcCtx.OutboundMaterialModel.InsertMany(l.ctx, newMaterialIfaces); err != nil {
		return nil, fmt.Errorf("写入修正后出库明细: %w", err)
	}

	// 同步应收流水
	shouldCreateAR := financeCode.ShouldCreateReceivable(nextTypeCode)
	nextARStatus := financeCode.OutboundARStatusNotApplicable
	if shouldCreateAR {
		nextARStatus = financeCode.OutboundARStatusPending
	}
	if order.Status == "已签收" {
		if customerChanged || !shouldCreateAR {
			// 移除原客户下属于该单的 outbound_ar / ar_adjustment 流水并重建原客户余额
			oldTxIDs, e := l.findOrderGeneratedTxIDs(order)
			if e != nil {
				return nil, e
			}
			if len(oldTxIDs) > 0 {
				if _, e = l.svcCtx.CustomerTransactionModel.DeleteMany(l.ctx, bson.M{"_id": bson.M{"$in": oldTxIDs}}); e != nil {
					return nil, fmt.Errorf("删除原客户出库应收流水: %w", e)
				}
				if oldCusOID, oidErr := primitive.ObjectIDFromHex(order.CustomerId); oidErr == nil && !oldCusOID.IsZero() {
					if e = customerfinance.RebuildCustomerBalance(l.ctx, l.svcCtx, oldCusOID); e != nil {
						return nil, fmt.Errorf("重建原客户应收余额: %w", e)
					}
				}
			}
			if shouldCreateAR && priceStatus == financeCode.OutboundPriceStatusFullyPriced && totalAmount.IsPositive() {
				if _, e = customerfinance.PostTransaction(l.ctx, l.svcCtx, customerfinance.PostTransactionRequest{
					TransactionType: financeCode.TransactionTypeOutboundAR,
					Status:          financeCode.TransactionStatusConfirmed,
					Code:            financeCode.NextCustomerTransactionCode(),
					OrderCode:       order.Code,
					SourceType:      financeCode.SourceTypeOutboundOrder,
					SourceId:        order.Id.Hex(),
					SourceCode:      order.Code,
					IdempotencyKey:  financeCode.IdempotencyKey(financeCode.TransactionTypeOutboundAR, order.Id.Hex(), fmt.Sprintf("rev%d", revisionNo)),
					CustomerId:      newCustomer.Id.Hex(),
					CustomerName:    newCustomer.Name,
					Amount:          totalAmount.InexactFloat64(),
					Annex:           order.Annex,
					Remark:          fmt.Sprintf("出库单[%s]修正(%s)", order.Code, reason),
					Time:            bizDate,
					Creator:         uid,
					CreatorName:     uname,
					CreatedAt:       now,
				}); e != nil {
					if msg, ok := customerfinance.IsBusinessError(e); ok {
						return &types.BaseResponse{Code: http.StatusBadRequest, Msg: msg}, nil
					}
					return nil, fmt.Errorf("生成新客户应收流水: %w", e)
				}
				nextARStatus = financeCode.OutboundARStatusPosted
			}
		} else {
			// 同客户：复用核价差额调整逻辑，保留完整审计链
			reviseHelper := NewReviseLogic(l.ctx, l.svcCtx)
			postedAmount, originalTxID, hasAdjustment, e := reviseHelper.orderPostedAmount(l.ctx, order)
			if e != nil {
				if msg, ok := customerfinance.IsBusinessError(e); ok {
					return &types.BaseResponse{Code: http.StatusBadRequest, Msg: msg}, nil
				}
				return nil, fmt.Errorf("查询出库单已入账应收: %w", e)
			}
			if priceStatus != financeCode.OutboundPriceStatusFullyPriced {
				if !postedAmount.IsZero() {
					return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "已入账出库单不能修正为未定价或部分定价"}, nil
				}
			} else {
				insertedAdj := false
				delta := totalAmount.Sub(postedAmount)
				if !delta.IsZero() {
					txType := financeCode.TransactionTypeARAdjustment
					dir := financeCode.TransactionDirectionIncrease
					remark := fmt.Sprintf("出库单[%s]修正调整(%s)", order.Code, reason)
					idemKey := financeCode.IdempotencyKey(financeCode.TransactionTypeARAdjustment, order.Id.Hex(), fmt.Sprintf("%d", revisionNo))
					if delta.IsNegative() {
						dir = financeCode.TransactionDirectionDecrease
					}
					if originalTxID == "" && delta.IsPositive() {
						txType = financeCode.TransactionTypeOutboundAR
						dir = financeCode.TransactionDirectionIncrease
						remark = fmt.Sprintf("出库单[%s]修正补齐价格生成应收", order.Code)
						idemKey = financeCode.IdempotencyKey(financeCode.TransactionTypeOutboundAR, order.Id.Hex())
					}
					if txType == financeCode.TransactionTypeARAdjustment {
						insertedAdj = true
					}
					if _, e = customerfinance.PostTransaction(l.ctx, l.svcCtx, customerfinance.PostTransactionRequest{
						TransactionType:       txType,
						Direction:             dir,
						Status:                financeCode.TransactionStatusConfirmed,
						Code:                  financeCode.NextCustomerTransactionCode(),
						OrderCode:             order.Code,
						SourceType:            financeCode.SourceTypeOutboundOrder,
						SourceId:              order.Id.Hex(),
						SourceCode:            order.Code,
						IdempotencyKey:        idemKey,
						OriginalTransactionId: originalTxID,
						CustomerId:            order.CustomerId,
						CustomerName:          order.CustomerName,
						Amount:                delta.Abs().InexactFloat64(),
						Annex:                 order.Annex,
						Remark:                remark,
						Time:                  now,
						Creator:               uid,
						CreatorName:           uname,
						CreatedAt:             now,
					}); e != nil {
						if msg, ok := customerfinance.IsBusinessError(e); ok {
							return &types.BaseResponse{Code: http.StatusBadRequest, Msg: msg}, nil
						}
						return nil, fmt.Errorf("写入修正应收调整流水: %w", e)
					}
				}
				nextARStatus = financeCode.OutboundARStatusPosted
				if hasAdjustment || insertedAdj {
					nextARStatus = financeCode.OutboundARStatusAdjusted
				}
			}
		}
	}

	nextRemark := order.Remark
	if req.Remark != "" {
		nextRemark = strings.TrimSpace(req.Remark)
	}
	update := bson.M{
		"$set": bson.M{
			"customer_id":                 newCustomer.Id.Hex(),
			"customer_name":               newCustomer.Name,
			"operating_entity_id":         entitySnap.Id,
			"operating_entity_name":       entitySnap.Name,
			"operating_entity_short_name": entitySnap.ShortName,
			"type":                        nextType,
			"type_code":            nextTypeCode,
			"tax_mode":             headerTaxMode,
			"total_amount":         totalAmount.InexactFloat64(),
			"taxable_amount_minor": taxableMinor,
			"unpriced_line_count":  unpricedCount,
			"price_status":         priceStatus,
			"ar_status":            nextARStatus,
			"remark":               nextRemark,
			"revision_no":          revisionNo,
			"updated_at":           now,
		},
	}
	res, err := l.svcCtx.OutboundOrderModel.UpdateOne(l.ctx, outboundStateFilter(order), update)
	if err != nil {
		return nil, fmt.Errorf("更新出库单[%s]: %w", order.Code, err)
	}
	if res.MatchedCount != 1 {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "出库单已被其他操作修改，请刷新后重试"}, nil
	}

	// 修复首次交付记录
	if err = materialdelivery.RebuildAfterOutboundRemoval(l.ctx, l.svcCtx, order, oldMaterials); err != nil {
		return nil, fmt.Errorf("重建原首次交付记录: %w", err)
	}
	updatedOrder := order
	updatedOrder.CustomerId = newCustomer.Id.Hex()
	updatedOrder.CustomerName = newCustomer.Name
	updatedOrder.Type = nextType
	updatedOrder.TypeCode = nextTypeCode
	updatedOrder.RevisionNo = revisionNo
	if err = materialdelivery.SyncCustomerMaterialDeliveries(l.ctx, l.svcCtx, updatedOrder, newMaterialDocs); err != nil {
		return nil, fmt.Errorf("同步修正后首次交付记录: %w", err)
	}

	// 审计日志
	if err = customerfinance.WriteRevisionLog(l.ctx, l.svcCtx, model.OrderRevisionLog{
		DocType:      financeCode.RevisionDocOutbound,
		DocId:        order.Id.Hex(),
		DocCode:      order.Code,
		Action:       financeCode.RevisionActionCorrect,
		RevisionNo:   revisionNo,
		Reason:       reason,
		Before:       beforeSnapshot,
		After:        bson.M{"customer_id": newCustomer.Id.Hex(), "customer_name": newCustomer.Name, "operating_entity_id": entitySnap.Id, "operating_entity_name": entitySnap.Name, "type": nextType, "tax_mode": headerTaxMode, "total_amount": totalAmount.InexactFloat64(), "taxable_amount_minor": taxableMinor, "remark": nextRemark, "materials": newMaterialDocs},
		Operator:     uid,
		OperatorName: uname,
		CreatedAt:    now,
	}); err != nil {
		return nil, fmt.Errorf("写入修正审计日志: %w", err)
	}

	return &types.BaseResponse{Code: http.StatusOK, Msg: "出库单修正成功"}, nil
}

func (l *CorrectLogic) findOrderGeneratedTxIDs(order model.OutboundOrder) ([]primitive.ObjectID, error) {
	cur, err := l.svcCtx.CustomerTransactionModel.Find(l.ctx, bson.M{
		"$or": bson.A{
			bson.M{"source_id": order.Id.Hex()},
			bson.M{"order_code": order.Code},
			bson.M{"source_code": order.Code},
		},
	})
	if err != nil {
		return nil, fmt.Errorf("查询原出库单流水: %w", err)
	}
	defer cur.Close(l.ctx)
	var txs []model.CustomerTransaction
	if err = cur.All(l.ctx, &txs); err != nil {
		return nil, err
	}
	selected, err := selectRemovalTransactions(order, txs, true)
	if err != nil {
		return nil, err
	}
	ids := make([]primitive.ObjectID, 0, len(selected))
	for _, tx := range selected {
		ids = append(ids, tx.Id)
	}
	return ids, nil
}
