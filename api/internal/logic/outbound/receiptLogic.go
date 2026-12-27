package outbound

import (
	customerfinance "api/internal/logic/customer/finance"
	materialdelivery "api/internal/logic/material/delivery"
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/attachmentx"
	financeCode "api/pkg/code"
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

type ReceiptLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewReceiptLogic(ctx context.Context, svcCtx *svc.ServiceContext) *ReceiptLogic {
	return &ReceiptLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *ReceiptLogic) Receipt(req *types.OutboundOrderReceiptRequest) (resp *types.BaseResponse, err error) {
	return runOutboundMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewReceiptLogic(ctx, l.svcCtx).receipt(req)
	})
}

func (l *ReceiptLogic) receipt(req *types.OutboundOrderReceiptRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	// 1. 查询出库单
	orderCode := strings.TrimSpace(req.Code)
	singleRes := l.svcCtx.OutboundOrderModel.FindOne(l.ctx, bson.M{"code": orderCode})
	switch singleRes.Err() {
	case nil:
	case mongo.ErrNoDocuments:
		resp.Code = http.StatusBadRequest
		resp.Msg = "出库单不存在"
		return resp, nil
	default:
		l.Errorf("查询出库单[%s]: %v", orderCode, singleRes.Err())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}

	var order model.OutboundOrder
	if err = singleRes.Decode(&order); err != nil {
		l.Errorf("解析出库单[%s]: %v", orderCode, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	// 1.2 出库单状态必须是“已出库”
	if order.Status != financeCode.OutboundStatusDispatched {
		if order.Status == financeCode.OutboundStatusSigned {
			resp.Code = http.StatusBadRequest
			resp.Msg = "不能重复签收"
		} else {
			resp.Code = http.StatusBadRequest
			resp.Msg = fmt.Sprintf("%s出库单无法签收", order.Status)
		}
		return resp, nil
	}
	if req.RevisionNo > 0 && req.RevisionNo != order.RevisionNo {
		resp.Code = http.StatusConflict
		resp.Msg = "出库单已被他人修改，请刷新后重试"
		return resp, nil
	}

	// 1.3 签收时间校验
	now := time.Now().Unix()
	if req.ReceiptTime <= 0 || req.ReceiptTime > now {
		resp.Code = http.StatusBadRequest
		resp.Msg = "出库单签收时间不合法或超过当前时间"
		return resp, nil
	}

	// 1.4 校验回单附件格式（允许为空以兼容无图例外或旧调用）
	validAnnex := make([]string, 0, len(req.Annex))
	if len(req.Annex) > 0 {
		cleaned, annexErr := attachmentx.ValidateReferences(req.Annex)
		if annexErr != nil {
			resp.Code = http.StatusBadRequest
			resp.Msg = annexErr.Error()
			return resp, nil
		}
		validAnnex = cleaned
	}

	// 2. 读取原出库明细
	cur, err := l.svcCtx.OutboundMaterialModel.Find(l.ctx, bson.M{"order_code": orderCode})
	if err != nil {
		l.Errorf("检索出库单[%s]物料列表: %v", orderCode, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	defer cur.Close(l.ctx)

	var oldMaterials []model.OutboundOrderMaterial
	if err = cur.All(l.ctx, &oldMaterials); err != nil {
		l.Errorf("解析出库单[%s]物料列表: %v", orderCode, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	// 若历史老单没有开单快照，以签收前明细作为基准
	baselineSnapshots := order.DispatchMaterials
	if len(baselineSnapshots) == 0 {
		baselineSnapshots = buildDispatchSnapshots(oldMaterials)
	}

	// 3. 若签收时传入了现场调整后的实交物料明细，校验并替换明细
	materials := oldMaterials
	if len(req.Materials) > 0 {
		if order.InventoryDeducted {
			resp.Code = http.StatusConflict
			resp.Msg = "历史扣库存单据不支持签收时直接修改明细"
			return resp, nil
		}
		for _, m := range oldMaterials {
			if len(m.Inventorys) > 0 {
				resp.Code = http.StatusConflict
				resp.Msg = "历史库存批次单据不支持签收时直接修改明细"
				return resp, nil
			}
		}

		oldByID := make(map[string]model.OutboundOrderMaterial, len(oldMaterials))
		for _, m := range oldMaterials {
			oldByID[m.MaterialId] = m
		}

		seenMat := make(map[string]struct{}, len(req.Materials))
		matOIDs := make([]primitive.ObjectID, 0, len(req.Materials))
		for _, line := range req.Materials {
			mid := strings.TrimSpace(line.MaterialId)
			oid, oidErr := primitive.ObjectIDFromHex(mid)
			if oidErr != nil || oid.IsZero() {
				resp.Code = http.StatusBadRequest
				resp.Msg = "实交物料参数错误"
				return resp, nil
			}
			if _, dup := seenMat[mid]; dup {
				resp.Code = http.StatusBadRequest
				resp.Msg = "实交物料不允许重复"
				return resp, nil
			}
			seenMat[mid] = struct{}{}
			if line.Quantity <= 0 || math.IsNaN(line.Quantity) || math.IsInf(line.Quantity, 0) {
				resp.Code = http.StatusBadRequest
				resp.Msg = "实交数量必须大于0"
				return resp, nil
			}
			matOIDs = append(matOIDs, oid)
		}

		matCur, mErr := l.svcCtx.MaterialModel.Find(l.ctx, bson.M{"_id": bson.M{"$in": matOIDs}})
		if mErr != nil {
			return nil, fmt.Errorf("查询实交物料: %w", mErr)
		}
		defer matCur.Close(l.ctx)
		var matList []model.Material
		if mErr = matCur.All(l.ctx, &matList); mErr != nil {
			return nil, fmt.Errorf("解析实交物料: %w", mErr)
		}
		matMap := make(map[string]model.Material, len(matList))
		for _, m := range matList {
			matMap[m.Id.Hex()] = m
		}
		if len(matMap) != len(req.Materials) {
			resp.Code = http.StatusBadRequest
			resp.Msg = "部分实交物料不存在"
			return resp, nil
		}

		headerTaxMode := strings.TrimSpace(order.TaxMode)
		nextDocs := make([]model.OutboundOrderMaterial, 0, len(req.Materials))
		nextIfaces := make([]interface{}, 0, len(req.Materials))
		for idx, line := range req.Materials {
			mid := strings.TrimSpace(line.MaterialId)
			m := matMap[mid]
			linePrice := float64(0)
			lineTaxMode := headerTaxMode
			if prev, exists := oldByID[mid]; exists {
				linePrice = prev.Price
				if strings.TrimSpace(prev.TaxMode) != "" {
					lineTaxMode = financeCode.EffectiveTaxMode(prev.TaxMode)
				}
			}
			var billableMinor int64
			if lineTaxMode != "" && linePrice > 0 {
				billableMinor = financeCode.BillableLineAmountMinor(lineTaxMode, line.Quantity, linePrice)
			}
			doc := model.OutboundOrderMaterial{
				Id:                  primitive.NewObjectID(),
				OrderCode:           order.Code,
				MaterialId:          mid,
				Index:               idx + 1,
				Name:                m.Name,
				Model:               m.Model,
				Specification:       m.Specification,
				Price:               linePrice,
				TaxMode:             lineTaxMode,
				BillableAmountMinor: billableMinor,
				Quantity:            line.Quantity,
				Unit:                m.Unit,
				Inventorys:          []model.OutboundMaterialInventory{},
			}
			nextDocs = append(nextDocs, doc)
			nextIfaces = append(nextIfaces, doc)
		}

		if _, err = l.svcCtx.OutboundMaterialModel.DeleteMany(l.ctx, bson.M{"order_code": order.Code}); err != nil {
			return nil, fmt.Errorf("清理原出库明细: %w", err)
		}
		if _, err = l.svcCtx.OutboundMaterialModel.InsertMany(l.ctx, nextIfaces); err != nil {
			return nil, fmt.Errorf("写入实交明细: %w", err)
		}
		materials = nextDocs
	}

	// 4. 计算金额与状态
	var amount decimal.Decimal
	var taxableMinor int64
	unpricedCount := 0
	for _, one := range materials {
		if one.Price <= 0 {
			unpricedCount++
		}
		lineTaxMode := one.TaxMode
		if lineTaxMode == "" {
			lineTaxMode = financeCode.EffectiveTaxMode(order.TaxMode)
		}
		taxableMinor += financeCode.BillableLineAmountMinor(lineTaxMode, one.Quantity, one.Price)
		amount = decimal.NewFromFloat(one.Quantity).Mul(decimal.NewFromFloat(one.Price)).Add(amount)
	}
	amount = amount.Add(decimal.NewFromFloat(order.CarrierCost)).Add(decimal.NewFromFloat(order.OtherCost))

	priceStatus := financeCode.OutboundPriceStatusFullyPriced
	switch {
	case len(materials) > 0 && unpricedCount == len(materials):
		priceStatus = financeCode.OutboundPriceStatusUnpriced
	case unpricedCount > 0:
		priceStatus = financeCode.OutboundPriceStatusPartialPriced
	}
	outboundTypeCode := order.TypeCode
	if outboundTypeCode == "" {
		outboundTypeCode = financeCode.OutboundTypeCodeFromLabel(order.Type)
	}
	shouldCreateAR := financeCode.ShouldCreateReceivable(outboundTypeCode)
	deliveryChanged := hasDispatchDiff(baselineSnapshots, materials)

	// 极速开单产生的单据（携带 DispatchMaterials 快照）或任意未完全定价单据，签收后进入待财务核价，不提前记应收；
	// 仅历史已定价且无极速开单快照的旧单保持签收即入应收的兼容语义。
	isDispatchWorkflow := len(order.DispatchMaterials) > 0
	postARNow := !isDispatchWorkflow && shouldCreateAR && priceStatus == financeCode.OutboundPriceStatusFullyPriced

	arStatus := financeCode.OutboundARStatusNotApplicable
	if shouldCreateAR {
		arStatus = financeCode.OutboundARStatusPending
		if postARNow {
			arStatus = financeCode.OutboundARStatusPosted
		}
	}
	financeStatus := financeCode.OutboundFinanceStatusPendingReview
	if !isDispatchWorkflow && priceStatus == financeCode.OutboundPriceStatusFullyPriced {
		financeStatus = financeCode.OutboundFinanceStatusApproved
	}

	mergedAnnex := mergeNonEmptyAnnex(order.Annex, validAnnex)
	uid, uname := ctxActor(l.ctx)
	nextRev := order.RevisionNo + 1

	// 5. 更新出库单：已出库 -> 已签收
	set := bson.M{
		"$set": bson.M{
			"status":               financeCode.OutboundStatusSigned,
			"annex":                mergedAnnex,
			"total_amount":         amount.InexactFloat64(),
			"taxable_amount_minor": taxableMinor,
			"unpriced_line_count":  unpricedCount,
			"type_code":            outboundTypeCode,
			"price_status":         priceStatus,
			"ar_status":            arStatus,
			"finance_status":       financeStatus,
			"delivery_changed":     deliveryChanged,
			"delivery_has_mark":    req.DeliveryHasMark,
			"delivery_remark":      strings.TrimSpace(req.DeliveryRemark),
			"delivered_by":         uname,
			"reject_reason":        "",
			"receipt_time":         req.ReceiptTime,
			"revision_no":          nextRev,
			"updated_at":           now,
		},
	}

	updateRes, err := l.svcCtx.OutboundOrderModel.UpdateOne(l.ctx, outboundStateFilter(order), set)
	if err != nil {
		l.Errorf("更新出库单[%s]状态(已签收): %v", orderCode, err)
		return nil, err
	}
	if updateRes.MatchedCount != 1 {
		resp.Code = http.StatusConflict
		resp.Msg = "出库单状态已变化，请刷新后重试"
		return resp, nil
	}

	// 6. 同步客户物料首次交付记录（让首次发货的新物料立即可发起报价）
	signedOrder := order
	signedOrder.Status = financeCode.OutboundStatusSigned
	signedOrder.TypeCode = outboundTypeCode
	signedOrder.ReceiptTime = req.ReceiptTime
	if signedOrder.DepartureTime <= 0 {
		signedOrder.DepartureTime = req.ReceiptTime
	}
	if err = materialdelivery.SyncCustomerMaterialDeliveries(l.ctx, l.svcCtx, signedOrder, materials); err != nil {
		l.Errorf("签收同步首次交付记录[%s]: %v", order.Code, err)
		return nil, err
	}

	// 7. 仅兼容无极速开单快照的已全定价旧单即时记应收
	if postARNow {
		_, err = customerfinance.PostTransaction(l.ctx, l.svcCtx, customerfinance.PostTransactionRequest{
			TransactionType: financeCode.TransactionTypeOutboundAR,
			Status:          financeCode.TransactionStatusConfirmed,
			Code:            financeCode.NextCustomerTransactionCode(),
			OrderCode:       order.Code,
			SourceType:      financeCode.SourceTypeOutboundOrder,
			SourceId:        order.Id.Hex(),
			SourceCode:      order.Code,
			IdempotencyKey:  financeCode.IdempotencyKey(financeCode.TransactionTypeOutboundAR, order.Id.Hex()),
			CustomerId:      order.CustomerId,
			CustomerName:    order.CustomerName,
			Amount:          amount.InexactFloat64(),
			Annex:           mergedAnnex,
			Time:            req.ReceiptTime,
			Creator:         uid,
			CreatorName:     uname,
			CreatedAt:       now,
		})
		if err != nil {
			l.Errorf("添加客户[%s]订单[%s]应收账款: %v", order.CustomerName, order.Code, err)
			if msg, isBusiness := customerfinance.IsBusinessError(err); isBusiness {
				resp.Code = http.StatusBadRequest
				resp.Msg = msg
				return resp, nil
			}
			return nil, err
		}
	}

	// 8. 审计日志
	reason := "确认签收"
	if deliveryChanged {
		reason = "现场实交变更并签收"
	} else if req.DeliveryHasMark {
		reason = "签收（已标记纸单有涂改）"
	}
	if err = customerfinance.WriteRevisionLog(l.ctx, l.svcCtx, model.OrderRevisionLog{
		DocType:      financeCode.RevisionDocOutbound,
		DocId:        order.Id.Hex(),
		DocCode:      order.Code,
		Action:       financeCode.RevisionActionReceipt,
		RevisionNo:   nextRev,
		Reason:       reason,
		Before:       bson.M{"materials": baselineSnapshots},
		After:        bson.M{"materials": buildDispatchSnapshots(materials), "delivery_changed": deliveryChanged, "delivery_has_mark": req.DeliveryHasMark, "delivery_remark": strings.TrimSpace(req.DeliveryRemark)},
		Operator:     uid,
		OperatorName: uname,
		CreatedAt:    now,
	}); err != nil {
		return nil, fmt.Errorf("写入签收审计日志: %w", err)
	}

	resp.Code = http.StatusOK
	resp.Msg = "签收成功"
	return resp, nil
}
