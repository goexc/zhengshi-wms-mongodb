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

type FastAddLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewFastAddLogic(ctx context.Context, svcCtx *svc.ServiceContext) *FastAddLogic {
	return &FastAddLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

// FastAdd 财务一步带价录单（纸单补录）：一步直达「已入库 + 已核验」，全定价时原子写入供应商应付或客户退货冲减。
func (l *FastAddLogic) FastAdd(req *types.InboundFastRequest) (*types.InboundReceiptCreateResponse, error) {
	return runInboundCreateMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.InboundReceiptCreateResponse, error) {
		return NewFastAddLogic(ctx, l.svcCtx).fastAdd(req)
	})
}

func (l *FastAddLogic) fastAdd(req *types.InboundFastRequest) (*types.InboundReceiptCreateResponse, error) {
	now := time.Now().Unix()
	uid, uname := ctxActor(l.ctx)
	if uid == "" {
		return &types.InboundReceiptCreateResponse{Code: http.StatusUnauthorized, Msg: "请登录"}, nil
	}

	receiptType := strings.TrimSpace(req.Type)
	if !code.IsAllowedNewInboundType(receiptType) {
		return createBadRequest("入库类型仅支持采购入库、外协入库、退货入库"), nil
	}
	receivingDate, dateErr := timex.ParseDateStart(req.ReceivingDate)
	if dateErr != nil {
		return createBadRequest("入库" + dateErr.Error()), nil
	}
	if receivingDate > now {
		return createBadRequest("入库日期不能超过当前时间"), nil
	}
	if req.CarrierCost < 0 || math.IsNaN(req.CarrierCost) || math.IsInf(req.CarrierCost, 0) {
		return createBadRequest("运费不能小于 0"), nil
	}
	if req.OtherCost < 0 || math.IsNaN(req.OtherCost) || math.IsInf(req.OtherCost, 0) {
		return createBadRequest("其他费用不能小于 0"), nil
	}

	validAnnex, annexErr := validateAnnexSlice(req.Annex)
	if annexErr != nil {
		return createBadRequest(annexErr.Error()), nil
	}

	partner, pStatus, pMsg, err := resolveInboundPartner(l.ctx, l.svcCtx, receiptType, req.SupplierId, req.CustomerId)
	if err != nil {
		return nil, err
	}
	if pStatus != http.StatusOK {
		return &types.InboundReceiptCreateResponse{Code: pStatus, Msg: pMsg}, nil
	}

	entitySnap, entityStatus, entityMsg := svc.ResolveDocumentOperatingEntity(
		l.ctx,
		l.svcCtx,
		req.OperatingEntityId,
		partner.OperatingEntityId,
		"",
		"",
		"",
		false,
	)
	if entityStatus != http.StatusOK {
		return &types.InboundReceiptCreateResponse{Code: entityStatus, Msg: entityMsg}, nil
	}

	// 检查期间关账锁（不允许补录早于或等于已对账/期初截点的单据）
	partnerID, partnerIs := partner.SupplierId, "supplier"
	if code.IsCustomerReturnInboundType(receiptType) {
		partnerID, partnerIs = partner.CustomerId, "customer"
	}
	if lockReason, lockErr := customerfinance.CheckDocumentLock(l.ctx, l.svcCtx, customerfinance.DocumentLockCheck{
		DocType:   code.RevisionDocInbound,
		PartnerId: partnerID,
		PartnerIs: partnerIs,
		BizDate:   receivingDate,
	}); lockErr != nil {
		return nil, lockErr
	} else if lockReason != "" {
		return &types.InboundReceiptCreateResponse{Code: http.StatusConflict, Msg: lockReason}, nil
	}

	carrierID, carrierName, cStatus, cMsg, err := resolveOptionalCarrier(l.ctx, l.svcCtx, req.CarrierId)
	if err != nil {
		return nil, err
	}
	if cStatus != http.StatusOK {
		return &types.InboundReceiptCreateResponse{Code: cStatus, Msg: cMsg}, nil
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
		return &types.InboundReceiptCreateResponse{Code: mStatus, Msg: mMsg}, nil
	}

	headerTaxMode := partner.DefaultTaxMode
	if strings.TrimSpace(req.TaxMode) != "" {
		norm, ok := code.NormalizeTaxMode(req.TaxMode)
		if !ok {
			return createBadRequest("计税方式不合法"), nil
		}
		headerTaxMode = norm
	}

	built, buildMsg := buildPricedInboundMaterials(receiptType, headerTaxMode, req.Materials, matMap)
	if buildMsg != "" {
		return createBadRequest(buildMsg), nil
	}

	receiptCode := strings.TrimSpace(req.Code)
	if receiptCode == "" {
		receiptCode, err = nextInboundReceiptCode(l.ctx, l.svcCtx, receivingDate)
		if err != nil {
			return nil, fmt.Errorf("生成入库单号: %w", err)
		}
	} else if code.IsAutoInboundCode(receiptCode) {
		return createBadRequest("入库单号禁止使用保留前缀 AUTO_IN_"), nil
	}
	count, err := l.svcCtx.InboundReceiptModel.CountDocuments(l.ctx, bson.M{"code": receiptCode, "status": bson.M{"$ne": "删除"}})
	if err != nil {
		return nil, err
	}
	if count > 0 {
		return createBadRequest("入库单号已占用"), nil
	}

	receipt := model.InboundReceipt{
		Id:                 primitive.NewObjectID(),
		Status:             code.InboundStatusReceived,
		RevisionNo:         1,
		Type:               receiptType,
		TypeCode:           code.InboundTypeCodeFromLabel(receiptType),
		Code:               receiptCode,
		SupplierId:         partner.SupplierId,
		SupplierName:       partner.SupplierName,
		CustomerId:               partner.CustomerId,
		CustomerName:             partner.CustomerName,
		OperatingEntityId:        entitySnap.Id,
		OperatingEntityName:      entitySnap.Name,
		OperatingEntityShortName: entitySnap.ShortName,
		CarrierId:                carrierID,
		CarrierName:        carrierName,
		CarrierCost:        req.CarrierCost,
		OtherCost:          req.OtherCost,
		TotalAmount:        built.TotalAmount,
		TaxMode:            headerTaxMode,
		TaxableAmountMinor: built.TaxableAmountMinor,
		UnpricedLineCount:  built.UnpricedLineCount,
		PriceStatus:        built.PriceStatus,
		LedgerStatus:       code.InboundLedgerStatusPending,
		FinanceStatus:      code.InboundFinanceStatusApproved,
		ApprovedAt:         now,
		ApprovedBy:         uname,
		ReceivingDate:      receivingDate,
		Materials:          built.Materials,
		Remark:             strings.TrimSpace(req.Remark),
		Annex:              validAnnex,
		CreatorId:          uid,
		CreatorName:        uname,
		CreatedAt:          now,
		UpdatedAt:          now,
	}

	ledgerStatus, err := syncInboundLedgerInSession(l.ctx, l.svcCtx, receipt, 1, "一步录单入账")
	if err != nil {
		if msg, isBiz := customerfinance.IsBusinessError(err); isBiz {
			return createBadRequest(msg), nil
		}
		return nil, fmt.Errorf("一步入库记账失败: %w", err)
	}
	receipt.LedgerStatus = ledgerStatus

	if _, err = l.svcCtx.InboundReceiptModel.InsertOne(l.ctx, &receipt); err != nil {
		if mongo.IsDuplicateKeyError(err) {
			return createBadRequest("入库单号已占用"), nil
		}
		return nil, err
	}

	if err = customerfinance.WriteRevisionLog(l.ctx, l.svcCtx, model.OrderRevisionLog{
		DocType:      code.RevisionDocInbound,
		DocId:        receipt.Id.Hex(),
		DocCode:      receipt.Code,
		Action:       code.RevisionActionFinanceApprove,
		RevisionNo:   1,
		Reason:       "财务一步带价录单",
		After:        bson.M{"total_amount": receipt.TotalAmount, "tax_mode": receipt.TaxMode, "operating_entity_id": receipt.OperatingEntityId, "operating_entity_name": receipt.OperatingEntityName, "ledger_status": receipt.LedgerStatus},
		Operator:     uid,
		OperatorName: uname,
		CreatedAt:    now,
	}); err != nil {
		return nil, err
	}

	return &types.InboundReceiptCreateResponse{
		Code: http.StatusOK,
		Msg:  "入库录单并核验入账成功",
		Data: types.InboundReceiptCreateData{
			Id:   receipt.Id.Hex(),
			Code: receipt.Code,
		},
	}, nil
}
