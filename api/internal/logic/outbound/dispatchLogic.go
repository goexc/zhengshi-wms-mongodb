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

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
)

type DispatchLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewDispatchLogic(ctx context.Context, svcCtx *svc.ServiceContext) *DispatchLogic {
	return &DispatchLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

// Dispatch 仓库「极速开单」：一步创建已出库（待签收）无价送货单，保存开单快照，不扣库存、不记应收。
func (l *DispatchLogic) Dispatch(req *types.OutboundDispatchRequest) (*types.OutboundDispatchResponse, error) {
	return runOutboundDispatchMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.OutboundDispatchResponse, error) {
		return NewDispatchLogic(ctx, l.svcCtx).dispatch(req)
	})
}

func dispatchBadRequest(msg string) *types.OutboundDispatchResponse {
	return &types.OutboundDispatchResponse{Code: http.StatusBadRequest, Msg: msg}
}

func (l *DispatchLogic) dispatch(req *types.OutboundDispatchRequest) (*types.OutboundDispatchResponse, error) {
	now := time.Now().Unix()
	uid, uname := ctxActor(l.ctx)
	if uid == "" {
		return &types.OutboundDispatchResponse{Code: http.StatusUnauthorized, Msg: "请登录"}, nil
	}

	orderType := strings.TrimSpace(req.Type)
	if _, ok := fastOutboundCustomerTypes[orderType]; !ok {
		return dispatchBadRequest("极速开单只允许销售出库、样品出库、赠品出库"), nil
	}
	orderTypeCode := financeCode.OutboundTypeCodeFromLabel(orderType)

	customerOID, err := primitive.ObjectIDFromHex(strings.TrimSpace(req.CustomerId))
	if err != nil || customerOID.IsZero() {
		return dispatchBadRequest("客户参数错误"), nil
	}

	departureTime, timeErrMsg := resolveDispatchDepartureTime(req.DepartureTime, now)
	if timeErrMsg != "" {
		return dispatchBadRequest(timeErrMsg), nil
	}

	if len(req.Materials) == 0 {
		return dispatchBadRequest("请添加至少一项发货物料"), nil
	}
	seenMat := make(map[string]struct{}, len(req.Materials))
	matOIDs := make([]primitive.ObjectID, 0, len(req.Materials))
	for _, line := range req.Materials {
		mid := strings.TrimSpace(line.MaterialId)
		oid, oidErr := primitive.ObjectIDFromHex(mid)
		if oidErr != nil || oid.IsZero() {
			return dispatchBadRequest("物料参数错误"), nil
		}
		if _, dup := seenMat[mid]; dup {
			return dispatchBadRequest("同一出库单不允许重复添加相同物料"), nil
		}
		seenMat[mid] = struct{}{}
		if line.Quantity <= 0 || math.IsNaN(line.Quantity) || math.IsInf(line.Quantity, 0) {
			return dispatchBadRequest("发货数量必须大于0"), nil
		}
		matOIDs = append(matOIDs, oid)
	}

	// 1. 确定出库单号（留空时自动生成 D-YYYYMMDD-001）
	orderCode := strings.TrimSpace(req.Code)
	if orderCode == "" {
		orderCode, err = nextDispatchOrderCode(l.ctx, l.svcCtx, departureTime)
		if err != nil {
			return nil, fmt.Errorf("生成极速开单单号: %w", err)
		}
	}

	count, err := l.svcCtx.OutboundOrderModel.CountDocuments(l.ctx, bson.M{"code": orderCode})
	if err != nil {
		return nil, fmt.Errorf("校验出库单号冲突: %w", err)
	}
	if count > 0 {
		return dispatchBadRequest("出库单号已占用"), nil
	}
	referenced, err := materialdelivery.HasOutboundQuoteReference(l.ctx, l.svcCtx, orderCode)
	if err != nil {
		return nil, fmt.Errorf("校验出库单历史报价引用: %w", err)
	}
	if referenced {
		return dispatchBadRequest("出库单号仍被历史报价引用，不能重复使用"), nil
	}

	// 2. 查询客户
	var customer model.Customer
	err = l.svcCtx.CustomerModel.FindOne(l.ctx, bson.M{
		"_id":        customerOID,
		"is_deleted": bson.M{"$ne": true},
		"status":     bson.M{"$ne": "删除"},
	}).Decode(&customer)
	if err != nil {
		if err == mongo.ErrNoDocuments {
			return dispatchBadRequest("客户不存在或已删除"), nil
		}
		return nil, fmt.Errorf("查询客户: %w", err)
	}

	// 3. 查询物料档案
	cur, err := l.svcCtx.MaterialModel.Find(l.ctx, bson.M{"_id": bson.M{"$in": matOIDs}})
	if err != nil {
		return nil, fmt.Errorf("查询物料: %w", err)
	}
	defer cur.Close(l.ctx)
	var matList []model.Material
	if err = cur.All(l.ctx, &matList); err != nil {
		return nil, fmt.Errorf("解析物料: %w", err)
	}
	matMap := make(map[string]model.Material, len(matList))
	for _, m := range matList {
		matMap[m.Id.Hex()] = m
	}
	if len(matMap) != len(req.Materials) {
		return dispatchBadRequest("部分物料不存在"), nil
	}

	// 3.5 校验并固化我方交易主体快照
	entitySnap, entityStatus, entityMsg := svc.ResolveDocumentOperatingEntity(
		l.ctx,
		l.svcCtx,
		req.OperatingEntityId,
		customer.OperatingEntityId,
		"",
		"",
		"",
		false,
	)
	if entityStatus != http.StatusOK {
		return &types.OutboundDispatchResponse{Code: entityStatus, Msg: entityMsg}, nil
	}

	// 4. 构造无价明细与开单快照
	headerTaxMode := financeCode.ResolveDraftDocumentTaxMode(customer.DefaultTaxMode)
	materialDocs := make([]model.OutboundOrderMaterial, 0, len(req.Materials))
	materialIfaces := make([]interface{}, 0, len(req.Materials))
	for idx, line := range req.Materials {
		mid := strings.TrimSpace(line.MaterialId)
		m := matMap[mid]
		doc := model.OutboundOrderMaterial{
			Id:                  primitive.NewObjectID(),
			OrderCode:           orderCode,
			MaterialId:          mid,
			Index:               idx + 1,
			Name:                m.Name,
			Model:               m.Model,
			Specification:       m.Specification,
			Price:               0,
			TaxMode:             headerTaxMode,
			BillableAmountMinor: 0,
			Quantity:            line.Quantity,
			Unit:                m.Unit,
			Inventorys:          []model.OutboundMaterialInventory{},
		}
		materialDocs = append(materialDocs, doc)
		materialIfaces = append(materialIfaces, doc)
	}
	snapshots := buildDispatchSnapshots(materialDocs)

	arStatus := financeCode.OutboundARStatusNotApplicable
	if financeCode.ShouldCreateReceivable(orderTypeCode) {
		arStatus = financeCode.OutboundARStatusPending
	}

	order := model.OutboundOrder{
		Id:                 primitive.NewObjectID(),
		Status:             financeCode.OutboundStatusDispatched,
		Type:               orderType,
		TypeCode:           orderTypeCode,
		Code:                     orderCode,
		CustomerId:               customer.Id.Hex(),
		CustomerName:             customer.Name,
		OperatingEntityId:        entitySnap.Id,
		OperatingEntityName:      entitySnap.Name,
		OperatingEntityShortName: entitySnap.ShortName,
		TotalAmount:              0,
		TaxMode:            headerTaxMode,
		TaxableAmountMinor: 0,
		UnpricedLineCount:  len(materialDocs),
		InventoryDeducted:  false,
		PriceStatus:        financeCode.OutboundPriceStatusUnpriced,
		ArStatus:           arStatus,
		FinanceStatus:      financeCode.OutboundFinanceStatusPendingReview,
		RevisionNo:         0,
		DispatchMaterials:  snapshots,
		Remark:             strings.TrimSpace(req.Remark),
		CreatorId:          uid,
		CreatorName:        uname,
		DepartureTime:      departureTime,
		CreatedAt:          now,
		UpdatedAt:          now,
	}

	if _, err = l.svcCtx.OutboundOrderModel.InsertOne(l.ctx, &order); err != nil {
		return nil, fmt.Errorf("写入极速开单出库单: %w", err)
	}
	if _, err = l.svcCtx.OutboundMaterialModel.InsertMany(l.ctx, materialIfaces); err != nil {
		return nil, fmt.Errorf("写入极速开单明细: %w", err)
	}

	if err = customerfinance.WriteRevisionLog(l.ctx, l.svcCtx, model.OrderRevisionLog{
		DocType:      financeCode.RevisionDocOutbound,
		DocId:        order.Id.Hex(),
		DocCode:      order.Code,
		Action:       financeCode.RevisionActionDispatch,
		RevisionNo:   order.RevisionNo,
		Reason:       "仓库极速开单",
		After:        bson.M{"customer_id": order.CustomerId, "customer_name": order.CustomerName, "operating_entity_id": order.OperatingEntityId, "operating_entity_name": order.OperatingEntityName, "type": order.Type, "materials": snapshots},
		Operator:     uid,
		OperatorName: uname,
		CreatedAt:    now,
	}); err != nil {
		return nil, fmt.Errorf("写入开单审计日志: %w", err)
	}

	return &types.OutboundDispatchResponse{
		Code: http.StatusOK,
		Msg:  "极速开单成功",
		Data: types.OutboundDispatchData{
			Id:   order.Id.Hex(),
			Code: order.Code,
		},
	}, nil
}
