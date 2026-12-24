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

// FinanceApprove 财务左图右表核价入账：
// 核对送货单附件与实收明细、补填单价与计税方式；全定价时原子写入供应商应付（采购/外协）或客户退货冲减（退货），
// 允许个别未谈妥价物料暂填 0 先核验通过（ledger_status 挂 pending），后续通过 revise 补价后入账。
func (l *FinanceApproveLogic) FinanceApprove(req *types.InboundFinanceApproveRequest) (*types.BaseResponse, error) {
	return runInboundMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewFinanceApproveLogic(ctx, l.svcCtx).financeApprove(req)
	})
}

func (l *FinanceApproveLogic) financeApprove(req *types.InboundFinanceApproveRequest) (*types.BaseResponse, error) {
	now := time.Now().Unix()
	uid, uname := ctxActor(l.ctx)
	if uid == "" {
		return &types.BaseResponse{Code: http.StatusUnauthorized, Msg: "请登录"}, nil
	}

	receiptID, err := primitive.ObjectIDFromHex(strings.TrimSpace(req.Id))
	if err != nil || receiptID.IsZero() {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "入库单ID格式错误"}, nil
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
	if err = l.svcCtx.InboundReceiptModel.FindOne(l.ctx, bson.M{"_id": receiptID}).Decode(&receipt); err != nil {
		if err == mongo.ErrNoDocuments {
			return &types.BaseResponse{Code: http.StatusNotFound, Msg: "入库单不存在"}, nil
		}
		return nil, err
	}
	if code.EffectiveInboundFinanceStatus(receipt.FinanceStatus) != code.InboundFinanceStatusPendingReview {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "该入库单已完成财务核验，请使用调价或原单修正"}, nil
	}
	if req.RevisionNo > 0 && req.RevisionNo != receipt.RevisionNo {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "入库单已被他人修改，请刷新后重试"}, nil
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

	partnerChanged := receipt.SupplierId != partner.SupplierId || receipt.CustomerId != partner.CustomerId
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

	receivingDate := receipt.ReceivingDate
	if reqReceivingDate > 0 {
		receivingDate = reqReceivingDate
	}
	if receivingDate <= 0 {
		receivingDate = timex.StartOfDayUnix(now)
	}

	partnerID, partnerIs := partner.SupplierId, "supplier"
	if code.IsCustomerReturnInboundType(nextType) {
		partnerID, partnerIs = partner.CustomerId, "customer"
	}
	if lockReason, lockErr := customerfinance.CheckDocumentLock(l.ctx, l.svcCtx, customerfinance.DocumentLockCheck{
		DocType:   code.RevisionDocInbound,
		DocCode:   receipt.Code,
		PartnerId: partnerID,
		PartnerIs: partnerIs,
		BizDate:   receivingDate,
		LockFlags: receipt.LockFlags,
	}); lockErr != nil {
		return nil, lockErr
	} else if lockReason != "" {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: lockReason}, nil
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
		finalAnnex = mergeAnnexSlice(receipt.Annex, validAnnex)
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
	} else if receipt.TaxMode == "" {
		headerTaxMode = partner.DefaultTaxMode
	}

	built, buildMsg := buildPricedInboundMaterials(nextType, headerTaxMode, req.Materials, matMap)
	if buildMsg != "" {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: buildMsg}, nil
	}

	beforeSnapshot := bson.M{
		"status":                receipt.Status,
		"finance_status":        receipt.FinanceStatus,
		"operating_entity_id":   receipt.OperatingEntityId,
		"operating_entity_name": receipt.OperatingEntityName,
		"total_amount":          receipt.TotalAmount,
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
	nextReceipt.ApprovedAt = now
	nextReceipt.ApprovedBy = uname
	nextReceipt.RejectReason = ""
	nextReceipt.Materials = built.Materials
	nextReceipt.Annex = finalAnnex
	if strings.TrimSpace(req.Remark) != "" {
		nextReceipt.Remark = strings.TrimSpace(req.Remark)
	}

	ledgerStatus, err := syncInboundLedgerInSession(l.ctx, l.svcCtx, nextReceipt, nextRev, "财务核价入账")
	if err != nil {
		if msg, isBiz := customerfinance.IsBusinessError(err); isBiz {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: msg}, nil
		}
		return nil, fmt.Errorf("入库核价记账失败: %w", err)
	}
	nextReceipt.LedgerStatus = ledgerStatus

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
			"approved_at":          nextReceipt.ApprovedAt,
			"approved_by":          nextReceipt.ApprovedBy,
			"reject_reason":        "",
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
		Action:       code.RevisionActionFinanceApprove,
		RevisionNo:   nextRev,
		Reason:       "财务核价审核入账",
		Before:       beforeSnapshot,
		After:        bson.M{"total_amount": nextReceipt.TotalAmount, "tax_mode": nextReceipt.TaxMode, "operating_entity_id": nextReceipt.OperatingEntityId, "operating_entity_name": nextReceipt.OperatingEntityName, "price_status": nextReceipt.PriceStatus, "ledger_status": nextReceipt.LedgerStatus},
		Operator:     uid,
		OperatorName: uname,
		CreatedAt:    now,
	}); err != nil {
		return nil, err
	}

	if nextReceipt.LedgerStatus == code.InboundLedgerStatusPosted {
		if code.IsSupplierPayableInboundType(nextReceipt.Type) {
			return &types.BaseResponse{Code: http.StatusOK, Msg: "核价入账成功，已自动增加供应商应付"}, nil
		}
		return &types.BaseResponse{Code: http.StatusOK, Msg: "核价入账成功，已自动冲减客户应收"}, nil
	}
	return &types.BaseResponse{Code: http.StatusOK, Msg: "财务核验通过（含未定价物料，补齐单价后将自动入账）"}, nil
}
