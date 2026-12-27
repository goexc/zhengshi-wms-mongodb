package receipt

import (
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

type AddLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewAddLogic(ctx context.Context, svcCtx *svc.ServiceContext) *AddLogic {
	return &AddLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

// Add 仓管一步入库（无价、无仓位）：创建即直达「已入库 / 待财务核价」，不写库存、不记应付/应收。
func (l *AddLogic) Add(req *types.InboundReceiptAddRequest) (*types.InboundReceiptCreateResponse, error) {
	return runInboundCreateMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.InboundReceiptCreateResponse, error) {
		return NewAddLogic(ctx, l.svcCtx).add(req)
	})
}

func createBadRequest(msg string) *types.InboundReceiptCreateResponse {
	return &types.InboundReceiptCreateResponse{Code: http.StatusBadRequest, Msg: msg}
}

func (l *AddLogic) add(req *types.InboundReceiptAddRequest) (*types.InboundReceiptCreateResponse, error) {
	now := time.Now().Unix()
	uid, uname := ctxActor(l.ctx)

	receiptType := strings.TrimSpace(req.Type)
	if !code.IsAllowedNewInboundType(receiptType) {
		return createBadRequest("入库类型仅支持采购入库、外协入库、退货入库"), nil
	}
	receivingDate, dateErr := timex.ParseOptionalDateStart(req.ReceivingDate)
	if dateErr != nil {
		return createBadRequest("入库" + dateErr.Error()), nil
	}
	if receivingDate == 0 {
		receivingDate = timex.StartOfDayUnix(now)
	}
	if receivingDate > now {
		return createBadRequest("入库日期不能超过当前时间"), nil
	}

	validAnnex, annexErr := validateAnnexSlice(req.Annex)
	if annexErr != nil {
		return createBadRequest(annexErr.Error()), nil
	}

	partner, httpStatus, msg, err := resolveInboundPartner(l.ctx, l.svcCtx, receiptType, req.SupplierId, req.CustomerId)
	if err != nil {
		l.Errorf("校验入库往来单位失败: %v", err)
		return nil, err
	}
	if httpStatus != http.StatusOK {
		return &types.InboundReceiptCreateResponse{Code: httpStatus, Msg: msg}, nil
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

	matIDs := make([]string, 0, len(req.Materials))
	for _, line := range req.Materials {
		if line.Quantity <= 0 || math.IsNaN(line.Quantity) || math.IsInf(line.Quantity, 0) {
			return createBadRequest("实收数量必须大于 0"), nil
		}
		matIDs = append(matIDs, line.MaterialId)
	}
	matMap, matStatus, matMsg, err := fetchMaterialsMap(l.ctx, l.svcCtx, matIDs)
	if err != nil {
		l.Errorf("查询入库物料失败: %v", err)
		return nil, err
	}
	if matStatus != http.StatusOK {
		return &types.InboundReceiptCreateResponse{Code: matStatus, Msg: matMsg}, nil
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
		return nil, fmt.Errorf("校验入库单号冲突: %w", err)
	}
	if count > 0 {
		return createBadRequest("入库单号已占用"), nil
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
		TotalAmount:              0,
		TaxMode:            draftTaxMode,
		TaxableAmountMinor: 0,
		UnpricedLineCount:  len(materials),
		PriceStatus:        code.OutboundPriceStatusUnpriced,
		LedgerStatus:       code.InboundLedgerStatusPending,
		FinanceStatus:      code.InboundFinanceStatusPendingReview,
		ReceivingDate:      receivingDate,
		Materials:          materials,
		Remark:             strings.TrimSpace(req.Remark),
		Annex:              validAnnex,
		CreatorId:          uid,
		CreatorName:        uname,
		CreatedAt:          now,
		UpdatedAt:          now,
	}

	if _, err = l.svcCtx.InboundReceiptModel.InsertOne(l.ctx, &receipt); err != nil {
		if mongo.IsDuplicateKeyError(err) {
			return createBadRequest("入库单号已占用"), nil
		}
		l.Errorf("新增入库单[%s]: %v", receiptCode, err)
		return nil, err
	}

	return &types.InboundReceiptCreateResponse{
		Code: http.StatusOK,
		Msg:  "入库登记成功，已推送至财务待核价队列",
		Data: types.InboundReceiptCreateData{
			Id:   receipt.Id.Hex(),
			Code: receipt.Code,
		},
	}, nil
}
