package outbound

import (
	customerfinance "api/internal/logic/customer/finance"
	materialdelivery "api/internal/logic/material/delivery"
	"api/model"
	financeCode "api/pkg/code"
	"context"
	"fmt"
	"math"
	"net/http"
	"strings"
	"time"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"

	"api/internal/svc"
	"api/internal/types"

	"github.com/shopspring/decimal"
	"github.com/zeromicro/go-zero/core/logx"
)

const (
	fastOutboundCoverTimes = 20
	fastOutboundLotSize    = 10000
	fastOutboundMinInbound = 10000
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

// 极速出库
func NewFastDepartureLogic(ctx context.Context, svcCtx *svc.ServiceContext) *FastDepartureLogic {
	return &FastDepartureLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func fastReplenishQuantity(outboundQuantity float64) float64 {
	target := outboundQuantity * fastOutboundCoverTimes
	if target < fastOutboundMinInbound {
		target = fastOutboundMinInbound
	}

	return math.Ceil(target/fastOutboundLotSize) * fastOutboundLotSize
}

// fastDepartureLine 是一条已校验的出库物料，保持请求中的顺序。
type fastDepartureLine struct {
	MaterialId string
	ObjectId   primitive.ObjectID
	Index      int
	Price      float64
	Quantity   float64
}

// fastDepartureInput 是事务外完成的纯参数校验结果；事务重试时复用，不包含任何数据库读取结果。
type fastDepartureInput struct {
	Code             string
	OutboundType     string
	OutboundTypeCode string
	CustomerId       primitive.ObjectID
	Uid              string
	Name             string
	Now              int64
	PickingTime      int64
	PackingTime      int64
	WeighingTime     int64
	DepartureTime    int64
	ReceiptTime      int64
	Lines            []fastDepartureLine
}

// FastDeparture 一步完成建单、扣库存、签收和应收。
// 所有读取和写入都在会自动重试的同一事务内完成，避免读到的库存在扣减前被其他单据锁定或扣减。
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

	input := fastDepartureInput{
		Code:         strings.TrimSpace(req.Code),
		OutboundType: strings.TrimSpace(req.Type),
		Uid:          uid,
		Name:         name,
		Now:          now,
		PackingTime:  req.PackingTime,
		WeighingTime: req.WeighingTime,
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

	for _, point := range []struct {
		value int64
		label string
	}{
		{req.PickingTime, "拣货时间"}, {req.PackingTime, "打包时间"}, {req.WeighingTime, "称重时间"},
		{req.DepartureTime, "出库时间"}, {req.ReceiptTime, "签收时间"},
	} {
		if point.value > now {
			return input, fastBadRequest(fmt.Sprintf("%s不能超过当前时间", point.label))
		}
	}

	input.DepartureTime = req.DepartureTime
	if input.DepartureTime == 0 {
		input.DepartureTime = now
	}
	input.PickingTime = req.PickingTime
	if input.PickingTime == 0 {
		input.PickingTime = input.DepartureTime
	}
	input.ReceiptTime = req.ReceiptTime
	if input.ReceiptTime == 0 {
		input.ReceiptTime = now
	}

	type timePoint struct {
		label string
		value int64
	}
	timeChain := []timePoint{{label: "拣货时间", value: input.PickingTime}}
	if req.PackingTime > 0 {
		timeChain = append(timeChain, timePoint{label: "打包时间", value: req.PackingTime})
	}
	if req.WeighingTime > 0 {
		timeChain = append(timeChain, timePoint{label: "称重时间", value: req.WeighingTime})
	}
	timeChain = append(timeChain,
		timePoint{label: "出库时间", value: input.DepartureTime},
		timePoint{label: "签收时间", value: input.ReceiptTime},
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
		input.Lines = append(input.Lines, fastDepartureLine{
			MaterialId: materialId,
			ObjectId:   objectId,
			Index:      index + 1,
			Price:      one.Price,
			Quantity:   one.Quantity,
		})
	}

	return input, nil
}

// fastAllocatableQuantity 是批次当前可分配数量：在库量减去已被其他出库单锁定和冻结的数量。
func fastAllocatableQuantity(inv model.Inventory) decimal.Decimal {
	allocatable := decimal.NewFromFloat(inv.AvailableQuantity).
		Sub(decimal.NewFromFloat(inv.LockedQuantity)).
		Sub(decimal.NewFromFloat(inv.FrozenQuantity))
	if allocatable.IsNegative() {
		return decimal.Zero
	}
	return allocatable
}

// allocateFastStock 按传入批次的顺序（先进先出）只从可分配数量中分配，返回分配结果和缺口数量。
func allocateFastStock(inventories []model.Inventory, materialId string, quantity decimal.Decimal) ([]model.OutboundMaterialInventory, decimal.Decimal) {
	remaining := quantity
	allocations := make([]model.OutboundMaterialInventory, 0)
	for _, inv := range inventories {
		if !remaining.IsPositive() {
			break
		}
		if inv.MaterialId != materialId {
			continue
		}
		allocatable := fastAllocatableQuantity(inv)
		if !allocatable.IsPositive() {
			continue
		}
		take := decimal.Min(remaining, allocatable)
		remaining = remaining.Sub(take)
		allocations = append(allocations, model.OutboundMaterialInventory{
			InventoryId:      inv.Id.Hex(),
			ShipmentQuantity: take.InexactFloat64(),
		})
	}
	if remaining.IsNegative() {
		remaining = decimal.Zero
	}
	return allocations, remaining
}

// fastDeductFilter 只在扣减后仍不侵占锁定、冻结数量时命中，与出库确认的锁库口径一致。
func fastDeductFilter(inventoryId primitive.ObjectID, materialId string, take float64) bson.M {
	return bson.M{
		"_id":         inventoryId,
		"material_id": materialId,
		"$expr": bson.M{"$gte": bson.A{
			bson.M{"$subtract": bson.A{"$available_quantity", bson.M{"$add": bson.A{
				bson.M{"$ifNull": bson.A{"$locked_quantity", 0}},
				bson.M{"$ifNull": bson.A{"$frozen_quantity", 0}},
			}}}},
			take,
		}},
	}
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

	// 3. 物料信息
	materialIds := make([]primitive.ObjectID, 0, len(in.Lines))
	materialIdTexts := make([]string, 0, len(in.Lines))
	for _, line := range in.Lines {
		materialIds = append(materialIds, line.ObjectId)
		materialIdTexts = append(materialIdTexts, line.MaterialId)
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

	// 4. 读取有在库余量的库存批次（先进先出），避免全扫历史空批次
	invCur, err := l.svcCtx.InventoryModel.Find(l.ctx,
		bson.M{
			"material_id":        bson.M{"$in": materialIdTexts},
			"available_quantity": bson.M{"$gt": 0},
		},
		options.Find().SetSort(bson.D{{Key: "entry_time", Value: 1}, {Key: "_id", Value: 1}}),
	)
	if err != nil {
		return nil, fmt.Errorf("查询库存: %w", err)
	}
	defer invCur.Close(l.ctx)
	var inventories []model.Inventory
	if err = invCur.All(l.ctx, &inventories); err != nil {
		return nil, fmt.Errorf("解析库存: %w", err)
	}
	allocatableByMaterial := make(map[string]decimal.Decimal)
	for _, inv := range inventories {
		allocatableByMaterial[inv.MaterialId] = allocatableByMaterial[inv.MaterialId].Add(fastAllocatableQuantity(inv))
	}

	// 5. 可分配库存不足时，按本次出库量补足约 20 次出库需求，并按 10000 批量向上取整。
	var inboundMaterials []model.InboundMaterial
	var inboundInventories []interface{}
	for _, line := range in.Lines {
		if allocatableByMaterial[line.MaterialId].GreaterThanOrEqual(decimal.NewFromFloat(line.Quantity)) {
			continue
		}
		material := materialsMap[line.MaterialId]
		inboundQty := fastReplenishQuantity(line.Quantity)
		inboundMaterials = append(inboundMaterials, model.InboundMaterial{
			Id:                material.Id.Hex(),
			Index:             line.Index,
			Price:             0,
			Name:              material.Name,
			Model:             material.Model,
			EstimatedQuantity: inboundQty,
			ActualQuantity:    inboundQty,
			Unit:              material.Unit,
			Status:            "入库完成",
		})
		newInv := model.Inventory{
			Id:                primitive.NewObjectID(),
			Type:              "生产入库",
			ReceiptCode:       fmt.Sprintf("AUTO_IN_%s", code),
			ReceiveCode:       fmt.Sprintf("BATCH_%s_%d", code, line.Index),
			EntryTime:         now,
			MaterialId:        material.Id.Hex(),
			Name:              material.Name,
			Price:             0,
			Model:             material.Model,
			Unit:              material.Unit,
			Quantity:          inboundQty,
			AvailableQuantity: inboundQty,
			CreatorId:         in.Uid,
			CreatorName:       in.Name,
			CreatedAt:         now,
		}
		inboundInventories = append(inboundInventories, newInv)
		inventories = append(inventories, newInv)
	}

	// 6. 分配批次并构造扣减
	outboundMaterials := make([]interface{}, 0, len(in.Lines))
	outboundMaterialDocs := make([]model.OutboundOrderMaterial, 0, len(in.Lines))
	bulkWrites := make([]mongo.WriteModel, 0)
	var totalAmount decimal.Decimal
	unpricedCount := 0
	for _, line := range in.Lines {
		material := materialsMap[line.MaterialId]
		if line.Price <= 0 {
			unpricedCount++
		}
		allocations, shortage := allocateFastStock(inventories, line.MaterialId, decimal.NewFromFloat(line.Quantity))
		if shortage.IsPositive() {
			return fastBadRequest(fmt.Sprintf("物料[%s]库存不足", material.Name)), nil
		}
		for _, allocation := range allocations {
			inventoryId, idErr := primitive.ObjectIDFromHex(allocation.InventoryId)
			if idErr != nil {
				return nil, fmt.Errorf("库存批次ID异常[%s]: %w", allocation.InventoryId, idErr)
			}
			bulkWrite := mongo.NewUpdateOneModel()
			bulkWrite.SetFilter(fastDeductFilter(inventoryId, line.MaterialId, allocation.ShipmentQuantity))
			bulkWrite.SetUpdate(bson.M{"$inc": bson.M{"available_quantity": -allocation.ShipmentQuantity}})
			bulkWrites = append(bulkWrites, bulkWrite)
		}

		totalAmount = decimal.NewFromFloat(line.Quantity).Mul(decimal.NewFromFloat(line.Price)).Add(totalAmount)
		outboundMaterial := model.OutboundOrderMaterial{
			OrderCode:     code,
			MaterialId:    material.Id.Hex(),
			Index:         line.Index,
			Price:         line.Price,
			Name:          material.Name,
			Model:         material.Model,
			Specification: material.Specification,
			Quantity:      line.Quantity,
			Unit:          material.Unit,
			Inventorys:    allocations,
		}
		outboundMaterialDocs = append(outboundMaterialDocs, outboundMaterial)
		outboundMaterials = append(outboundMaterials, outboundMaterial)
	}

	// 7. 自动补入库
	if len(inboundMaterials) > 0 {
		inboundReceipt := model.InboundReceipt{
			Status:        "入库完成",
			Type:          "生产入库",
			Code:          fmt.Sprintf("AUTO_IN_%s", code),
			ReceivingDate: now,
			TotalAmount:   0,
			Materials:     inboundMaterials,
			Remark:        fmt.Sprintf("极速出库自动补入库，来源出库单:%s", code),
			CreatorId:     in.Uid,
			CreatorName:   in.Name,
			CreatedAt:     now,
			UpdatedAt:     now,
		}
		if _, err = l.svcCtx.InboundReceiptModel.InsertOne(l.ctx, &inboundReceipt); err != nil {
			if mongo.IsDuplicateKeyError(err) {
				return fastBadRequest("出库单号已占用"), nil
			}
			return nil, fmt.Errorf("自动生成入库单: %w", err)
		}
		if _, err = l.svcCtx.InventoryModel.InsertMany(l.ctx, inboundInventories); err != nil {
			return nil, fmt.Errorf("增加自动入库库存: %w", err)
		}
	}

	// 8. 扣减库存：条件不满足说明可分配量已变化
	if len(bulkWrites) > 0 {
		bulkRes, e := l.svcCtx.InventoryModel.BulkWrite(l.ctx, bulkWrites)
		if e != nil {
			return nil, fmt.Errorf("扣减库存: %w", e)
		}
		if bulkRes.MatchedCount != int64(len(bulkWrites)) {
			return &types.BaseResponse{Code: http.StatusConflict, Msg: "可用库存已变化，请刷新后重试"}, nil
		}
	}

	// 9. 出库单（直接为已签收）
	outboundOrder := model.OutboundOrder{
		Id:            primitive.NewObjectID(),
		Status:        "已签收",
		IsPack:        boolToInt(in.PackingTime > 0),
		IsWeigh:       boolToInt(in.WeighingTime > 0),
		Type:          in.OutboundType,
		TypeCode:      in.OutboundTypeCode,
		Code:          code,
		CustomerId:    customer.Id.Hex(),
		CustomerName:  customer.Name,
		TotalAmount:   totalAmount.InexactFloat64(),
		PriceStatus:   financeCode.OutboundPriceStatusFullyPriced,
		ArStatus:      financeCode.OutboundARStatusNotApplicable,
		CreatorId:     in.Uid,
		CreatorName:   in.Name,
		ConfirmTime:   in.PickingTime,
		PickingTime:   in.PickingTime,
		PackingTime:   in.PackingTime,
		WeighingTime:  in.WeighingTime,
		DepartureTime: in.DepartureTime,
		ReceiptTime:   in.ReceiptTime,
		CreatedAt:     now,
		UpdatedAt:     now,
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

	// 10. 物料价格历史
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

	// 11. 应收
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
			Remark:          "极速出库自动签收",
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

	return &types.BaseResponse{Code: http.StatusOK, Msg: "极速出库成功"}, nil
}

func mapKeys(m map[string]float64) []string {
	keys := make([]string, 0, len(m))
	for key := range m {
		keys = append(keys, key)
	}
	return keys
}

func boolToInt(v bool) int {
	if v {
		return 1
	}
	return 0
}
