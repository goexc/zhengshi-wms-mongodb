package receipt

import (
	customerfinance "api/internal/logic/customer/finance"
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
	"api/pkg/timex"
	"context"
	"fmt"
	"math"
	"net/http"
	"strings"
	"time"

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
	return &CorrectLogic{Logger: logx.WithContext(ctx), ctx: ctx, svcCtx: svcCtx}
}

// Correct 在保留原入库单号的前提下，对未锁定的已核验单据原位修正往来单位、数量、物料、单价、计税与日期，
// 并原子同步供应商应付或客户退货冲减流水；历史分批旧单禁止直接改数（只允许调价或删除重建）。
func (l *CorrectLogic) Correct(req *types.InboundReceiptCorrectRequest) (*types.BaseResponse, error) {
	return runInboundMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewCorrectLogic(ctx, l.svcCtx).correct(req)
	})
}

func (l *CorrectLogic) correct(req *types.InboundReceiptCorrectRequest) (*types.BaseResponse, error) {
	now := time.Now().Unix()
	uid, uname := ctxActor(l.ctx)
	if uid == "" {
		return &types.BaseResponse{Code: http.StatusUnauthorized, Msg: "请登录"}, nil
	}

	id, err := primitive.ObjectIDFromHex(strings.TrimSpace(req.Id))
	if err != nil || id.IsZero() {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "入库单ID格式错误"}, nil
	}
	reason := strings.TrimSpace(req.Reason)
	if reason == "" {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "请填写修正原因"}, nil
	}
	if req.CarrierCost < 0 || math.IsNaN(req.CarrierCost) || math.IsInf(req.CarrierCost, 0) {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "运费不能小于 0"}, nil
	}
	if req.OtherCost < 0 || math.IsNaN(req.OtherCost) || math.IsInf(req.OtherCost, 0) {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "其他费用不能小于 0"}, nil
	}
	reqReceivingDate, dateErr := timex.ParseOptionalDateStart(req.ReceivingDate)
	if dateErr != nil {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "入库" + dateErr.Error()}, nil
	}
	if reqReceivingDate > now {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "入库日期不能超过当前时间"}, nil
	}

	var receipt model.InboundReceipt
	if err = l.svcCtx.InboundReceiptModel.FindOne(l.ctx, bson.M{"_id": id}).Decode(&receipt); err != nil {
		if err == mongo.ErrNoDocuments {
			return &types.BaseResponse{Code: http.StatusNotFound, Msg: "入库单不存在"}, nil
		}
		return nil, err
	}
	if code.IsAutoInboundCode(receipt.Code) {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "历史自动补库单（AUTO_IN）不允许原单修正"}, nil
	}
	if code.EffectiveInboundFinanceStatus(receipt.FinanceStatus) == code.InboundFinanceStatusPendingReview {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "待财务核价单据请直接修改或走核价入账"}, nil
	}
	if req.RevisionNo > 0 && req.RevisionNo != receipt.RevisionNo {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "入库单已被他人修改，请刷新后重试"}, nil
	}

	// 历史多批次旧单禁止原位改数，避免与历史 inbound_receipt_receive 账实脱节
	if l.svcCtx.InboundReceiptReceiveModel != nil {
		legacyCount, cntErr := l.svcCtx.InboundReceiptReceiveModel.CountDocuments(l.ctx, bson.M{"inbound_receipt_id": id.Hex()})
		if cntErr != nil {
			return nil, cntErr
		}
		if legacyCount > 0 {
			return &types.BaseResponse{Code: http.StatusConflict, Msg: "该历史入库单关联旧分批收货记录，禁止原位改数；如需调价请使用「调价」"}, nil
		}
	}

	oldPartnerID, oldPartnerIs := receipt.SupplierId, "supplier"
	if code.IsCustomerReturnInboundType(receipt.Type) {
		oldPartnerID, oldPartnerIs = receipt.CustomerId, "customer"
	}
	if lockReason, lockErr := customerfinance.CheckDocumentLock(l.ctx, l.svcCtx, customerfinance.DocumentLockCheck{
		DocType:   code.RevisionDocInbound,
		DocCode:   receipt.Code,
		PartnerId: oldPartnerID,
		PartnerIs: oldPartnerIs,
		BizDate:   receipt.ReceivingDate,
		LockFlags: receipt.LockFlags,
	}); lockErr != nil {
		return nil, lockErr
	} else if lockReason != "" {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: lockReason}, nil
	}

	nextType := strings.TrimSpace(req.Type)
	if nextType == "" {
		nextType = receipt.Type
	}
	if !code.IsAllowedNewInboundType(nextType) {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "入库类型仅支持采购入库、外协入库、退货入库"}, nil
	}

	supplierID := strings.TrimSpace(req.SupplierId)
	if supplierID == "" && code.IsSupplierPayableInboundType(nextType) {
		supplierID = receipt.SupplierId
	}
	customerID := strings.TrimSpace(req.CustomerId)
	if customerID == "" && code.IsCustomerReturnInboundType(nextType) {
		customerID = receipt.CustomerId
	}
	partner, pStatus, pMsg, err := resolveInboundPartner(l.ctx, l.svcCtx, nextType, supplierID, customerID)
	if err != nil {
		return nil, err
	}
	if pStatus != http.StatusOK {
		return &types.BaseResponse{Code: pStatus, Msg: pMsg}, nil
	}

	receivingDate := receipt.ReceivingDate
	if reqReceivingDate > 0 {
		receivingDate = reqReceivingDate
	}
	if receivingDate <= 0 {
		receivingDate = timex.StartOfDayUnix(now)
	}

	// 新往来单位或新日期同样校验期间关账锁
	newPartnerID, newPartnerIs := partner.SupplierId, "supplier"
	if code.IsCustomerReturnInboundType(nextType) {
		newPartnerID, newPartnerIs = partner.CustomerId, "customer"
	}
	if newPartnerID != oldPartnerID || newPartnerIs != oldPartnerIs || receivingDate != receipt.ReceivingDate {
		if lockReason, lockErr := customerfinance.CheckDocumentLock(l.ctx, l.svcCtx, customerfinance.DocumentLockCheck{
			DocType:   code.RevisionDocInbound,
			DocCode:   receipt.Code,
			PartnerId: newPartnerID,
			PartnerIs: newPartnerIs,
			BizDate:   receivingDate,
		}); lockErr != nil {
			return nil, lockErr
		} else if lockReason != "" {
			return &types.BaseResponse{Code: http.StatusConflict, Msg: lockReason}, nil
		}
	}

	carrierID, carrierName := receipt.CarrierId, receipt.CarrierName
	if strings.TrimSpace(req.CarrierId) != "" {
		var cStatus int
		var cMsg string
		carrierID, carrierName, cStatus, cMsg, err = resolveOptionalCarrier(l.ctx, l.svcCtx, req.CarrierId)
		if err != nil {
			return nil, err
		}
		if cStatus != http.StatusOK {
			return &types.BaseResponse{Code: cStatus, Msg: cMsg}, nil
		}
	}

	validAnnex, annexErr := validateAnnexSlice(req.Annex)
	if annexErr != nil {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: annexErr.Error()}, nil
	}
	finalAnnex := receipt.Annex
	if len(validAnnex) > 0 {
		finalAnnex = validAnnex
	}

	matIDs := make([]string, 0, len(req.Materials))
	for _, line := range req.Materials {
		matIDs = append(matIDs, line.MaterialId)
	}
	matMap, mStatus, mMsg, err := fetchMaterialsMap(l.ctx, l.svcCtx, matIDs)
	if err != nil {
		return nil, err
	}
	if mStatus != http.StatusOK {
		return &types.BaseResponse{Code: mStatus, Msg: mMsg}, nil
	}

	headerTaxMode := code.EffectiveTaxMode(receipt.TaxMode)
	if strings.TrimSpace(req.TaxMode) != "" {
		norm, ok := code.NormalizeTaxMode(req.TaxMode)
		if !ok {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "计税方式不合法"}, nil
		}
		headerTaxMode = norm
	}

	built, buildMsg := buildPricedInboundMaterials(nextType, headerTaxMode, req.Materials, matMap)
	if buildMsg != "" {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: buildMsg}, nil
	}

	partnerChanged := oldPartnerIs != newPartnerIs || oldPartnerID != newPartnerID
	entitySnap, entityStatus, entityMsg := svc.ResolveDocumentOperatingEntity(
		l.ctx,
		l.svcCtx,
		req.OperatingEntityId,
		partner.OperatingEntityId,
		receipt.OperatingEntityId,
		receipt.OperatingEntityName,
		receipt.OperatingEntityShortName,
		partnerChanged,
	)
	if entityStatus != http.StatusOK {
		return &types.BaseResponse{Code: entityStatus, Msg: entityMsg}, nil
	}

	beforeSnapshot := bson.M{
		"type":                  receipt.Type,
		"supplier_id":           receipt.SupplierId,
		"customer_id":           receipt.CustomerId,
		"operating_entity_id":   receipt.OperatingEntityId,
		"operating_entity_name": receipt.OperatingEntityName,
		"receiving_date":        receipt.ReceivingDate,
		"total_amount":          receipt.TotalAmount,
		"tax_mode":              receipt.TaxMode,
		"taxable_amount_minor":  receipt.TaxableAmountMinor,
		"materials_len":         len(receipt.Materials),
	}

	nextRev := receipt.RevisionNo + 1
	nextReceipt := receipt
	nextReceipt.Status = code.InboundStatusReceived
	nextReceipt.Type = nextType
	nextReceipt.TypeCode = code.InboundTypeCodeFromLabel(nextType)
	nextReceipt.SupplierId = partner.SupplierId
	nextReceipt.SupplierName = partner.SupplierName
	nextReceipt.CustomerId = partner.CustomerId
	nextReceipt.CustomerName = partner.CustomerName
	nextReceipt.OperatingEntityId = entitySnap.Id
	nextReceipt.OperatingEntityName = entitySnap.Name
	nextReceipt.OperatingEntityShortName = entitySnap.ShortName
	nextReceipt.CarrierId = carrierID
	nextReceipt.CarrierName = carrierName
	nextReceipt.CarrierCost = req.CarrierCost
	nextReceipt.OtherCost = req.OtherCost
	nextReceipt.ReceivingDate = receivingDate
	nextReceipt.TotalAmount = built.TotalAmount
	nextReceipt.TaxMode = headerTaxMode
	nextReceipt.TaxableAmountMinor = built.TaxableAmountMinor
	nextReceipt.UnpricedLineCount = built.UnpricedLineCount
	nextReceipt.PriceStatus = built.PriceStatus
	nextReceipt.FinanceStatus = code.InboundFinanceStatusApproved
	nextReceipt.Materials = built.Materials
	nextReceipt.Annex = finalAnnex
	nextReceipt.Remark = strings.TrimSpace(req.Remark)

	// 往来单位或入库方向变化时，先撤销旧伙伴下本单产生的流水并重建旧余额，再对新伙伴入账
	if partnerChanged {
		if err = removeReceiptLedgerInSession(l.ctx, l.svcCtx, receipt); err != nil {
			if msg, ok := customerfinance.IsBusinessError(err); ok {
				return &types.BaseResponse{Code: http.StatusBadRequest, Msg: msg}, nil
			}
			return nil, fmt.Errorf("迁移旧往来流水失败: %w", err)
		}
		nextReceipt.LedgerStatus = code.InboundLedgerStatusPending
	}

	nextLedgerStatus, err := syncInboundLedgerInSession(l.ctx, l.svcCtx, nextReceipt, nextRev, reason)
	if err != nil {
		if msg, ok := customerfinance.IsBusinessError(err); ok {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: msg}, nil
		}
		return nil, fmt.Errorf("原单修正同步往来流水失败: %w", err)
	}
	nextReceipt.LedgerStatus = nextLedgerStatus

	res, err := l.svcCtx.InboundReceiptModel.UpdateOne(l.ctx, inboundStateFilter(receipt.Id, receipt.Status, receipt.RevisionNo), bson.M{
		"$set": bson.M{
			"status":               nextReceipt.Status,
			"type":                 nextReceipt.Type,
			"type_code":            nextReceipt.TypeCode,
			"supplier_id":          nextReceipt.SupplierId,
			"supplier_name":        nextReceipt.SupplierName,
			"customer_id":                 nextReceipt.CustomerId,
			"customer_name":               nextReceipt.CustomerName,
			"operating_entity_id":         nextReceipt.OperatingEntityId,
			"operating_entity_name":       nextReceipt.OperatingEntityName,
			"operating_entity_short_name": nextReceipt.OperatingEntityShortName,
			"carrier_id":                  nextReceipt.CarrierId,
			"carrier_name":         nextReceipt.CarrierName,
			"carrier_cost":         nextReceipt.CarrierCost,
			"other_cost":           nextReceipt.OtherCost,
			"receiving_date":       nextReceipt.ReceivingDate,
			"total_amount":         nextReceipt.TotalAmount,
			"tax_mode":             nextReceipt.TaxMode,
			"taxable_amount_minor": nextReceipt.TaxableAmountMinor,
			"unpriced_line_count":  nextReceipt.UnpricedLineCount,
			"price_status":         nextReceipt.PriceStatus,
			"ledger_status":        nextReceipt.LedgerStatus,
			"finance_status":       nextReceipt.FinanceStatus,
			"materials":            nextReceipt.Materials,
			"annex":                nextReceipt.Annex,
			"remark":               nextReceipt.Remark,
			"editor_id":            uid,
			"editor_name":          uname,
			"revision_no":          nextRev,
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
		Action:       code.RevisionActionCorrect,
		RevisionNo:   nextRev,
		Reason:       reason,
		Before:       beforeSnapshot,
		After:        bson.M{"type": nextReceipt.Type, "supplier_id": nextReceipt.SupplierId, "customer_id": nextReceipt.CustomerId, "operating_entity_id": nextReceipt.OperatingEntityId, "operating_entity_name": nextReceipt.OperatingEntityName, "receiving_date": nextReceipt.ReceivingDate, "total_amount": nextReceipt.TotalAmount, "ledger_status": nextReceipt.LedgerStatus},
		Operator:     uid,
		OperatorName: uname,
		CreatedAt:    now,
	}); err != nil {
		return nil, err
	}

	return &types.BaseResponse{Code: http.StatusOK, Msg: "入库单原单修正成功"}, nil
}
