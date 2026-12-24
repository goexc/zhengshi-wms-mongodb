package outbound

import (
	customerfinance "api/internal/logic/customer/finance"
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

type UpdateDispatchLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewUpdateDispatchLogic(ctx context.Context, svcCtx *svc.ServiceContext) *UpdateDispatchLogic {
	return &UpdateDispatchLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

// UpdateDispatch 修改尚未签收的「已出库」单据（无价格、同步更新开单快照）。
func (l *UpdateDispatchLogic) UpdateDispatch(req *types.OutboundDispatchUpdateRequest) (*types.BaseResponse, error) {
	return runOutboundMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewUpdateDispatchLogic(ctx, l.svcCtx).updateDispatch(req)
	})
}

func (l *UpdateDispatchLogic) updateDispatch(req *types.OutboundDispatchUpdateRequest) (*types.BaseResponse, error) {
	now := time.Now().Unix()
	uid, uname := ctxActor(l.ctx)
	if uid == "" {
		return &types.BaseResponse{Code: http.StatusUnauthorized, Msg: "请登录"}, nil
	}

	orderCode := strings.TrimSpace(req.Code)
	if orderCode == "" {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "出库单号不能为空"}, nil
	}

	orderType := strings.TrimSpace(req.Type)
	if _, ok := fastOutboundCustomerTypes[orderType]; !ok {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "只允许销售出库、样品出库、赠品出库"}, nil
	}
	orderTypeCode := financeCode.OutboundTypeCodeFromLabel(orderType)

	customerOID, err := primitive.ObjectIDFromHex(strings.TrimSpace(req.CustomerId))
	if err != nil || customerOID.IsZero() {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "客户参数错误"}, nil
	}
	if req.DepartureTime < 0 {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "出库日期参数不合法"}, nil
	}
	if req.DepartureTime > now {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "出库时间不能超过当前时间"}, nil
	}
	if len(req.Materials) == 0 {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "发货物料明细不能为空"}, nil
	}

	var order model.OutboundOrder
	if err = l.svcCtx.OutboundOrderModel.FindOne(l.ctx, bson.M{"code": orderCode}).Decode(&order); err != nil {
		if err == mongo.ErrNoDocuments {
			return &types.BaseResponse{Code: http.StatusNotFound, Msg: "出库单不存在"}, nil
		}
		return nil, fmt.Errorf("查询出库单[%s]: %w", orderCode, err)
	}
	if order.Status != financeCode.OutboundStatusDispatched {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "仅待签收（已出库）单据允许修改开单内容"}, nil
	}
	if req.RevisionNo > 0 && req.RevisionNo != order.RevisionNo {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "出库单已被他人修改，请刷新后重试"}, nil
	}
	if order.InventoryDeducted {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "该历史出库单已关联旧库存扣减，不可直接修改"}, nil
	}
	departureTime, timeErrMsg := resolveUpdateDispatchDepartureTime(req.DepartureTime, order.DepartureTime, now)
	if timeErrMsg != "" {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: timeErrMsg}, nil
	}

	oldCur, err := l.svcCtx.OutboundMaterialModel.Find(l.ctx, bson.M{"order_code": order.Code})
	if err != nil {
		return nil, fmt.Errorf("查询原发货物料: %w", err)
	}
	defer oldCur.Close(l.ctx)
	var oldMaterials []model.OutboundOrderMaterial
	if err = oldCur.All(l.ctx, &oldMaterials); err != nil {
		return nil, fmt.Errorf("解析原发货物料: %w", err)
	}
	for _, m := range oldMaterials {
		if len(m.Inventorys) > 0 {
			return &types.BaseResponse{Code: http.StatusConflict, Msg: "该历史出库单关联旧库存批次，不可直接修改"}, nil
		}
	}

	var customer model.Customer
	if err = l.svcCtx.CustomerModel.FindOne(l.ctx, bson.M{
		"_id":        customerOID,
		"is_deleted": bson.M{"$ne": true},
		"status":     bson.M{"$ne": "删除"},
	}).Decode(&customer); err != nil {
		if err == mongo.ErrNoDocuments {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "客户不存在或已删除"}, nil
		}
		return nil, fmt.Errorf("查询客户: %w", err)
	}

	seenMat := make(map[string]struct{}, len(req.Materials))
	matOIDs := make([]primitive.ObjectID, 0, len(req.Materials))
	for _, line := range req.Materials {
		mid := strings.TrimSpace(line.MaterialId)
		oid, oidErr := primitive.ObjectIDFromHex(mid)
		if oidErr != nil || oid.IsZero() {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "物料参数错误"}, nil
		}
		if _, dup := seenMat[mid]; dup {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "出库物料不允许重复"}, nil
		}
		seenMat[mid] = struct{}{}
		if line.Quantity <= 0 || math.IsNaN(line.Quantity) || math.IsInf(line.Quantity, 0) {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "发货数量必须大于0"}, nil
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

	customerChanged := order.CustomerId != customer.Id.Hex()
	entitySnap, entityStatus, entityMsg := svc.ResolveDocumentOperatingEntity(
		l.ctx,
		l.svcCtx,
		req.OperatingEntityId,
		customer.OperatingEntityId,
		order.OperatingEntityId,
		order.OperatingEntityName,
		order.OperatingEntityShortName,
		customerChanged,
	)
	if entityStatus != http.StatusOK {
		return &types.BaseResponse{Code: entityStatus, Msg: entityMsg}, nil
	}

	headerTaxMode := financeCode.EffectiveTaxMode(customer.DefaultTaxMode)
	materialDocs := make([]model.OutboundOrderMaterial, 0, len(req.Materials))
	materialIfaces := make([]interface{}, 0, len(req.Materials))
	for idx, line := range req.Materials {
		mid := strings.TrimSpace(line.MaterialId)
		m := matMap[mid]
		doc := model.OutboundOrderMaterial{
			Id:                  primitive.NewObjectID(),
			OrderCode:           order.Code,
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

	if _, err = l.svcCtx.OutboundMaterialModel.DeleteMany(l.ctx, bson.M{"order_code": order.Code}); err != nil {
		return nil, fmt.Errorf("清理原开单明细: %w", err)
	}
	if _, err = l.svcCtx.OutboundMaterialModel.InsertMany(l.ctx, materialIfaces); err != nil {
		return nil, fmt.Errorf("写入更新后开单明细: %w", err)
	}

	arStatus := financeCode.OutboundARStatusNotApplicable
	if financeCode.ShouldCreateReceivable(orderTypeCode) {
		arStatus = financeCode.OutboundARStatusPending
	}
	nextRev := order.RevisionNo + 1

	updateRes, err := l.svcCtx.OutboundOrderModel.UpdateOne(l.ctx, outboundStateFilter(order), bson.M{
		"$set": bson.M{
			"type":                 orderType,
			"type_code":            orderTypeCode,
			"customer_id":                 customer.Id.Hex(),
			"customer_name":               customer.Name,
			"operating_entity_id":         entitySnap.Id,
			"operating_entity_name":       entitySnap.Name,
			"operating_entity_short_name": entitySnap.ShortName,
			"departure_time":              departureTime,
			"tax_mode":             headerTaxMode,
			"total_amount":         float64(0),
			"taxable_amount_minor": int64(0),
			"unpriced_line_count":  len(materialDocs),
			"price_status":         financeCode.OutboundPriceStatusUnpriced,
			"ar_status":            arStatus,
			"finance_status":       financeCode.OutboundFinanceStatusPendingReview,
			"dispatch_materials":   snapshots,
			"delivery_changed":     false,
			"delivery_has_mark":    false,
			"delivery_remark":      "",
			"reject_reason":        "",
			"remark":               strings.TrimSpace(req.Remark),
			"revision_no":          nextRev,
			"updated_at":           now,
		},
	})
	if err != nil {
		return nil, fmt.Errorf("更新极速开单单据: %w", err)
	}
	if updateRes.MatchedCount != 1 {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "出库单已被他人修改，请刷新后重试"}, nil
	}

	if err = customerfinance.WriteRevisionLog(l.ctx, l.svcCtx, model.OrderRevisionLog{
		DocType:      financeCode.RevisionDocOutbound,
		DocId:        order.Id.Hex(),
		DocCode:      order.Code,
		Action:       financeCode.RevisionActionDispatch,
		RevisionNo:   nextRev,
		Reason:       "修改未签收送货单",
		Before:       bson.M{"customer_id": order.CustomerId, "operating_entity_id": order.OperatingEntityId, "operating_entity_name": order.OperatingEntityName, "type": order.Type, "materials": order.DispatchMaterials},
		After:        bson.M{"customer_id": customer.Id.Hex(), "operating_entity_id": entitySnap.Id, "operating_entity_name": entitySnap.Name, "type": orderType, "materials": snapshots},
		Operator:     uid,
		OperatorName: uname,
		CreatedAt:    now,
	}); err != nil {
		return nil, fmt.Errorf("写入开单修改日志: %w", err)
	}

	return &types.BaseResponse{Code: http.StatusOK, Msg: "修改成功"}, nil
}
