package receipt

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
	"api/pkg/timex"
	"context"
	"math"
	"net/http"
	"strings"
	"time"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
)

type UpdateLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewUpdateLogic(ctx context.Context, svcCtx *svc.ServiceContext) *UpdateLogic {
	return &UpdateLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

// Update 修改待财务核价入库单（无价修改实收物料/往来单位/入库日期/送货单附件/备注，保存后清除财务退回标记）。
func (l *UpdateLogic) Update(req *types.InboundReceiptUpdateRequest) (*types.BaseResponse, error) {
	return runInboundMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewUpdateLogic(ctx, l.svcCtx).update(req)
	})
}

func (l *UpdateLogic) update(req *types.InboundReceiptUpdateRequest) (*types.BaseResponse, error) {
	now := time.Now().Unix()
	uid, uname := ctxActor(l.ctx)

	receiptID, err := primitive.ObjectIDFromHex(strings.TrimSpace(req.Id))
	if err != nil || receiptID.IsZero() {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "入库单ID格式错误"}, nil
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
	if len(receipt.LockFlags) > 0 {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "入库单已锁定，请先解锁后再修改"}, nil
	}
	if req.RevisionNo > 0 && req.RevisionNo != receipt.RevisionNo {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "入库单已被他人修改，请刷新后重试"}, nil
	}

	reqType := strings.TrimSpace(req.Type)
	if !code.IsAllowedNewInboundType(reqType) {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "入库类型仅支持采购入库、外协入库、退货入库"}, nil
	}

	receivingDate, dateErr := timex.ParseOptionalDateStart(req.ReceivingDate)
	if dateErr != nil {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "入库" + dateErr.Error()}, nil
	}
	if receivingDate == 0 {
		receivingDate = receipt.ReceivingDate
	}
	if receivingDate <= 0 {
		receivingDate = timex.StartOfDayUnix(now)
	}
	if receivingDate > now {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "入库日期不能超过当前时间"}, nil
	}

	validAnnex, annexErr := validateAnnexSlice(req.Annex)
	if annexErr != nil {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: annexErr.Error()}, nil
	}

	partner, httpStatus, msg, err := resolveInboundPartner(l.ctx, l.svcCtx, reqType, req.SupplierId, req.CustomerId)
	if err != nil {
		return nil, err
	}
	if httpStatus != http.StatusOK {
		return &types.BaseResponse{Code: httpStatus, Msg: msg}, nil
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

	matIDs := make([]string, 0, len(req.Materials))
	for _, line := range req.Materials {
		if line.Quantity <= 0 || math.IsNaN(line.Quantity) || math.IsInf(line.Quantity, 0) {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "实收数量必须大于 0"}, nil
		}
		matIDs = append(matIDs, line.MaterialId)
	}
	matMap, matStatus, matMsg, err := fetchMaterialsMap(l.ctx, l.svcCtx, matIDs)
	if err != nil {
		return nil, err
	}
	if matStatus != http.StatusOK {
		return &types.BaseResponse{Code: matStatus, Msg: matMsg}, nil
	}

	draftTaxMode := code.ResolveDraftDocumentTaxMode(partner.DefaultTaxMode)
	materials := make([]model.InboundMaterial, 0, len(req.Materials))
	for idx, line := range req.Materials {
		mid := strings.TrimSpace(line.MaterialId)
		m := matMap[mid]
		materials = append(materials, model.InboundMaterial{
			Id:                  mid,
			Index:               idx + 1,
			Price:               0,
			TaxMode:             draftTaxMode,
			BillableAmountMinor: 0,
			Name:                m.Name,
			Model:               m.Model,
			Specification:       m.Specification,
			EstimatedQuantity:   line.Quantity,
			ActualQuantity:      line.Quantity,
			Unit:                m.Unit,
			Status:              code.InboundStatusReceived,
		})
	}

	nextRev := receipt.RevisionNo + 1
	update := bson.M{
		"$set": bson.M{
			"status":               code.InboundStatusReceived,
			"type":                 reqType,
			"type_code":            code.InboundTypeCodeFromLabel(reqType),
			"supplier_id":          partner.SupplierId,
			"supplier_name":        partner.SupplierName,
			"customer_id":                 partner.CustomerId,
			"customer_name":               partner.CustomerName,
			"operating_entity_id":         entitySnap.Id,
			"operating_entity_name":       entitySnap.Name,
			"operating_entity_short_name": entitySnap.ShortName,
			"total_amount":                float64(0),
			"tax_mode":             draftTaxMode,
			"taxable_amount_minor": int64(0),
			"unpriced_line_count":  len(materials),
			"price_status":         code.OutboundPriceStatusUnpriced,
			"ledger_status":        code.InboundLedgerStatusPending,
			"finance_status":       code.InboundFinanceStatusPendingReview,
			"reject_reason":        "",
			"receiving_date":       receivingDate,
			"materials":            materials,
			"annex":                validAnnex,
			"remark":               strings.TrimSpace(req.Remark),
			"editor_id":            uid,
			"editor_name":          uname,
			"revision_no":          nextRev,
			"updated_at":           now,
		},
	}

	res, err := l.svcCtx.InboundReceiptModel.UpdateOne(l.ctx, inboundStateFilter(receipt.Id, receipt.Status, receipt.RevisionNo), update)
	if err != nil {
		return nil, err
	}
	if res.MatchedCount != 1 {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "入库单状态已变化，请刷新后重试"}, nil
	}

	return &types.BaseResponse{Code: http.StatusOK, Msg: "修改成功"}, nil
}
