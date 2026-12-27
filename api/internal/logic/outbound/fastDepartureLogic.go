package outbound

import (
	customerfinance "api/internal/logic/customer/finance"
	materialdelivery "api/internal/logic/material/delivery"
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/attachmentx"
	financeCode "api/pkg/code"
	"api/pkg/timex"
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
	"go.mongodb.org/mongo-driver/mongo/options"
)

var fastOutboundCustomerTypes = map[string]struct{}{
	"销售出库": {},
	"样品出库": {},
	"赠品出库": {},
}

type FastDepartureLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

// 极速出库（已与库存彻底解耦，不查库存、不扣库存、不伪造自动补入库单）
func NewFastDepartureLogic(ctx context.Context, svcCtx *svc.ServiceContext) *FastDepartureLogic {
	return &FastDepartureLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

// fastDepartureLine 是一条已校验的出库物料，保持请求中的顺序。
type fastDepartureLine struct {
	MaterialId string
	ObjectId   primitive.ObjectID
	Index      int
	Price      float64
	Quantity   float64
	TaxMode    string // 留空则继承表头/客户默认计税方式
}

// fastDepartureInput 是事务外完成的纯参数校验结果；事务重试时复用，不包含任何数据库读取结果。
type fastDepartureInput struct {
	Code             string
	OutboundType     string
	OutboundTypeCode string
	CustomerId       primitive.ObjectID
	TaxMode          string // 留空则继承客户默认计税方式
	Uid              string
	Name             string
	Now              int64
	PickingTime      int64
	PackingTime      int64
	WeighingTime     int64
	DepartureTime     int64
	ReceiptTime       int64
	OperatingEntityId string
	Annex             []string
	Remark           string
	Lines            []fastDepartureLine
}

// FastDeparture 一步完成建单、签收、首次交付和应收（不触碰库存）。
func (l *FastDepartureLogic) FastDeparture(req *types.FastOutboundRequest) (*types.BaseResponse, error) {
	input, rejected := l.prepareFastDeparture(req)
	if rejected != nil {
		return rejected, nil
	}
	return runOutboundMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewFastDepartureLogic(ctx, l.svcCtx).fastDeparture(input)
	})
}

func fastBadRequest(msg string) *types.BaseResponse {
	return &types.BaseResponse{Code: http.StatusBadRequest, Msg: msg}
}

func (l *FastDepartureLogic) prepareFastDeparture(req *types.FastOutboundRequest) (fastDepartureInput, *types.BaseResponse) {
	now := time.Now().Unix()
	uid, _ := l.ctx.Value("uid").(string)
	name, _ := l.ctx.Value("name").(string)
	if uid == "" {
		return fastDepartureInput{}, &types.BaseResponse{Code: http.StatusUnauthorized, Msg: "请登录"}
	}

	headerTaxMode := strings.TrimSpace(req.TaxMode)
	if headerTaxMode != "" {
		if normalized, ok := financeCode.ParseExplicitTaxMode(headerTaxMode); !ok {
			return fastDepartureInput{}, fastBadRequest("表头计税方式不合法")
		} else {
			headerTaxMode = normalized
		}
	}

	input := fastDepartureInput{
		Code:              strings.TrimSpace(req.Code),
		OutboundType:      strings.TrimSpace(req.Type),
		TaxMode:           headerTaxMode,
		OperatingEntityId: strings.TrimSpace(req.OperatingEntityId),
		Uid:               uid,
		Name:              name,
		Now:               now,
		Remark:            strings.TrimSpace(req.Remark),
	}
	if len(req.Annex) > 0 {
		validAnnex, annexErr := attachmentx.ValidateReferences(req.Annex)
		if annexErr != nil {
			return input, fastBadRequest(annexErr.Error())
		}
		input.Annex = validAnnex
	}
	input.OutboundTypeCode = financeCode.OutboundTypeCodeFromLabel(input.OutboundType)

	if input.Code == "" {
		return input, fastBadRequest("出库单号不能为空")
	}
	if _, ok := fastOutboundCustomerTypes[input.OutboundType]; !ok {
		return input, fastBadRequest("极速出库只允许销售出库、样品出库、赠品出库")
	}

	customerId, err := primitive.ObjectIDFromHex(strings.TrimSpace(req.CustomerId))
	if err != nil {
		return input, fastBadRequest("客户参数错误")
	}
	input.CustomerId = customerId

	parseOptionalFastDate := func(raw, label string) (int64, *types.BaseResponse) {
		ts, parseErr := timex.ParseOptionalDateStart(raw)
		if parseErr != nil {
			return 0, fastBadRequest(fmt.Sprintf("%s格式错误，请使用YYYY-MM-DD", label))
		}
		if ts > now {
			return 0, fastBadRequest(fmt.Sprintf("%s不能超过当前时间", label))
		}
		return ts, nil
	}

	todayStart := timex.StartOfDayUnix(now)
	departureTime, badResp := parseOptionalFastDate(req.DepartureTime, "出库日期")
	if badResp != nil {
		return input, badResp
	}
	if departureTime == 0 {
		departureTime = todayStart
	}
	pickingTime, badResp := parseOptionalFastDate(req.PickingTime, "拣货日期")
	if badResp != nil {
		return input, badResp
	}
	if pickingTime == 0 {
		pickingTime = departureTime
	}
	packingTime, badResp := parseOptionalFastDate(req.PackingTime, "打包日期")
	if badResp != nil {
		return input, badResp
	}
	weighingTime, badResp := parseOptionalFastDate(req.WeighingTime, "称重日期")
	if badResp != nil {
		return input, badResp
	}
	receiptTime, badResp := parseOptionalFastDate(req.ReceiptTime, "签收日期")
	if badResp != nil {
		return input, badResp
	}
	if receiptTime == 0 {
		receiptTime = todayStart
	}

	input.DepartureTime = departureTime
	input.PickingTime = pickingTime
	input.PackingTime = packingTime
	input.WeighingTime = weighingTime
	input.ReceiptTime = receiptTime

	type timePoint struct {
		label string
		value int64
	}
	timeChain := []timePoint{{label: "拣货日期", value: input.PickingTime}}
	if input.PackingTime > 0 {
		timeChain = append(timeChain, timePoint{label: "打包日期", value: input.PackingTime})
	}
	if input.WeighingTime > 0 {
		timeChain = append(timeChain, timePoint{label: "称重日期", value: input.WeighingTime})
	}
	timeChain = append(timeChain,
		timePoint{label: "出库日期", value: input.DepartureTime},
		timePoint{label: "签收日期", value: input.ReceiptTime},
	)
	for index := 1; index < len(timeChain); index++ {
		if timeChain[index].value < timeChain[index-1].value {
			return input, fastBadRequest(fmt.Sprintf("%s不能早于%s", timeChain[index].label, timeChain[index-1].label))
		}
	}

	if len(req.Materials) == 0 {
		return input, fastBadRequest("请选择出库物料")
	}
	seen := make(map[string]struct{}, len(req.Materials))
	for index, one := range req.Materials {
		materialId := strings.TrimSpace(one.MaterialId)
		objectId, idErr := primitive.ObjectIDFromHex(materialId)
		if idErr != nil {
			return input, fastBadRequest("物料参数错误")
		}
		if _, duplicate := seen[materialId]; duplicate {
			return input, fastBadRequest("出库物料不允许重复")
		}
		seen[materialId] = struct{}{}
		if one.Quantity <= 0 || math.IsNaN(one.Quantity) || math.IsInf(one.Quantity, 0) {
			return input, fastBadRequest("出库数量必须大于0")
		}
		if one.Price < 0 || math.IsNaN(one.Price) || math.IsInf(one.Price, 0) {
			return input, fastBadRequest("单价不能小于0")
		}
		lineTaxMode := strings.TrimSpace(one.TaxMode)
		if lineTaxMode != "" {
			normalized, ok := financeCode.ParseExplicitTaxMode(lineTaxMode)
			if !ok {
				return input, fastBadRequest("物料行计税方式不合法")
			}
			lineTaxMode = normalized
		}
		input.Lines = append(input.Lines, fastDepartureLine{
			MaterialId: materialId,
			ObjectId:   objectId,
			Index:      index + 1,
			Price:      one.Price,
			Quantity:   one.Quantity,
			TaxMode:    lineTaxMode,
		})
	}

	return input, nil
}

// fastDeparture 在事务内执行。数据库故障返回 error，由 WithTransaction 判断是否重试；
// 业务拒绝返回非 200 响应，由 runOutboundMutation 回滚并原样返回。
func (l *FastDepartureLogic) fastDeparture(in fastDepartureInput) (*types.BaseResponse, error) {
	code := in.Code
	now := in.Now

	// 1. 出库单号是否冲突
	count, err := l.svcCtx.OutboundOrderModel.CountDocuments(l.ctx, bson.M{"code": code})
	if err != nil {
		return nil, fmt.Errorf("查询出库单号是否冲突: %w", err)
	}
	if count > 0 {
		return fastBadRequest("出库单号已占用"), nil
	}
	referenced, err := materialdelivery.HasOutboundQuoteReference(l.ctx, l.svcCtx, code)
	if err != nil {
		return nil, fmt.Errorf("查询出库单历史报价引用: %w", err)
	}
	if referenced {
		return fastBadRequest("出库单号仍被历史报价引用，不能重复使用"), nil
	}

	// 2. 客户是否存在且未删除
	var customer model.Customer
	err = l.svcCtx.CustomerModel.FindOne(l.ctx, bson.M{
		"_id":        in.CustomerId,
		"is_deleted": bson.M{"$ne": true},
		"status":     bson.M{"$ne": "删除"},
	}).Decode(&customer)
	switch {
	case err == nil:
	case err == mongo.ErrNoDocuments:
		return fastBadRequest("客户不存在"), nil
	default:
		return nil, fmt.Errorf("查询客户: %w", err)
	}

	// 决定表头默认计税方式：请求显式传入优先，否则按客户默认计税方式解析（未设置/混合时阻断静默入账）
	headerTaxMode, taxErrMsg := financeCode.ResolvePricedDocumentTaxMode(
		in.TaxMode,
		customer.DefaultTaxMode,
		financeCode.ShouldCreateReceivable(in.OutboundTypeCode),
	)
	if taxErrMsg != "" {
		return fastBadRequest(taxErrMsg), nil
	}

	entitySnap, entityStatus, entityMsg := svc.ResolveDocumentOperatingEntity(
		l.ctx,
		l.svcCtx,
		in.OperatingEntityId,
		customer.OperatingEntityId,
		"",
		"",
		"",
		false,
	)
	if entityStatus != http.StatusOK {
		return &types.BaseResponse{Code: entityStatus, Msg: entityMsg}, nil
	}

	// 3. 物料信息
	materialIds := make([]primitive.ObjectID, 0, len(in.Lines))
	for _, line := range in.Lines {
		materialIds = append(materialIds, line.ObjectId)
	}
	cur, err := l.svcCtx.MaterialModel.Find(l.ctx, bson.M{"_id": bson.M{"$in": materialIds}})
	if err != nil {
		return nil, fmt.Errorf("查询物料: %w", err)
	}
	defer cur.Close(l.ctx)
	var ms []model.Material
	if err = cur.All(l.ctx, &ms); err != nil {
		return nil, fmt.Errorf("解析物料: %w", err)
	}
	materialsMap := make(map[string]model.Material, len(ms))
	for _, m := range ms {
		materialsMap[m.Id.Hex()] = m
	}
	if len(materialsMap) != len(in.Lines) {
		return fastBadRequest("部分物料不存在"), nil
	}

	// 4. 构造出库物料明细（不关联、不扣减任何库存批次）
	outboundMaterials := make([]interface{}, 0, len(in.Lines))
	outboundMaterialDocs := make([]model.OutboundOrderMaterial, 0, len(in.Lines))
	var totalAmount decimal.Decimal
	var taxableAmountMinor int64
	unpricedCount := 0
	for _, line := range in.Lines {
		material := materialsMap[line.MaterialId]
		if line.Price <= 0 {
			unpricedCount++
		}
		lineTaxMode := line.TaxMode
		if lineTaxMode == "" {
			lineTaxMode = headerTaxMode
		}
		billableMinor := financeCode.BillableLineAmountMinor(lineTaxMode, line.Quantity, line.Price)
		taxableAmountMinor += billableMinor
		totalAmount = decimal.NewFromFloat(line.Quantity).Mul(decimal.NewFromFloat(line.Price)).Add(totalAmount)

		outboundMaterial := model.OutboundOrderMaterial{
			OrderCode:           code,
			MaterialId:          material.Id.Hex(),
			Index:               line.Index,
			Price:               line.Price,
			TaxMode:             lineTaxMode,
			BillableAmountMinor: billableMinor,
			Name:                material.Name,
			Model:               material.Model,
			Specification:       material.Specification,
			Quantity:            line.Quantity,
			Unit:                material.Unit,
			Inventorys:          []model.OutboundMaterialInventory{},
		}
		outboundMaterialDocs = append(outboundMaterialDocs, outboundMaterial)
		outboundMaterials = append(outboundMaterials, outboundMaterial)
	}

	// 5. 出库单（直接为已签收，未扣减库存）
	mergedAnnex := mergeNonEmptyAnnex("", in.Annex)
	outboundOrder := model.OutboundOrder{
		Id:                 primitive.NewObjectID(),
		Status:             financeCode.OutboundStatusSigned,
		IsPack:             boolToInt(in.PackingTime > 0),
		IsWeigh:            boolToInt(in.WeighingTime > 0),
		Type:               in.OutboundType,
		TypeCode:           in.OutboundTypeCode,
		Code:                     code,
		CustomerId:               customer.Id.Hex(),
		CustomerName:             customer.Name,
		OperatingEntityId:        entitySnap.Id,
		OperatingEntityName:      entitySnap.Name,
		OperatingEntityShortName: entitySnap.ShortName,
		TotalAmount:              totalAmount.InexactFloat64(),
		TaxMode:            headerTaxMode,
		TaxableAmountMinor: taxableAmountMinor,
		UnpricedLineCount:  unpricedCount,
		InventoryDeducted:  false,
		PriceStatus:        financeCode.OutboundPriceStatusFullyPriced,
		ArStatus:           financeCode.OutboundARStatusNotApplicable,
		FinanceStatus:      financeCode.OutboundFinanceStatusApproved,
		ApprovedAt:         now,
		ApprovedBy:         in.Name,
		Annex:              mergedAnnex,
		Remark:             in.Remark,
		CreatorId:          in.Uid,
		CreatorName:        in.Name,
		ConfirmTime:        in.PickingTime,
		PickingTime:        in.PickingTime,
		PackingTime:        in.PackingTime,
		WeighingTime:       in.WeighingTime,
		DepartureTime:      in.DepartureTime,
		ReceiptTime:        in.ReceiptTime,
		CreatedAt:          now,
		UpdatedAt:          now,
	}
	switch {
	case unpricedCount == len(in.Lines):
		outboundOrder.PriceStatus = financeCode.OutboundPriceStatusUnpriced
	case unpricedCount > 0:
		outboundOrder.PriceStatus = financeCode.OutboundPriceStatusPartialPriced
	default:
		outboundOrder.PriceStatus = financeCode.OutboundPriceStatusFullyPriced
	}
	if financeCode.ShouldCreateReceivable(in.OutboundTypeCode) {
		outboundOrder.ArStatus = financeCode.OutboundARStatusPending
	}

	if _, err = l.svcCtx.OutboundOrderModel.InsertOne(l.ctx, &outboundOrder); err != nil {
		if mongo.IsDuplicateKeyError(err) {
			return fastBadRequest("出库单号已占用"), nil
		}
		return nil, fmt.Errorf("新增出库单: %w", err)
	}
	if _, err = l.svcCtx.OutboundMaterialModel.InsertMany(l.ctx, outboundMaterials); err != nil {
		return nil, fmt.Errorf("新增出库单物料: %w", err)
	}

	if err = materialdelivery.SyncCustomerMaterialDeliveries(l.ctx, l.svcCtx, outboundOrder, outboundMaterialDocs); err != nil {
		return nil, fmt.Errorf("极速出库[%s]维护客户物料首次交付记录: %w", code, err)
	}

	// 6. 物料价格历史
	for _, line := range in.Lines {
		if line.Price <= 0 {
			continue
		}
		update := bson.M{
			"$set": bson.M{
				"material":              line.MaterialId,
				"customer_id":           customer.Id.Hex(),
				"customer_name":         customer.Name,
				"price":                 line.Price,
				"creator":               in.Uid,
				"creator_name":          in.Name,
				"source_type":           financeCode.MaterialPriceSourceOutbound,
				"source_quote_id":       "",
				"source_delivery_id":    "",
				"source_valid":          true,
				"source_invalid_reason": "",
			},
			// 复用已有价格时保留首次创建时间，避免旧价被重新排到最新。
			"$setOnInsert": bson.M{"created_at": now},
		}
		if _, err = l.svcCtx.MaterialPriceModel.UpdateOne(
			l.ctx,
			bson.M{"material": line.MaterialId, "customer_id": customer.Id.Hex(), "price": line.Price},
			update,
			options.Update().SetUpsert(true),
		); err != nil {
			return nil, fmt.Errorf("记录物料价格: %w", err)
		}
	}

	// 7. 应收（含税、未税均全量纳入应收）
	if financeCode.ShouldCreateReceivable(in.OutboundTypeCode) && outboundOrder.PriceStatus == financeCode.OutboundPriceStatusFullyPriced {
		if _, err = customerfinance.PostTransaction(l.ctx, l.svcCtx, customerfinance.PostTransactionRequest{
			TransactionType: financeCode.TransactionTypeOutboundAR,
			Status:          financeCode.TransactionStatusConfirmed,
			Code:            financeCode.NextCustomerTransactionCode(),
			OrderCode:       code,
			SourceType:      financeCode.SourceTypeOutboundOrder,
			SourceId:        outboundOrder.Id.Hex(),
			SourceCode:      code,
			IdempotencyKey:  financeCode.IdempotencyKey(financeCode.TransactionTypeOutboundAR, outboundOrder.Id.Hex()),
			CustomerId:      customer.Id.Hex(),
			CustomerName:    customer.Name,
			Amount:          totalAmount.InexactFloat64(),
			Annex:           mergedAnnex,
			Remark:          "极速签收自动入账",
			Time:            in.ReceiptTime,
			Creator:         in.Uid,
			CreatorName:     in.Name,
			CreatedAt:       now,
		}); err != nil {
			if msg, isBusiness := customerfinance.IsBusinessError(err); isBusiness {
				return fastBadRequest(msg), nil
			}
			return nil, fmt.Errorf("生成客户交易流水: %w", err)
		}

		if _, err = l.svcCtx.OutboundOrderModel.UpdateByID(l.ctx, outboundOrder.Id, bson.M{"$set": bson.M{"ar_status": financeCode.OutboundARStatusPosted}}); err != nil {
			return nil, fmt.Errorf("更新出库单应收状态: %w", err)
		}
	}

	return &types.BaseResponse{Code: http.StatusOK, Msg: "极速签收成功"}, nil
}

func boolToInt(v bool) int {
	if v {
		return 1
	}
	return 0
}
