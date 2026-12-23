package receipt

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
	"context"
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

func (l *AddLogic) Add(req *types.InboundReceiptAddRequest) (resp *types.BaseResponse, err error) {
	return runInboundMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewAddLogic(ctx, l.svcCtx).add(req)
	})
}

func (l *AddLogic) add(req *types.InboundReceiptAddRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	var receipt model.InboundReceipt
	receipt.Status = "待审核"
	receipt.Type = strings.TrimSpace(req.Type)
	receipt.Code = strings.TrimSpace(req.Code)
	receipt.ReceivingDate = req.ReceivingDate
	receipt.Remark = strings.TrimSpace(req.Remark)
	receipt.Annex = req.Annex

	//1.入库单号是否冲突
	var filter = bson.M{"code": receipt.Code, "status": bson.M{"$ne": "删除"}}
	count, err := l.svcCtx.InboundReceiptModel.CountDocuments(l.ctx, filter)
	if err != nil {
		l.Errorf("查询入库单[%s]是否冲突: %v", receipt.Code, err)
		return nil, err
	}
	if count > 0 {
		resp.Code = http.StatusBadRequest
		resp.Msg = "入库单号已占用"
		return resp, nil
	}

	//2.供应商是否存在
	if receipt.Type == "采购入库" || receipt.Type == "外协入库" {
		var supplier model.Supplier
		supplierId, parseErr := primitive.ObjectIDFromHex(strings.TrimSpace(req.SupplierId))
		if parseErr != nil {
			resp.Code = http.StatusBadRequest
			resp.Msg = "供应商参数错误"
			return resp, nil
		}
		singleRes := l.svcCtx.SupplierModel.FindOne(l.ctx, bson.M{"_id": supplierId, "status": bson.M{"$ne": "删除"}})
		switch singleRes.Err() {
		case nil:
			if e := singleRes.Decode(&supplier); e != nil {
				l.Errorf("解析供应商[%s]: %v", req.SupplierId, e)
				resp.Code = http.StatusInternalServerError
				resp.Msg = "服务内部错误"
				return resp, nil
			}
		case mongo.ErrNoDocuments:
			resp.Code = http.StatusBadRequest
			resp.Msg = "供应商不存在"
			return resp, nil
		default:
			l.Errorf("查询供应商[%s]是否存在: %v", req.SupplierId, singleRes.Err())
			return nil, singleRes.Err()
		}

		receipt.SupplierId = supplier.Id.Hex()
		receipt.SupplierName = supplier.Name
		if strings.TrimSpace(req.TaxMode) == "" {
			receipt.TaxMode = code.EffectiveTaxMode(supplier.DefaultTaxMode)
		}
	}

	//3.客户是否存在
	if receipt.Type == "退货入库" {
		var customer model.Customer
		customerId, parseErr := primitive.ObjectIDFromHex(strings.TrimSpace(req.CustomerId))
		if parseErr != nil {
			resp.Code = http.StatusBadRequest
			resp.Msg = "客户参数错误"
			return resp, nil
		}
		singleRes := l.svcCtx.CustomerModel.FindOne(l.ctx, bson.M{"_id": customerId, "is_deleted": bson.M{"$ne": true}, "status": bson.M{"$ne": "删除"}})
		switch singleRes.Err() {
		case nil:
			if e := singleRes.Decode(&customer); e != nil {
				l.Errorf("解析客户[%s]: %v", req.CustomerId, e)
				resp.Code = http.StatusInternalServerError
				resp.Msg = "服务内部错误"
				return resp, nil
			}
		case mongo.ErrNoDocuments:
			resp.Code = http.StatusBadRequest
			resp.Msg = "客户不存在"
			return resp, nil
		default:
			l.Errorf("查询客户[%s]是否存在: %v", req.CustomerId, singleRes.Err())
			return nil, singleRes.Err()
		}

		receipt.CustomerId = customer.Id.Hex()
		receipt.CustomerName = customer.Name
		if strings.TrimSpace(req.TaxMode) == "" {
			receipt.TaxMode = code.EffectiveTaxMode(customer.DefaultTaxMode)
		}
	}

	//4.收集并去重物料 ID 与仓储位置
	materialIDSet := make(map[string]primitive.ObjectID, len(req.Materials))
	positionMap := make(map[string][]string, len(req.Materials))
	warehousing := make(map[string]types.Warehousing, len(req.Materials))

	for _, one := range req.Materials {
		matHex := strings.TrimSpace(one.Id)
		materialId, parseErr := primitive.ObjectIDFromHex(matHex)
		if parseErr != nil {
			resp.Code = http.StatusBadRequest
			resp.Msg = "物料参数错误"
			return resp, nil
		}
		if _, exists := materialIDSet[matHex]; exists {
			resp.Code = http.StatusBadRequest
			resp.Msg = "同一入库单不能重复添加相同物料"
			return resp, nil
		}
		materialIDSet[matHex] = materialId
		positionMap[matHex] = one.Position

		var wh types.Warehousing
		if len(one.Position) >= 1 {
			wh.WarehouseId = strings.TrimSpace(one.Position[0])
		}
		if len(one.Position) >= 2 {
			wh.WarehouseZoneId = strings.TrimSpace(one.Position[1])
		}
		if len(one.Position) >= 3 {
			wh.WarehouseRackId = strings.TrimSpace(one.Position[2])
		}
		if len(one.Position) >= 4 {
			wh.WarehouseBinId = strings.TrimSpace(one.Position[3])
		}
		warehousing[matHex] = wh
	}

	materialsId := make([]primitive.ObjectID, 0, len(materialIDSet))
	for _, oid := range materialIDSet {
		materialsId = append(materialsId, oid)
	}

	cur, err := l.svcCtx.MaterialModel.Find(l.ctx, bson.M{"_id": bson.M{"$in": materialsId}})
	if err != nil {
		l.Errorf("查询物料列表失败: %v", err)
		return nil, err
	}
	defer cur.Close(l.ctx)

	var ms []model.Material
	if err = cur.All(l.ctx, &ms); err != nil {
		l.Errorf("解析物料列表失败: %v", err)
		return nil, err
	}
	if len(materialsId) != len(ms) {
		resp.Code = http.StatusBadRequest
		resp.Msg = "部分物料不存在"
		return resp, nil
	}
	materialsMap := make(map[string]model.Material, len(ms))
	for _, one := range ms {
		materialsMap[one.Id.Hex()] = one
	}

	//5.统一复用去重后的四级仓位校验
	warehouses, warehouseZones, warehouseRacks, warehouseBins, whErr := Warehousing(l.ctx, l.svcCtx, positionMap)
	if whErr != nil {
		resp.Code = http.StatusBadRequest
		resp.Msg = whErr.Error()
		return resp, nil
	}

	//6.组装明细与总额（使用 decimal 计算）
	headerTaxMode := receipt.TaxMode
	if strings.TrimSpace(req.TaxMode) != "" {
		headerTaxMode = code.EffectiveTaxMode(req.TaxMode)
	} else if headerTaxMode == "" {
		headerTaxMode = code.TaxModeIncluded
	}
	receipt.TaxMode = headerTaxMode
	now := time.Now().Unix()
	totalAmount := decimal.Zero
	var taxableAmountMinor int64
	unpricedCount := 0
	materials := make([]model.InboundMaterial, 0, len(req.Materials))
	for _, one := range req.Materials {
		matHex := strings.TrimSpace(one.Id)
		wh := warehousing[matHex]
		totalAmount = totalAmount.Add(decimal.NewFromFloat(one.EstimatedQuantity).Mul(decimal.NewFromFloat(one.Price)))
		lineTaxMode := headerTaxMode
		if strings.TrimSpace(one.TaxMode) != "" {
			lineTaxMode = code.EffectiveTaxMode(one.TaxMode)
		}
		if one.Price <= 0 {
			unpricedCount++
		}
		billableMinor := code.BillableLineAmountMinor(lineTaxMode, one.EstimatedQuantity, one.Price)
		if receipt.Type == "退货入库" {
			billableMinor = -billableMinor
		}
		taxableAmountMinor += billableMinor

		im := model.InboundMaterial{
			Id:                  matHex,
			Index:               one.Index,
			Price:               one.Price,
			TaxMode:             lineTaxMode,
			BillableAmountMinor: billableMinor,
			Name:                materialsMap[matHex].Name,
			Model:             materialsMap[matHex].Model,
			EstimatedQuantity: one.EstimatedQuantity,
			ActualQuantity:    0,
			Unit:              materialsMap[matHex].Unit,
			Status:            "未发货",
			WarehouseId:       wh.WarehouseId,
			WarehouseZoneId:   wh.WarehouseZoneId,
			WarehouseRackId:   wh.WarehouseRackId,
			WarehouseBinId:    wh.WarehouseBinId,
			WarehouseName:     warehouses[wh.WarehouseId].Name,
			WarehouseZoneName: warehouseZones[wh.WarehouseZoneId].Name,
			WarehouseRackName: warehouseRacks[wh.WarehouseRackId].Name,
			WarehouseBinName:  warehouseBins[wh.WarehouseBinId].Name,
		}
		materials = append(materials, im)

		if one.Price > 0 {
			priceUpdate := bson.M{
				"$set": bson.M{
					"material":              matHex,
					"price":                 one.Price,
					"customer_id":           "",
					"source_type":           code.MaterialPriceSourceManual,
					"source_quote_id":       "",
					"source_delivery_id":    "",
					"source_valid":          true,
					"source_invalid_reason": "",
				},
				"$setOnInsert": bson.M{
					"created_at": now,
				},
			}
			opts := options.Update().SetUpsert(true)
			if _, err = l.svcCtx.MaterialPriceModel.UpdateOne(l.ctx, bson.M{"material": matHex, "price": one.Price, "customer_id": ""}, priceUpdate, opts); err != nil {
				l.Errorf("记录物料价格失败: %v", err)
				return nil, err
			}
		}
	}

	// 统一由服务端基于明细 decimal 计算总金额，防止客户端篡改
	receipt.TotalAmount = totalAmount.InexactFloat64()
	if receipt.Type == "退货入库" && receipt.TotalAmount > 0 {
		receipt.TotalAmount *= -1
	}

	uid, _ := l.ctx.Value("uid").(string)
	uname, _ := l.ctx.Value("name").(string)
	receipt.Materials = materials
	receipt.TaxableAmountMinor = taxableAmountMinor
	receipt.UnpricedLineCount = unpricedCount
	receipt.CreatorId = uid
	receipt.CreatorName = uname
	receipt.CreatedAt = now
	receipt.UpdatedAt = now

	_, err = l.svcCtx.InboundReceiptModel.InsertOne(l.ctx, &receipt)
	if err != nil {
		if mongo.IsDuplicateKeyError(err) {
			resp.Code = http.StatusBadRequest
			resp.Msg = "入库单号已占用"
			return resp, nil
		}
		l.Errorf("新增入库单[%s]: %v", receipt.Code, err)
		return nil, err
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
