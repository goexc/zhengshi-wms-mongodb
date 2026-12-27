package outbound

import (
	customerfinance "api/internal/logic/customer/finance"
	materialdelivery "api/internal/logic/material/delivery"
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/attachmentx"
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

type FinanceApproveLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewFinanceApproveLogic(ctx context.Context, svcCtx *svc.ServiceContext) *FinanceApproveLogic {
	return &FinanceApproveLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

// FinanceApprove 财务核价审核入账：针对已签收单据核对回单与实交明细、补齐/确认单价与计税方式，
// 允许首次交付新物料暂填 0 先审核通过（应收挂 pending），全部定价时原子生成或调整应收流水。
func (l *FinanceApproveLogic) FinanceApprove(req *types.OutboundFinanceApproveRequest) (*types.BaseResponse, error) {
	return runOutboundMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewFinanceApproveLogic(ctx, l.svcCtx).financeApprove(req)
	})
}

func (l *FinanceApproveLogic) financeApprove(req *types.OutboundFinanceApproveRequest) (*types.BaseResponse, error) {
	now := time.Now().Unix()
	uid, uname := ctxActor(l.ctx)
	if uid == "" {
		return &types.BaseResponse{Code: http.StatusUnauthorized, Msg: "请登录"}, nil
	}

	orderCode := strings.TrimSpace(req.Code)
	if orderCode == "" {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "出库单号不能为空"}, nil
	}
	if len(req.Materials) == 0 {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "物料明细不能为空"}, nil
	}
	if req.CarrierCost < 0 || math.IsNaN(req.CarrierCost) || math.IsInf(req.CarrierCost, 0) {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "运费不能小于0"}, nil
	}
	if req.OtherCost < 0 || math.IsNaN(req.OtherCost) || math.IsInf(req.OtherCost, 0) {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "其他费用不能小于0"}, nil
	}
	if req.ReceiptTime > now {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "签收时间不能超过当前时间"}, nil
	}

	validAnnex := make([]string, 0, len(req.Annex))
	if len(req.Annex) > 0 {
		cleaned, annexErr := attachmentx.ValidateReferences(req.Annex)
		if annexErr != nil {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: annexErr.Error()}, nil
		}
		validAnnex = cleaned
	}

	var order model.OutboundOrder
	if err := l.svcCtx.OutboundOrderModel.FindOne(l.ctx, bson.M{"code": orderCode}).Decode(&order); err != nil {
		if err == mongo.ErrNoDocuments {
			return &types.BaseResponse{Code: http.StatusNotFound, Msg: "出库单不存在"}, nil
		}
		return nil, fmt.Errorf("查询出库单[%s]: %w", orderCode, err)
	}
	if order.Status != financeCode.OutboundStatusSigned {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "仅已签收单据可执行财务核价入账，请先完成签收"}, nil
	}
	if req.RevisionNo > 0 && req.RevisionNo != order.RevisionNo {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "出库单已被他人修改，请刷新后重试"}, nil
	}

	receiptTime := order.ReceiptTime
	if req.ReceiptTime > 0 {
		receiptTime = req.ReceiptTime
	}
	if receiptTime <= 0 {
		receiptTime = now
	}
	bizDate := receiptTime
	if lockReason, lockErr := customerfinance.CheckDocumentLock(l.ctx, l.svcCtx, customerfinance.DocumentLockCheck{
		DocType:   financeCode.RevisionDocOutbound,
		DocCode:   order.Code,
		PartnerId: order.CustomerId,
		PartnerIs: "customer",
		BizDate:   bizDate,
		LockFlags: order.LockFlags,
	}); lockErr != nil {
		return nil, fmt.Errorf("校验出库单锁状态: %w", lockErr)
	} else if lockReason != "" {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: lockReason}, nil
	}

	// 读取原明细
	oldCur, err := l.svcCtx.OutboundMaterialModel.Find(l.ctx, bson.M{"order_code": order.Code})
	if err != nil {
		return nil, fmt.Errorf("查询原出库明细: %w", err)
	}
	defer oldCur.Close(l.ctx)
	var oldMaterials []model.OutboundOrderMaterial
	if err = oldCur.All(l.ctx, &oldMaterials); err != nil {
		return nil, fmt.Errorf("解析原出库明细: %w", err)
	}

	// 校验新明细
	seenMat := make(map[string]struct{}, len(req.Materials))
	matOIDs := make([]primitive.ObjectID, 0, len(req.Materials))
	for _, line := range req.Materials {
		mid := strings.TrimSpace(line.MaterialId)
		oid, oidErr := primitive.ObjectIDFromHex(mid)
		if oidErr != nil || oid.IsZero() {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "物料ID格式错误"}, nil
		}
		if _, dup := seenMat[mid]; dup {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "同一出库单不允许重复添加相同物料"}, nil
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
		matOIDs = append(matOIDs, oid)
	}

	matCur, err := l.svcCtx.MaterialModel.Find(l.ctx, bson.M{"_id": bson.M{"$in": matOIDs}})
	if err != nil {
		return nil, fmt.Errorf("查询物料: %w", err)
	}
	defer matCur.Close(l.ctx)
	var matList []model.Material
	if err = matCur.All(l.ctx, &matList); err != nil {
		return nil, fmt.Errorf("解析物料: %w", err)
	}
	matMap := make(map[string]model.Material, len(matList))
	for _, m := range matList {
		matMap[m.Id.Hex()] = m
	}
	if len(matMap) != len(req.Materials) {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "部分物料不存在"}, nil
	}

	nextType := strings.TrimSpace(req.Type)
	if nextType == "" {
		nextType = order.Type
	}
	if _, ok := fastOutboundCustomerTypes[nextType]; !ok {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "不支持的出库类型"}, nil
	}
	nextTypeCode := financeCode.OutboundTypeCodeFromLabel(nextType)

	partnerDefaultEntityID := ""
	partnerDefaultTaxMode := ""
	if strings.TrimSpace(order.CustomerId) != "" {
		if cusOID, oidErr := primitive.ObjectIDFromHex(strings.TrimSpace(order.CustomerId)); oidErr == nil {
			var cus struct {
				OperatingEntityId string `bson:"operating_entity_id"`
				DefaultTaxMode    string `bson:"default_tax_mode"`
			}
			if findErr := l.svcCtx.CustomerModel.FindOne(l.ctx, bson.M{"_id": cusOID}).Decode(&cus); findErr == nil {
				partnerDefaultEntityID = cus.OperatingEntityId
				partnerDefaultTaxMode = cus.DefaultTaxMode
			}
		}
	}

	headerTaxMode, taxErrMsg := financeCode.ResolvePricedDocumentTaxMode(
		req.TaxMode,
		partnerDefaultTaxMode,
		financeCode.ShouldCreateReceivable(nextTypeCode),
	)
	if taxErrMsg != "" {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: taxErrMsg}, nil
	}

	entitySnap, entityStatus, entityMsg := svc.ResolveDocumentOperatingEntity(
		l.ctx,
		l.svcCtx,
		req.OperatingEntityId,
		partnerDefaultEntityID,
		order.OperatingEntityId,
		order.OperatingEntityName,
		order.OperatingEntityShortName,
		false,
	)
	if entityStatus != http.StatusOK {
		return &types.BaseResponse{Code: entityStatus, Msg: entityMsg}, nil
	}

	oldInvByMat := make(map[string][]model.OutboundMaterialInventory, len(oldMaterials))
	hasLegacyInv := order.InventoryDeducted
	for _, m := range oldMaterials {
		if len(m.Inventorys) > 0 {
			hasLegacyInv = true
			oldInvByMat[m.MaterialId] = m.Inventorys
		}
	}

	newMaterialDocs := make([]model.OutboundOrderMaterial, 0, len(req.Materials))
	newMaterialIfaces := make([]interface{}, 0, len(req.Materials))
	totalAmount := decimal.NewFromFloat(req.CarrierCost).Add(decimal.NewFromFloat(req.OtherCost))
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

		invs := []model.OutboundMaterialInventory{}
		if prevInvs, ok := oldInvByMat[mid]; ok {
			invs = prevInvs
		}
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
			Inventorys:          invs,
		}
		newMaterialDocs = append(newMaterialDocs, doc)
		newMaterialIfaces = append(newMaterialIfaces, doc)
	}

	// 历史扣库存老单仅允许核价，不允许改物料或数量
	if hasLegacyInv && hasDispatchDiff(buildDispatchSnapshots(oldMaterials), newMaterialDocs) {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "历史扣库存单据核价时不允许修改物料或数量"}, nil
	}

	priceStatus := financeCode.OutboundPriceStatusFullyPriced
	switch {
	case unpricedCount == len(newMaterialDocs):
		priceStatus = financeCode.OutboundPriceStatusUnpriced
	case unpricedCount > 0:
		priceStatus = financeCode.OutboundPriceStatusPartialPriced
	}

	// 替换出库明细 & 写回历史成交价
	if _, err = l.svcCtx.OutboundMaterialModel.DeleteMany(l.ctx, bson.M{"order_code": order.Code}); err != nil {
		return nil, fmt.Errorf("清理原出库明细: %w", err)
	}
	if _, err = l.svcCtx.OutboundMaterialModel.InsertMany(l.ctx, newMaterialIfaces); err != nil {
		return nil, fmt.Errorf("写入核价后出库明细: %w", err)
	}
	if err = upsertOutboundMaterialPrices(l.ctx, l.svcCtx, order.CustomerId, order.CustomerName, newMaterialDocs); err != nil {
		return nil, fmt.Errorf("更新客户历史物料单价: %w", err)
	}

	// 同步应收流水
	shouldCreateAR := financeCode.ShouldCreateReceivable(nextTypeCode)
	nextARStatus := financeCode.OutboundARStatusNotApplicable
	revisionNo := order.RevisionNo + 1
	mergedAnnex := mergeNonEmptyAnnex(order.Annex, validAnnex)

	reviseHelper := NewReviseLogic(l.ctx, l.svcCtx)
	postedAmount, originalTransactionId, hasAdjustment, err := reviseHelper.orderPostedAmount(l.ctx, order)
	if err != nil {
		if msg, isBusiness := customerfinance.IsBusinessError(err); isBusiness {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: msg}, nil
		}
		return nil, fmt.Errorf("查询出库单已记应收流水: %w", err)
	}

	if shouldCreateAR {
		nextARStatus = financeCode.OutboundARStatusPending
		if priceStatus != financeCode.OutboundPriceStatusFullyPriced {
			if !postedAmount.IsZero() {
				return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "已入账出库单不能改为未定价或部分定价"}, nil
			}
			// 允许首次交付新物料暂填 0 先审核通过，应收保持 pending 待报价后补齐
		} else {
			insertedAdjustment := false
			amountDelta := totalAmount.Sub(postedAmount)
			if !amountDelta.IsZero() {
				txType := financeCode.TransactionTypeARAdjustment
				direction := financeCode.TransactionDirectionIncrease
				txRemark := fmt.Sprintf("出库单[%s]财务核价调整", order.Code)
				idemKey := financeCode.IdempotencyKey(financeCode.TransactionTypeARAdjustment, order.Id.Hex(), fmt.Sprintf("%d", revisionNo))
				if amountDelta.IsNegative() {
					direction = financeCode.TransactionDirectionDecrease
				}
				if originalTransactionId == "" && amountDelta.IsPositive() {
					txType = financeCode.TransactionTypeOutboundAR
					direction = financeCode.TransactionDirectionIncrease
					txRemark = "财务核价审核入账"
					idemKey = financeCode.IdempotencyKey(financeCode.TransactionTypeOutboundAR, order.Id.Hex())
				}
				if txType == financeCode.TransactionTypeARAdjustment {
					insertedAdjustment = true
				}
				if _, err = customerfinance.PostTransaction(l.ctx, l.svcCtx, customerfinance.PostTransactionRequest{
					TransactionType:       txType,
					Direction:             direction,
					Status:                financeCode.TransactionStatusConfirmed,
					Code:                  financeCode.NextCustomerTransactionCode(),
					OrderCode:             order.Code,
					SourceType:            financeCode.SourceTypeOutboundOrder,
					SourceId:              order.Id.Hex(),
					SourceCode:            order.Code,
					IdempotencyKey:        idemKey,
					OriginalTransactionId: originalTransactionId,
					CustomerId:            order.CustomerId,
					CustomerName:          order.CustomerName,
					Amount:                amountDelta.Abs().InexactFloat64(),
					Annex:                 mergedAnnex,
					Remark:                txRemark,
					Time:                  receiptTime,
					Creator:               uid,
					CreatorName:           uname,
					CreatedAt:             now,
				}); err != nil {
					if msg, isBusiness := customerfinance.IsBusinessError(err); isBusiness {
						return &types.BaseResponse{Code: http.StatusBadRequest, Msg: msg}, nil
					}
					return nil, fmt.Errorf("写入核价应收流水: %w", err)
				}
			}
			nextARStatus = financeCode.OutboundARStatusPosted
			if hasAdjustment || insertedAdjustment {
				nextARStatus = financeCode.OutboundARStatusAdjusted
			}
		}
	} else if !postedAmount.IsZero() {
		// 若由应计类型改为赠品出库，冲回原应收
		if _, err = customerfinance.PostTransaction(l.ctx, l.svcCtx, customerfinance.PostTransactionRequest{
			TransactionType:       financeCode.TransactionTypeARAdjustment,
			Direction:             financeCode.TransactionDirectionDecrease,
			Status:                financeCode.TransactionStatusConfirmed,
			Code:                  financeCode.NextCustomerTransactionCode(),
			OrderCode:             order.Code,
			SourceType:            financeCode.SourceTypeOutboundOrder,
			SourceId:              order.Id.Hex(),
			SourceCode:            order.Code,
			IdempotencyKey:        financeCode.IdempotencyKey(financeCode.TransactionTypeARAdjustment, order.Id.Hex(), fmt.Sprintf("%d", revisionNo)),
			OriginalTransactionId: originalTransactionId,
			CustomerId:            order.CustomerId,
			CustomerName:          order.CustomerName,
			Amount:                postedAmount.Abs().InexactFloat64(),
			Annex:                 mergedAnnex,
			Remark:                fmt.Sprintf("出库单[%s]转为%s冲减应收", order.Code, nextType),
			Time:                  receiptTime,
			Creator:               uid,
			CreatorName:           uname,
			CreatedAt:             now,
		}); err != nil {
			if msg, isBusiness := customerfinance.IsBusinessError(err); isBusiness {
				return &types.BaseResponse{Code: http.StatusBadRequest, Msg: msg}, nil
			}
			return nil, fmt.Errorf("冲减原应收流水: %w", err)
		}
	}

	nextRemark := order.Remark
	if strings.TrimSpace(req.Remark) != "" {
		nextRemark = strings.TrimSpace(req.Remark)
	}
	deliveryChanged := order.DeliveryChanged
	if len(order.DispatchMaterials) > 0 {
		deliveryChanged = hasDispatchDiff(order.DispatchMaterials, newMaterialDocs)
	}

	updateRes, err := l.svcCtx.OutboundOrderModel.UpdateOne(l.ctx, outboundStateFilter(order), bson.M{
		"$set": bson.M{
			"type":                        nextType,
			"type_code":                   nextTypeCode,
			"tax_mode":                    headerTaxMode,
			"operating_entity_id":         entitySnap.Id,
			"operating_entity_name":       entitySnap.Name,
			"operating_entity_short_name": entitySnap.ShortName,
			"receipt_time":                receiptTime,
			"carrier_cost":         req.CarrierCost,
			"other_cost":           req.OtherCost,
			"total_amount":         totalAmount.InexactFloat64(),
			"taxable_amount_minor": taxableMinor,
			"unpriced_line_count":  unpricedCount,
			"price_status":         priceStatus,
			"ar_status":            nextARStatus,
			"finance_status":       financeCode.OutboundFinanceStatusApproved,
			"approved_at":          now,
			"approved_by":          uname,
			"delivery_changed":     deliveryChanged,
			"reject_reason":        "",
			"annex":                mergedAnnex,
			"remark":               nextRemark,
			"revision_no":          revisionNo,
			"updated_at":           now,
		},
	})
	if err != nil {
		return nil, fmt.Errorf("更新出库单核价审核状态: %w", err)
	}
	if updateRes.MatchedCount != 1 {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "出库单已被他人修改，请刷新后重试"}, nil
	}

	// 定向重建受影响物料的首次交付投影（精确计算 delivery_count 与 first_delivery_price，不重复递增）
	updatedOrder := order
	updatedOrder.Type = nextType
	updatedOrder.TypeCode = nextTypeCode
	updatedOrder.ReceiptTime = receiptTime
	updatedOrder.RevisionNo = revisionNo
	affectedMaterials := make([]model.OutboundOrderMaterial, 0, len(oldMaterials)+len(newMaterialDocs))
	affectedMaterials = append(affectedMaterials, oldMaterials...)
	affectedMaterials = append(affectedMaterials, newMaterialDocs...)
	if err = materialdelivery.RebuildAfterOutboundRemoval(l.ctx, l.svcCtx, updatedOrder, affectedMaterials); err != nil {
		return nil, fmt.Errorf("同步核价后首次交付记录: %w", err)
	}

	if err = customerfinance.WriteRevisionLog(l.ctx, l.svcCtx, model.OrderRevisionLog{
		DocType:      financeCode.RevisionDocOutbound,
		DocId:        order.Id.Hex(),
		DocCode:      order.Code,
		Action:       financeCode.RevisionActionFinanceApprove,
		RevisionNo:   revisionNo,
		Reason:       "财务核价入账",
		Before:       bson.M{"total_amount": order.TotalAmount, "price_status": order.PriceStatus, "ar_status": order.ArStatus, "finance_status": order.FinanceStatus, "operating_entity_id": order.OperatingEntityId, "operating_entity_name": order.OperatingEntityName, "materials": oldMaterials},
		After:        bson.M{"total_amount": totalAmount.InexactFloat64(), "price_status": priceStatus, "ar_status": nextARStatus, "finance_status": financeCode.OutboundFinanceStatusApproved, "operating_entity_id": entitySnap.Id, "operating_entity_name": entitySnap.Name, "taxable_amount_minor": taxableMinor, "materials": newMaterialDocs},
		Operator:     uid,
		OperatorName: uname,
		CreatedAt:    now,
	}); err != nil {
		return nil, fmt.Errorf("写入核价审核审计日志: %w", err)
	}

	msg := "核价审核通过并已记应收"
	if shouldCreateAR && priceStatus != financeCode.OutboundPriceStatusFullyPriced {
		msg = "审核通过（含未定价新物料，应收暂挂待补价）"
	} else if !shouldCreateAR {
		msg = "审核通过（赠品出库不计应收）"
	}
	return &types.BaseResponse{Code: http.StatusOK, Msg: msg}, nil
}
