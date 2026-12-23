package receipt

import (
	customerfinance "api/internal/logic/customer/finance"
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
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
)

type ReceiveLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewReceiveLogic(ctx context.Context, svcCtx *svc.ServiceContext) *ReceiveLogic {
	return &ReceiveLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

// 可用的承运商状态（同时兼容历史数据中的"活动"值）
var carrierStatus = map[string]string{"活跃": "", "审核通过": "", "活动": ""}

// 允许执行批次收货的入库单状态白名单
var receivableReceiptStatuses = map[string]struct{}{
	"审核通过": {},
	"未发货":  {},
	"部分入库": {},
}

func (l *ReceiveLogic) Receive(req *types.InboundReceiptReceiveRequest) (*types.BaseResponse, error) {
	return runInboundMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewReceiveLogic(ctx, l.svcCtx).receive(req)
	})
}

func (l *ReceiveLogic) receive(req *types.InboundReceiptReceiveRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	receiptIDHex := strings.TrimSpace(req.Id)
	receiveCode := strings.TrimSpace(req.Code)
	if receiveCode == "" {
		resp.Code = http.StatusBadRequest
		resp.Msg = "批次入库编号不能为空"
		return resp, nil
	}
	receiptId, parseErr := primitive.ObjectIDFromHex(receiptIDHex)
	if parseErr != nil {
		resp.Code = http.StatusBadRequest
		resp.Msg = "入库单参数错误"
		return resp, nil
	}

	var totalReqQty decimal.Decimal
	unshippedCount := 0
	for _, one := range req.Materials {
		if one.ActualQuantity < 0 {
			resp.Code = http.StatusBadRequest
			resp.Msg = "入库数量不能为负数"
			return resp, nil
		}
		totalReqQty = totalReqQty.Add(decimal.NewFromFloat(one.ActualQuantity))
		if strings.TrimSpace(one.Status) == "未发货" {
			unshippedCount++
		}
	}
	if totalReqQty.LessThanOrEqual(decimal.Zero) {
		resp.Code = http.StatusBadRequest
		resp.Msg = "没有入库物料"
		return resp, nil
	}
	if unshippedCount == len(req.Materials) {
		resp.Code = http.StatusBadRequest
		resp.Msg = "入库状态不能全部为未发货"
		return resp, nil
	}

	// 1. 事务内校验幂等键是否已处理（先查后写，避免事务内唯一键冲突中止会话）
	idempotencyKey := financeCode.IdempotencyKey(financeCode.SourceTypeInboundReturn, receiptIDHex, receiveCode)
	existingReceiveErr := l.svcCtx.InboundReceiptReceiveModel.FindOne(l.ctx, bson.M{"idempotency_key": idempotencyKey}).Err()
	switch existingReceiveErr {
	case nil:
		resp.Code = http.StatusBadRequest
		resp.Msg = "批次入库编号已处理，请勿重复提交"
		return resp, nil
	case mongo.ErrNoDocuments:
	default:
		l.Errorf("查询批次入库幂等键失败: %v", existingReceiveErr)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	// 2. 事务内读取最新入库单快照
	var receipt model.InboundReceipt
	singleRes := l.svcCtx.InboundReceiptModel.FindOne(l.ctx, bson.M{"_id": receiptId})
	switch singleRes.Err() {
	case nil:
		if err = singleRes.Decode(&receipt); err != nil {
			l.Errorf("解析入库单[%s]: %v", receiptIDHex, err)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
	case mongo.ErrNoDocuments:
		resp.Code = http.StatusBadRequest
		resp.Msg = "入库单不存在"
		return resp, nil
	default:
		l.Errorf("查询入库单[%s]: %v", receiptIDHex, singleRes.Err())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	// 白名单校验允许收货的单据状态（拦截待审核、审核不通过、入库完成、作废、空状态等）
	if _, ok := receivableReceiptStatuses[receipt.Status]; !ok {
		switch receipt.Status {
		case "待审核", "审核不通过":
			resp.Msg = "请审核通过再操作"
		case "入库完成":
			resp.Msg = "入库单已完成，不能操作发货/入库"
		case "作废":
			resp.Msg = "入库单已作废，不能操作发货/入库"
		default:
			resp.Msg = fmt.Sprintf("当前入库单状态[%s]不允许执行入库", receipt.Status)
		}
		resp.Code = http.StatusBadRequest
		return resp, nil
	}

	// 3. 校验承运商
	var carrier model.Carrier
	carrierIDHex := strings.TrimSpace(req.CarrierId)
	if carrierIDHex != "" {
		carrierId, e := primitive.ObjectIDFromHex(carrierIDHex)
		if e != nil {
			resp.Code = http.StatusBadRequest
			resp.Msg = "承运商参数错误"
			return resp, nil
		}
		singleRes = l.svcCtx.CarrierModel.FindOne(l.ctx, bson.M{"_id": carrierId, "status": bson.M{"$ne": "删除"}})
		switch singleRes.Err() {
		case nil:
			if err = singleRes.Decode(&carrier); err != nil {
				l.Errorf("解析承运商[%s]: %v", carrierIDHex, err)
				resp.Code = http.StatusInternalServerError
				resp.Msg = "服务器内部错误"
				return resp, nil
			}
			if _, ok := carrierStatus[carrier.Status]; !ok {
				resp.Code = http.StatusBadRequest
				resp.Msg = fmt.Sprintf("[%s]的承运商不可用", carrier.Status)
				return resp, nil
			}
		case mongo.ErrNoDocuments:
			resp.Code = http.StatusBadRequest
			resp.Msg = "承运商不存在"
			return resp, nil
		default:
			l.Errorf("查询承运商[%s]: %v", carrierIDHex, singleRes.Err())
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
	}

	// 4. 核对物料清单一致性
	if len(receipt.Materials) != len(req.Materials) {
		resp.Code = http.StatusBadRequest
		resp.Msg = "物料数量不一致"
		return resp, nil
	}
	materialsMap := make(map[string]types.InboundReceived, len(req.Materials))
	for _, item := range req.Materials {
		matID := strings.TrimSpace(item.Id)
		if _, dup := materialsMap[matID]; dup {
			resp.Code = http.StatusBadRequest
			resp.Msg = "存在重复的物料明细"
			return resp, nil
		}
		materialsMap[matID] = item
	}

	// 5. 单次遍历统一校验物料状态、收集待校验仓位，确保入库明细、库存与应收计费严格一致
	warehousing := make(map[string][]string)
	type pendingReceiveItem struct {
		materialIndex int
		reqItem       types.InboundReceived
		lockedPrice   float64
	}
	pendingItems := make([]pendingReceiveItem, 0, len(receipt.Materials))
	statuses := make(map[string]int, len(receipt.Materials))
	batchAmount := decimal.Zero

	for idx, one := range receipt.Materials {
		reqItem, ok := materialsMap[one.Id]
		if !ok {
			resp.Code = http.StatusBadRequest
			resp.Msg = fmt.Sprintf("物料[%s]未设置入库状态", one.Name)
			return resp, nil
		}
		reqStatus := strings.TrimSpace(reqItem.Status)
		qtyDec := decimal.NewFromFloat(reqItem.ActualQuantity)

		// 已完结/作废的物料不可继续实收或回退状态，不计入本批金额、明细或库存
		if one.Status == "作废" || one.Status == "入库完成" {
			if qtyDec.GreaterThan(decimal.Zero) {
				resp.Code = http.StatusBadRequest
				resp.Msg = fmt.Sprintf("物料[%s]已%s，不能继续入库", one.Name, one.Status)
				return resp, nil
			}
			statuses[one.Status]++
			continue
		}

		switch reqStatus {
		case "未发货", "在途":
			if qtyDec.GreaterThan(decimal.Zero) {
				resp.Code = http.StatusBadRequest
				resp.Msg = fmt.Sprintf("物料[%s]状态为%s时，本次入库数量必须为0", one.Name, reqStatus)
				return resp, nil
			}
			receipt.Materials[idx].Status = reqStatus
			statuses[reqStatus]++
		case "作废":
			if qtyDec.GreaterThan(decimal.Zero) {
				resp.Code = http.StatusBadRequest
				resp.Msg = fmt.Sprintf("物料[%s]作废时，本次入库数量必须为0", one.Name)
				return resp, nil
			}
			receipt.Materials[idx].Status = "作废"
			statuses["作废"]++
		case "部分入库", "入库完成":
			receipt.Materials[idx].Status = reqStatus
			statuses[reqStatus]++
			if qtyDec.GreaterThan(decimal.Zero) {
				if len(reqItem.Position) < 1 || strings.TrimSpace(reqItem.Position[0]) == "" {
					resp.Code = http.StatusBadRequest
					resp.Msg = fmt.Sprintf("物料[%s]请选择入库仓库", one.Name)
					return resp, nil
				}
				warehousing[one.Id] = reqItem.Position
				receipt.Materials[idx].ActualQuantity = decimal.NewFromFloat(one.ActualQuantity).Add(qtyDec).InexactFloat64()

				// 统一使用入库单锁定单价计算金额，防止客户端篡改单价导致账实不符
				lineAmount := qtyDec.Mul(decimal.NewFromFloat(one.Price))
				if receipt.Type == "退货入库" {
					batchAmount = batchAmount.Sub(lineAmount)
				} else {
					batchAmount = batchAmount.Add(lineAmount)
				}
				pendingItems = append(pendingItems, pendingReceiveItem{
					materialIndex: idx,
					reqItem:       reqItem,
					lockedPrice:   one.Price,
				})
			}
		default:
			resp.Code = http.StatusBadRequest
			resp.Msg = fmt.Sprintf("物料[%s]入库状态[%s]不合法", one.Name, reqStatus)
			return resp, nil
		}
	}

	if len(pendingItems) == 0 {
		resp.Code = http.StatusBadRequest
		resp.Msg = "没有可入库的物料"
		return resp, nil
	}

	// 6. 校验去重后的四级仓储位置与父子级联归属
	warehouses, warehouseZones, warehouseRacks, warehouseBins, whErr := Warehousing(l.ctx, l.svcCtx, warehousing)
	if whErr != nil {
		resp.Code = http.StatusBadRequest
		resp.Msg = whErr.Error()
		return resp, nil
	}

	// 根据累计实收数量重新核算整张入库单的实际总金额与计税开票池（不依赖旧状态清零逻辑，彻底消除多批次清零漏洞）
	receiptTotalDec := decimal.Zero
	var receiptTaxableMinor int64
	receiptUnpricedCount := 0
	for i := range receipt.Materials {
		m := &receipt.Materials[i]
		mTaxMode := code.EffectiveTaxMode(m.TaxMode)
		if m.TaxMode == "" {
			mTaxMode = code.EffectiveTaxMode(receipt.TaxMode)
			m.TaxMode = mTaxMode
		}
		if m.ActualQuantity > 0 {
			line := decimal.NewFromFloat(m.ActualQuantity).Mul(decimal.NewFromFloat(m.Price))
			billable := code.BillableLineAmountMinor(mTaxMode, m.ActualQuantity, m.Price)
			if m.Price <= 0 {
				receiptUnpricedCount++
			}
			if receipt.Type == "退货入库" {
				receiptTotalDec = receiptTotalDec.Sub(line)
				billable = -billable
			} else {
				receiptTotalDec = receiptTotalDec.Add(line)
			}
			m.BillableAmountMinor = billable
			receiptTaxableMinor += billable
		} else {
			m.BillableAmountMinor = 0
		}
	}
	receipt.TotalAmount = receiptTotalDec.InexactFloat64()
	receipt.TaxableAmountMinor = receiptTaxableMinor
	receipt.UnpricedLineCount = receiptUnpricedCount

	nowTime := time.Now()
	now := nowTime.Unix()
	uid, _ := l.ctx.Value("uid").(string)
	uname, _ := l.ctx.Value("name").(string)

	// 7. 组装批次入库明细（不再写入 inventory 库存表）
	receiveMaterials := make([]model.InboundReceiveMaterial, 0, len(pendingItems))
	var batchTaxableMinor int64
	batchUnpricedCount := 0
	for _, p := range pendingItems {
		mat := receipt.Materials[p.materialIndex]
		mTaxMode := code.EffectiveTaxMode(mat.TaxMode)
		if mat.TaxMode == "" {
			mTaxMode = code.EffectiveTaxMode(receipt.TaxMode)
		}
		billableMinor := code.BillableLineAmountMinor(mTaxMode, p.reqItem.ActualQuantity, p.lockedPrice)
		if receipt.Type == "退货入库" {
			billableMinor = -billableMinor
		}
		if p.lockedPrice <= 0 {
			batchUnpricedCount++
		}
		batchTaxableMinor += billableMinor
		im := model.InboundReceiveMaterial{
			Id:                  mat.Id,
			Index:               p.reqItem.Index,
			Price:               p.lockedPrice,
			TaxMode:             mTaxMode,
			BillableAmountMinor: billableMinor,
			Name:                mat.Name,
			Model:               mat.Model,
			Unit:                mat.Unit,
			ActualQuantity:      p.reqItem.ActualQuantity,
			Status:              strings.TrimSpace(p.reqItem.Status),
		}
		if len(p.reqItem.Position) >= 1 && strings.TrimSpace(p.reqItem.Position[0]) != "" {
			w := warehouses[strings.TrimSpace(p.reqItem.Position[0])]
			im.WarehouseId = w.Id.Hex()
			im.WarehouseName = w.Name
		}
		if len(p.reqItem.Position) >= 2 && strings.TrimSpace(p.reqItem.Position[1]) != "" {
			z := warehouseZones[strings.TrimSpace(p.reqItem.Position[1])]
			im.WarehouseZoneId = z.Id.Hex()
			im.WarehouseZoneName = z.Name
		}
		if len(p.reqItem.Position) >= 3 && strings.TrimSpace(p.reqItem.Position[2]) != "" {
			r := warehouseRacks[strings.TrimSpace(p.reqItem.Position[2])]
			im.WarehouseRackId = r.Id.Hex()
			im.WarehouseRackName = r.Name
		}
		if len(p.reqItem.Position) >= 4 && strings.TrimSpace(p.reqItem.Position[3]) != "" {
			b := warehouseBins[strings.TrimSpace(p.reqItem.Position[3])]
			im.WarehouseBinId = b.Id.Hex()
			im.WarehouseBinName = b.Name
		}
		receiveMaterials = append(receiveMaterials, im)
	}

	nextStatus := code.Material2InboundReceiptStatus(statuses)
	if nextStatus == "" {
		resp.Code = http.StatusBadRequest
		resp.Msg = "无法确定入库单状态，请检查物料状态设置"
		return resp, nil
	}

	// 8. 乐观锁更新入库单主表（拦截并发分批覆盖）
	updateFilter := inboundStateFilter(receipt.Id, receipt.Status, receipt.RevisionNo)
	update := bson.M{
		"$set": bson.M{
			"status":               nextStatus,
			"total_amount":         receipt.TotalAmount,
			"taxable_amount_minor": receipt.TaxableAmountMinor,
			"unpriced_line_count":  receipt.UnpricedLineCount,
			"materials":            receipt.Materials,
			"updated_at":           now,
		},
		"$inc": bson.M{
			"revision_no": 1,
		},
	}
	updateRes, err := l.svcCtx.InboundReceiptModel.UpdateOne(l.ctx, updateFilter, &update)
	if err != nil {
		l.Errorf("更新入库单[%s]物料状态: %v", receiptIDHex, err)
		return nil, err
	}
	if updateRes.MatchedCount != 1 {
		resp.Code = http.StatusConflict
		resp.Msg = "入库单状态已变化，请刷新后重试"
		return resp, nil
	}

	// 9. 写入批次入库记录
	inboundReceive := model.InboundReceive{
		InboundReceiptId: receiptIDHex,
		Code:             receiveCode,
		IdempotencyKey:   idempotencyKey,
		CarrierId:        carrierIDHex,
		CarrierName:      carrier.Name,
		CarrierCost:      req.CarrierCost,
		OtherCost:        req.OtherCost,
		TotalAmount:        batchAmount.InexactFloat64(),
		TaxableAmountMinor: batchTaxableMinor,
		UnpricedLineCount:  batchUnpricedCount,
		ReceivingDate:      req.ReceivingDate,
		Materials:        receiveMaterials,
		Annex:            nil,
		Remark:           req.Remark,
		CreatorId:        uid,
		CreatorName:      uname,
		CreatedAt:        now,
	}
	if _, err = l.svcCtx.InboundReceiptReceiveModel.InsertOne(l.ctx, &inboundReceive); err != nil {
		l.Errorf("批次入库写入失败: %v", err)
		if mongo.IsDuplicateKeyError(err) {
			resp.Code = http.StatusBadRequest
			resp.Msg = "批次入库编号已处理，请勿重复提交"
			return resp, nil
		}
		return nil, err
	}

	// 10. 按入库类型写入财务流水
	switch receipt.Type {
	case "采购入库", "外协入库", "生产入库":
	case "退货入库":
		returnAmount := batchAmount.Abs()
		if returnAmount.GreaterThan(decimal.Zero) && len(receiveMaterials) > 0 {
			transactionTime := req.ReceivingDate
			if transactionTime == 0 {
				transactionTime = now
			}
			if _, err = customerfinance.PostTransaction(l.ctx, l.svcCtx, customerfinance.PostTransactionRequest{
				TransactionType: financeCode.TransactionTypeReturnCredit,
				Status:          financeCode.TransactionStatusConfirmed,
				Code:            financeCode.NextCustomerTransactionCode(),
				OrderCode:       receiveCode,
				SourceType:      financeCode.SourceTypeInboundReturn,
				SourceId:        receiptIDHex,
				SourceCode:      receiveCode,
				IdempotencyKey:  financeCode.IdempotencyKey(financeCode.TransactionTypeReturnCredit, receiptIDHex, receiveCode),
				CustomerId:      receipt.CustomerId,
				CustomerName:    receipt.CustomerName,
				Amount:          returnAmount.InexactFloat64(),
				Remark:          fmt.Sprintf("退货入库单:%s", receipt.Code),
				Time:            transactionTime,
				Creator:         uid,
				CreatorName:     uname,
				CreatedAt:       now,
			}); err != nil {
				l.Errorf("添加客户[%s]退货入库[%s]流水: %v", receipt.CustomerName, receiveCode, err)
				if msg, isBusiness := customerfinance.IsBusinessError(err); isBusiness {
					resp.Code = http.StatusBadRequest
					resp.Msg = msg
					return resp, nil
				}
				return nil, err
			}
		}
	default:
		resp.Code = http.StatusBadRequest
		resp.Msg = fmt.Sprintf("入库类型[%s]异常，本批次入库未计入流水", receipt.Type)
		return resp, nil
	}

	// 已决定入库实收不再写入 inventory 库存表，避免无库存管理期产生脏数据。

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
