package receipt

import (
	customerfinance "api/internal/logic/customer/finance"
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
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

type ReviseLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewReviseLogic(ctx context.Context, svcCtx *svc.ServiceContext) *ReviseLogic {
	return &ReviseLogic{Logger: logx.WithContext(ctx), ctx: ctx, svcCtx: svcCtx}
}

// Revise 对已核验入库单（以及兼容历史部分入库/入库完成老单）补价或修改计税方式（保持原入库日期不变）。
// - 新版采购/外协单：原子补写首笔 purchase_ap 或追加 ap_adjustment 调差；
// - 新版退货单：原子补写 return_credit 或追加 ar_adjustment 调差；
// - 历史旧采购/外协单（未曾自动写入过 supplier_transaction）：仅同步更新单据与历史批次开票池，不自动补发历史全额应付以防与期初应付重复。
func (l *ReviseLogic) Revise(req *types.InboundReceiptReviseRequest) (*types.BaseResponse, error) {
	return runInboundMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewReviseLogic(ctx, l.svcCtx).revise(req)
	})
}

func (l *ReviseLogic) revise(req *types.InboundReceiptReviseRequest) (*types.BaseResponse, error) {
	id, err := primitive.ObjectIDFromHex(strings.TrimSpace(req.Id))
	if err != nil || id.IsZero() {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "入库单ID格式错误"}, nil
	}
	var receipt model.InboundReceipt
	if err = l.svcCtx.InboundReceiptModel.FindOne(l.ctx, bson.M{"_id": id}).Decode(&receipt); err != nil {
		if err == mongo.ErrNoDocuments {
			return &types.BaseResponse{Code: http.StatusNotFound, Msg: "入库单不存在"}, nil
		}
		return nil, err
	}
	if code.EffectiveInboundFinanceStatus(receipt.FinanceStatus) == code.InboundFinanceStatusPendingReview {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "待财务核价单据请使用「财务核价入账」"}, nil
	}
	if receipt.Status != code.InboundStatusReceived && receipt.Status != "部分入库" && receipt.Status != "入库完成" {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "仅支持对已入库或历史已收货单据进行调价"}, nil
	}
	if req.RevisionNo > 0 && req.RevisionNo != receipt.RevisionNo {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "入库单已被他人修改，请刷新后重试"}, nil
	}

	partnerID, partnerIs := receipt.SupplierId, "supplier"
	if code.IsCustomerReturnInboundType(receipt.Type) {
		partnerID, partnerIs = receipt.CustomerId, "customer"
	}
	if lockReason, lockErr := customerfinance.CheckDocumentLock(l.ctx, l.svcCtx, customerfinance.DocumentLockCheck{
		DocType:   code.RevisionDocInbound,
		DocCode:   receipt.Code,
		PartnerId: partnerID,
		PartnerIs: partnerIs,
		BizDate:   receipt.ReceivingDate,
		LockFlags: receipt.LockFlags,
	}); lockErr != nil {
		return nil, lockErr
	} else if lockReason != "" {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: lockReason}, nil
	}

	// 检查是否存在历史分批收货记录（并校验历史批次日期锁）
	var records []model.InboundReceive
	if l.svcCtx.InboundReceiptReceiveModel != nil {
		recCur, recErr := l.svcCtx.InboundReceiptReceiveModel.Find(l.ctx, bson.M{"inbound_receipt_id": id.Hex()})
		if recErr != nil {
			return nil, recErr
		}
		defer recCur.Close(l.ctx)
		if recErr = recCur.All(l.ctx, &records); recErr != nil {
			return nil, recErr
		}
		for _, rec := range records {
			if lockReason, lockErr := customerfinance.CheckDocumentLock(l.ctx, l.svcCtx, customerfinance.DocumentLockCheck{
				DocType:   code.RevisionDocInbound,
				DocCode:   rec.Code,
				PartnerId: partnerID,
				PartnerIs: partnerIs,
				BizDate:   rec.ReceivingDate,
			}); lockErr != nil {
				return nil, lockErr
			} else if lockReason != "" {
				return &types.BaseResponse{Code: http.StatusConflict, Msg: fmt.Sprintf("历史实收批次[%s]已锁定：%s", rec.Code, lockReason)}, nil
			}
		}
	}

	patchMap := make(map[string]types.InboundReviseMaterial, len(req.Materials))
	for _, m := range req.Materials {
		if m.Price < 0 || math.IsNaN(m.Price) || math.IsInf(m.Price, 0) {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "物料单价不能小于 0"}, nil
		}
		patchMap[strings.TrimSpace(m.Id)] = m
	}

	headerTaxMode := code.EffectiveTaxMode(receipt.TaxMode)
	if strings.TrimSpace(req.TaxMode) != "" {
		norm, ok := code.NormalizeTaxMode(req.TaxMode)
		if !ok {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "计税方式不合法"}, nil
		}
		headerTaxMode = norm
	}

	beforeSnapshot := bson.M{
		"total_amount":         receipt.TotalAmount,
		"tax_mode":             code.EffectiveTaxMode(receipt.TaxMode),
		"taxable_amount_minor": receipt.TaxableAmountMinor,
		"ledger_status":        receipt.LedgerStatus,
	}

	isReturn := code.IsCustomerReturnInboundType(receipt.Type)
	receiptTotal := decimal.Zero
	var receiptTaxable int64
	receiptUnpriced := 0
	for i := range receipt.Materials {
		m := &receipt.Materials[i]
		if patch, ok := patchMap[m.Id]; ok {
			m.Price = patch.Price
			if strings.TrimSpace(patch.TaxMode) != "" {
				m.TaxMode = code.EffectiveTaxMode(patch.TaxMode)
			} else if strings.TrimSpace(req.TaxMode) != "" {
				m.TaxMode = headerTaxMode
			}
		}
		if m.TaxMode == "" {
			m.TaxMode = headerTaxMode
		}
		qty := m.ActualQuantity
		if qty <= 0 {
			qty = m.EstimatedQuantity
		}
		if qty > 0 {
			line := decimal.NewFromFloat(qty).Mul(decimal.NewFromFloat(m.Price))
			billable := code.BillableLineAmountMinor(m.TaxMode, qty, m.Price)
			if m.Price <= 0 {
				receiptUnpriced++
			}
			if isReturn {
				receiptTotal = receiptTotal.Sub(line)
				billable = -billable
			} else {
				receiptTotal = receiptTotal.Add(line)
			}
			m.BillableAmountMinor = billable
			receiptTaxable += billable
		} else {
			m.BillableAmountMinor = 0
		}
	}

	priceStatus := code.ComputeInboundPriceStatus(len(receipt.Materials), receiptUnpriced)
	nextRevision := receipt.RevisionNo + 1
	now := time.Now().Unix()
	uid, uname := ctxActor(l.ctx)

	// 兼容历史多批次旧单：同步更新历史批次记录，并对历史退货单按批次差额追加 ar_adjustment
	if len(records) > 0 {
		for _, rec := range records {
			batchTotal := decimal.Zero
			var batchTaxable int64
			batchUnpriced := 0
			oldBatchTotal := decimal.NewFromFloat(rec.TotalAmount)
			for i := range rec.Materials {
				bm := &rec.Materials[i]
				if patch, ok := patchMap[bm.Id]; ok {
					bm.Price = patch.Price
					if strings.TrimSpace(patch.TaxMode) != "" {
						bm.TaxMode = code.EffectiveTaxMode(patch.TaxMode)
					} else if strings.TrimSpace(req.TaxMode) != "" {
						bm.TaxMode = headerTaxMode
					}
				}
				if bm.TaxMode == "" {
					bm.TaxMode = headerTaxMode
				}
				line := decimal.NewFromFloat(bm.ActualQuantity).Mul(decimal.NewFromFloat(bm.Price))
				billable := code.BillableLineAmountMinor(bm.TaxMode, bm.ActualQuantity, bm.Price)
				if bm.Price <= 0 {
					batchUnpriced++
				}
				if isReturn {
					batchTotal = batchTotal.Sub(line)
					billable = -billable
				} else {
					batchTotal = batchTotal.Add(line)
				}
				bm.BillableAmountMinor = billable
				batchTaxable += billable
			}
			if _, err = l.svcCtx.InboundReceiptReceiveModel.UpdateByID(l.ctx, rec.Id, bson.M{
				"$set": bson.M{
					"total_amount":         batchTotal.Round(4).InexactFloat64(),
					"taxable_amount_minor": batchTaxable,
					"unpriced_line_count":  batchUnpriced,
					"materials":            rec.Materials,
				},
			}); err != nil {
				return nil, fmt.Errorf("更新历史实收批次[%s]: %w", rec.Code, err)
			}

			if isReturn && receipt.CustomerId != "" {
				delta := batchTotal.Abs().Sub(oldBatchTotal.Abs()).Round(4)
				if !delta.IsZero() {
					dir := code.TransactionDirectionDecrease
					if delta.IsNegative() {
						dir = code.TransactionDirectionIncrease
					}
					if _, err = customerfinance.PostTransaction(l.ctx, l.svcCtx, customerfinance.PostTransactionRequest{
						TransactionType: code.TransactionTypeARAdjustment,
						Direction:       dir,
						Status:          code.TransactionStatusConfirmed,
						Code:            code.NextCustomerTransactionCode(),
						OrderCode:       rec.Code,
						SourceType:      code.SourceTypeInboundReturn,
						SourceId:        receipt.Id.Hex(),
						SourceCode:      rec.Code,
						IdempotencyKey:  code.IdempotencyKey(code.TransactionTypeARAdjustment, receipt.Id.Hex(), rec.Code, fmt.Sprintf("%d", nextRevision)),
						CustomerId:      receipt.CustomerId,
						CustomerName:    receipt.CustomerName,
						Amount:          delta.Abs().InexactFloat64(),
						Remark:          fmt.Sprintf("退货入库单[%s]核价调整", receipt.Code),
						Time:            now,
						Creator:         uid,
						CreatorName:     uname,
						CreatedAt:       now,
					}); err != nil {
						if msg, ok := customerfinance.IsBusinessError(err); ok {
							return &types.BaseResponse{Code: http.StatusBadRequest, Msg: msg}, nil
						}
						return nil, err
					}
				}
			}
		}
	}

	nextLedgerStatus := receipt.LedgerStatus
	// 新版单表入库单（无历史批次记录）：
	// 仅对启用了新版应付/应收链路（或已有流水）的单据执行自动记账/调差；
	// 历史无 ledger_status 且无 supplier_transaction 的旧采购/外协单不补发全额应付，避免与期初应付重复。
	if len(records) == 0 {
		shouldSyncLedger := false
		if code.IsCustomerReturnInboundType(receipt.Type) {
			shouldSyncLedger = true
		} else if code.IsSupplierPayableInboundType(receipt.Type) {
			if strings.TrimSpace(receipt.LedgerStatus) != "" || strings.TrimSpace(receipt.FinanceStatus) != "" {
				shouldSyncLedger = true
			} else {
				existingTxs, txErr := selectSupplierReceiptTransactions(l.ctx, l.svcCtx, receipt)
				if txErr != nil {
					return nil, txErr
				}
				shouldSyncLedger = len(existingTxs) > 0
			}
		}
		if shouldSyncLedger {
			nextReceipt := receipt
			nextReceipt.TotalAmount = receiptTotal.Round(4).InexactFloat64()
			nextReceipt.PriceStatus = priceStatus
			nextLedgerStatus, err = syncInboundLedgerInSession(l.ctx, l.svcCtx, nextReceipt, nextRevision, req.Reason)
			if err != nil {
				if msg, ok := customerfinance.IsBusinessError(err); ok {
					return &types.BaseResponse{Code: http.StatusBadRequest, Msg: msg}, nil
				}
				return nil, fmt.Errorf("入库调价同步往来流水失败: %w", err)
			}
		}
	}

	updateFilter := inboundStateFilter(receipt.Id, receipt.Status, receipt.RevisionNo)
	res, err := l.svcCtx.InboundReceiptModel.UpdateOne(l.ctx, updateFilter, bson.M{
		"$set": bson.M{
			"total_amount":         receiptTotal.Round(4).InexactFloat64(),
			"tax_mode":             headerTaxMode,
			"taxable_amount_minor": receiptTaxable,
			"unpriced_line_count":  receiptUnpriced,
			"price_status":         priceStatus,
			"ledger_status":        nextLedgerStatus,
			"materials":            receipt.Materials,
			"editor_id":            uid,
			"editor_name":          uname,
			"revision_no":          nextRevision,
			"updated_at":           now,
		},
	})
	if err != nil {
		return nil, err
	}
	if res.MatchedCount != 1 {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "入库单状态已变化，请刷新后重试"}, nil
	}

	if err = customerfinance.WriteRevisionLog(l.ctx, l.svcCtx, model.OrderRevisionLog{
		DocType:      code.RevisionDocInbound,
		DocId:        receipt.Id.Hex(),
		DocCode:      receipt.Code,
		Action:       code.RevisionActionRevise,
		RevisionNo:   nextRevision,
		Reason:       strings.TrimSpace(req.Reason),
		Before:       beforeSnapshot,
		After:        bson.M{"total_amount": receiptTotal.Round(4).InexactFloat64(), "tax_mode": headerTaxMode, "taxable_amount_minor": receiptTaxable, "ledger_status": nextLedgerStatus},
		Operator:     uid,
		OperatorName: uname,
		CreatedAt:    now,
	}); err != nil {
		return nil, err
	}

	return &types.BaseResponse{Code: http.StatusOK, Msg: "入库单调价成功"}, nil
}
