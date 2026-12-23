package receipt

import (
	customerfinance "api/internal/logic/customer/finance"
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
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

type ReviseLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewReviseLogic(ctx context.Context, svcCtx *svc.ServiceContext) *ReviseLogic {
	return &ReviseLogic{Logger: logx.WithContext(ctx), ctx: ctx, svcCtx: svcCtx}
}

// Revise 对已完成/部分入库的单据补价或修改计税方式（不修改原实收日期 receiving_date）。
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
	if receipt.Status != "部分入库" && receipt.Status != "入库完成" {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "仅支持对部分入库或入库完成的单据进行核价"}, nil
	}
	if req.RevisionNo > 0 && req.RevisionNo != receipt.RevisionNo {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "入库单已被他人修改，请刷新后重试"}, nil
	}

	partnerID, partnerIs := receipt.SupplierId, "supplier"
	if receipt.Type == "退货入库" {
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

	// 同步校验全部关联实收批次的日期锁
	recCur, err := l.svcCtx.InboundReceiptReceiveModel.Find(l.ctx, bson.M{"inbound_receipt_id": id.Hex()})
	if err != nil {
		return nil, err
	}
	defer recCur.Close(l.ctx)
	var records []model.InboundReceive
	if err = recCur.All(l.ctx, &records); err != nil {
		return nil, err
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
			return &types.BaseResponse{Code: http.StatusConflict, Msg: fmt.Sprintf("实收批次[%s]已锁定：%s", rec.Code, lockReason)}, nil
		}
	}

	patchMap := make(map[string]types.InboundReviseMaterial, len(req.Materials))
	for _, m := range req.Materials {
		patchMap[strings.TrimSpace(m.Id)] = m
	}

	headerTaxMode := code.EffectiveTaxMode(receipt.TaxMode)
	if strings.TrimSpace(req.TaxMode) != "" {
		headerTaxMode = code.EffectiveTaxMode(req.TaxMode)
	}

	beforeSnapshot := bson.M{
		"total_amount":         receipt.TotalAmount,
		"tax_mode":             code.EffectiveTaxMode(receipt.TaxMode),
		"taxable_amount_minor": receipt.TaxableAmountMinor,
	}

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
		if m.ActualQuantity > 0 {
			line := decimal.NewFromFloat(m.ActualQuantity).Mul(decimal.NewFromFloat(m.Price))
			billable := code.BillableLineAmountMinor(m.TaxMode, m.ActualQuantity, m.Price)
			if m.Price <= 0 {
				receiptUnpriced++
			}
			if receipt.Type == "退货入库" {
				receiptTotal = receiptTotal.Sub(line)
				billable = -billable
			} else {
				receiptTotal = receiptTotal.Add(line)
			}
			m.BillableAmountMinor = billable
			receiptTaxable += billable
		} else {
			m.BillableAmountMinor = code.BillableLineAmountMinor(m.TaxMode, qty, m.Price)
			if receipt.Type == "退货入库" {
				m.BillableAmountMinor = -m.BillableAmountMinor
			}
		}
	}

	nextRevision := receipt.RevisionNo + 1
	now := time.Now().Unix()
	uid, _ := l.ctx.Value("uid").(string)
	uname, _ := l.ctx.Value("name").(string)

	// 同步更新每一条实收批次记录（保持 receiving_date 不变）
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
			if receipt.Type == "退货入库" {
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
				"total_amount":         batchTotal.InexactFloat64(),
				"taxable_amount_minor": batchTaxable,
				"unpriced_line_count":  batchUnpriced,
				"materials":            rec.Materials,
			},
		}); err != nil {
			return nil, fmt.Errorf("更新实收批次[%s]: %w", rec.Code, err)
		}

		// 若为退货入库且客户应收金额发生变化，追加手工调差流水
		if receipt.Type == "退货入库" {
			delta := batchTotal.Abs().Sub(oldBatchTotal.Abs())
			if !delta.IsZero() && receipt.CustomerId != "" {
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

	updateFilter := inboundStateFilter(receipt.Id, receipt.Status, receipt.RevisionNo)
	res, err := l.svcCtx.InboundReceiptModel.UpdateOne(l.ctx, updateFilter, bson.M{
		"$set": bson.M{
			"total_amount":         receiptTotal.InexactFloat64(),
			"tax_mode":             headerTaxMode,
			"taxable_amount_minor": receiptTaxable,
			"unpriced_line_count":  receiptUnpriced,
			"materials":            receipt.Materials,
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
		After:        bson.M{"total_amount": receiptTotal.InexactFloat64(), "tax_mode": headerTaxMode, "taxable_amount_minor": receiptTaxable},
		Operator:     uid,
		OperatorName: uname,
		CreatedAt:    now,
	}); err != nil {
		return nil, err
	}

	return &types.BaseResponse{Code: http.StatusOK, Msg: "入库单核价成功"}, nil
}
