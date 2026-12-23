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

// 可修改的入库单状态
var canEditStatus = map[string]string{"待审核": "", "审核不通过": ""}

func (l *UpdateLogic) Update(req *types.InboundReceiptUpdateRequest) (resp *types.BaseResponse, err error) {
	return runInboundMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewUpdateLogic(ctx, l.svcCtx).update(req)
	})
}

func (l *UpdateLogic) update(req *types.InboundReceiptUpdateRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	receiptId, parseErr := primitive.ObjectIDFromHex(strings.TrimSpace(req.Id))
	if parseErr != nil || receiptId.IsZero() {
		resp.Code = http.StatusBadRequest
		resp.Msg = "入库单不存在"
		return resp, nil
	}

	var receipt model.InboundReceipt
	singleRes := l.svcCtx.InboundReceiptModel.FindOne(l.ctx, bson.M{"_id": receiptId})
	switch singleRes.Err() {
	case nil:
		if err = singleRes.Decode(&receipt); err != nil {
			l.Errorf("入库单[%s]解析: %v", req.Id, err)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
	case mongo.ErrNoDocuments:
		resp.Code = http.StatusBadRequest
		resp.Msg = "入库单不存在"
		return resp, nil
	default:
		l.Errorf("入库单查询[%s]: %v", req.Id, singleRes.Err())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	if _, ok := canEditStatus[receipt.Status]; !ok {
		resp.Code = http.StatusBadRequest
		resp.Msg = "只能修改'待审核'、'审核不通过'的入库单"
		return resp, nil
	}

	reqType := strings.TrimSpace(req.Type)
	switch reqType {
	case "采购入库", "外协入库":
		var supplier model.Supplier
		sId, e := primitive.ObjectIDFromHex(strings.TrimSpace(req.SupplierId))
		if e != nil {
			resp.Code = http.StatusBadRequest
			resp.Msg = "供应商参数错误"
			return resp, nil
		}
		singleRes = l.svcCtx.SupplierModel.FindOne(l.ctx, bson.M{"_id": sId, "status": bson.M{"$ne": "删除"}})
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
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务内部错误"
			return resp, nil
		}
		receipt.SupplierId = supplier.Id.Hex()
		receipt.SupplierName = supplier.Name
		receipt.CustomerId = ""
		receipt.CustomerName = ""
	case "退货入库":
		var customer model.Customer
		customerId, e := primitive.ObjectIDFromHex(strings.TrimSpace(req.CustomerId))
		if e != nil {
			resp.Code = http.StatusBadRequest
			resp.Msg = "客户参数错误"
			return resp, nil
		}
		singleRes = l.svcCtx.CustomerModel.FindOne(l.ctx, bson.M{"_id": customerId, "is_deleted": bson.M{"$ne": true}, "status": bson.M{"$ne": "删除"}})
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
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务内部错误"
			return resp, nil
		}
		receipt.CustomerId = customer.Id.Hex()
		receipt.CustomerName = customer.Name
		receipt.SupplierId = ""
		receipt.SupplierName = ""
	default:
		// 生产入库等其他类型清空历史供应商/客户归属
		receipt.SupplierId = ""
		receipt.SupplierName = ""
		receipt.CustomerId = ""
		receipt.CustomerName = ""
	}

	// 收集并去重物料 ID 与仓储位置
	materialIDSet := make(map[string]primitive.ObjectID, len(req.Materials))
	positionMap := make(map[string][]string, len(req.Materials))
	warehousing := make(map[string]types.Warehousing, len(req.Materials))

	for _, one := range req.Materials {
		matHex := strings.TrimSpace(one.Id)
		materialId, e := primitive.ObjectIDFromHex(matHex)
		if e != nil {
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
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	defer cur.Close(l.ctx)

	var ms []model.Material
	if err = cur.All(l.ctx, &ms); err != nil {
		l.Errorf("解析物料列表失败: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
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

	warehouses, warehouseZones, warehouseRacks, warehouseBins, whErr := Warehousing(l.ctx, l.svcCtx, positionMap)
	if whErr != nil {
		resp.Code = http.StatusBadRequest
		resp.Msg = whErr.Error()
		return resp, nil
	}

	// 从零重新累计总金额，避免编辑时把新金额叠加在历史 TotalAmount 上
	headerTaxMode := code.EffectiveTaxMode(req.TaxMode)
	if strings.TrimSpace(req.TaxMode) == "" {
		headerTaxMode = code.EffectiveTaxMode(receipt.TaxMode)
	}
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
		if reqType == "退货入库" {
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

	// 统一由服务端基于明细 decimal 重新核算总金额
	receipt.TotalAmount = totalAmount.InexactFloat64()
	if reqType == "退货入库" && receipt.TotalAmount > 0 {
		receipt.TotalAmount *= -1
	}

	nextStatus := receipt.Status
	if nextStatus == "审核不通过" {
		nextStatus = "待审核"
	}

	uid, _ := l.ctx.Value("uid").(string)
	uname, _ := l.ctx.Value("name").(string)
	update := bson.M{
		"$set": bson.M{
			"status":         nextStatus,
			"type":           reqType,
			"supplier_id":    receipt.SupplierId,
			"supplier_name":  receipt.SupplierName,
			"customer_id":    receipt.CustomerId,
			"customer_name":  receipt.CustomerName,
			"total_amount":         receipt.TotalAmount,
			"tax_mode":             headerTaxMode,
			"taxable_amount_minor": taxableAmountMinor,
			"unpriced_line_count":  unpricedCount,
			"receiving_date":       req.ReceivingDate,
			"materials":      materials,
			"annex":          req.Annex,
			"remark":         strings.TrimSpace(req.Remark),
			"editor_id":      uid,
			"editor_name":    uname,
			"updated_at":     now,
		},
		"$inc": bson.M{
			"revision_no": 1,
		},
	}

	updateFilter := inboundStateFilter(receiptId, receipt.Status, receipt.RevisionNo)
	res, err := l.svcCtx.InboundReceiptModel.UpdateOne(l.ctx, updateFilter, &update)
	if err != nil {
		l.Errorf("修改入库单[%s]信息: %v", req.Id, err)
		return nil, err
	}
	if res.MatchedCount != 1 {
		resp.Code = http.StatusConflict
		resp.Msg = "入库单状态已变化，请刷新后重试"
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
