package outbound

import (
	"api/model"
	financeCode "api/pkg/code"
	"context"
	"fmt"
	"github.com/shopspring/decimal"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
	"math"
	"net/http"
	"time"

	"api/internal/svc"
	"api/internal/types"

	"github.com/zeromicro/go-zero/core/logx"
)

type ConfirmLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewConfirmLogic(ctx context.Context, svcCtx *svc.ServiceContext) *ConfirmLogic {
	return &ConfirmLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *ConfirmLogic) Confirm(req *types.OutboundOrderConfirmRequest) (resp *types.BaseResponse, err error) {
	return runOutboundMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewConfirmLogic(ctx, l.svcCtx).confirm(req)
	})
}

func (l *ConfirmLogic) confirm(req *types.OutboundOrderConfirmRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	//1.确认时间不能超过当前时间
	if req.ConfirmTime > time.Now().Unix() {
		resp.Code = http.StatusBadRequest
		resp.Msg = "确认时间不能超过当前时间"
		return resp, nil
	}

	//1.查询出库单
	//1.1 查询出库单
	singleRes := l.svcCtx.OutboundOrderModel.FindOne(l.ctx, bson.M{"code": req.Code})
	switch singleRes.Err() {
	case nil: //出库单存在
	case mongo.ErrNoDocuments: //出库单不存在
		fmt.Printf("[Error]出库单[%s]不存在\n", req.Code)
		resp.Code = http.StatusBadRequest
		resp.Msg = "出库单不存在"
		return resp, nil
	default: //其他错误
		fmt.Printf("[Error]查询出库单[%s]:%s\n", req.Code, singleRes.Err().Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}

	var order model.OutboundOrder
	if err = singleRes.Decode(&order); err != nil {
		fmt.Printf("[Error]解析出库单[%s]:%s\n", req.Code, err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	//1.2 出库单状态是“预发货”
	if order.Status != "预发货" {
		resp.Code = http.StatusBadRequest
		resp.Msg = "无需重复确认出库单"
		return resp, nil
	}

	//2.查询出库单物料
	cur, err := l.svcCtx.OutboundMaterialModel.Find(l.ctx, bson.M{"order_code": req.Code})
	if err != nil {
		fmt.Printf("[Error]查询出库单物料列表:%s\n", err.Error())
		resp.Msg = "服务器内部错误"
		resp.Code = http.StatusInternalServerError
		return resp, nil
	}
	defer cur.Close(l.ctx)

	var originMaterials []model.OutboundOrderMaterial
	if err = cur.All(l.ctx, &originMaterials); err != nil {
		fmt.Printf("[Error]解析出库单[%s]物料列表：%s\n", req.Code, err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	//3.发货数量有变动时，修改物料发货数量
	//3.1 比较发货数量，记录发货数量差值
	var materials = make([]interface{}, 0)                                //新物料列表
	var confirmMaterials = make(map[string]types.OutboundConfirmMaterial) //确认的物料列表
	var confirmQuantity = make(map[string]float64)                        //确认的物料的出货数量
	var restMaterials = make([]interface{}, 0)                            //其余的物料列表
	var inventorys = make(map[primitive.ObjectID]decimal.Decimal)        //库存锁定数量
	inventoryMaterials := make(map[primitive.ObjectID]string)
	originByMaterial := make(map[string]model.OutboundOrderMaterial, len(originMaterials))
	for _, material := range originMaterials {
		if _, exists := originByMaterial[material.MaterialId]; exists {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "出库单存在重复物料，请先核对"}, nil
		}
		originByMaterial[material.MaterialId] = material
	}
	//拆分后的新预发货单单号（单次取时+单调递增毫秒，避免跨秒错乱与并发碰撞）
	var restCode = financeCode.NextOutboundOrderCode()
	order.TotalAmount = 0 //重置出库单总金额

	for _, one := range req.Materials {
		original, exists := originByMaterial[one.MaterialId]
		if !exists || len(one.Inventorys) == 0 {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "确认物料或库存分配不完整"}, nil
		}
		if _, duplicate := confirmMaterials[one.MaterialId]; duplicate {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "请勿重复提交确认物料"}, nil
		}
		confirmMaterials[one.MaterialId] = one

		for _, item := range one.Inventorys {
			inventoryId, idErr := primitive.ObjectIDFromHex(item.InventoryId)
			if idErr != nil || item.ShipmentQuantity <= 0 || math.IsNaN(item.ShipmentQuantity) || math.IsInf(item.ShipmentQuantity, 0) {
				return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "库存分配参数错误"}, nil
			}
			if materialId, used := inventoryMaterials[inventoryId]; used && materialId != one.MaterialId {
				return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "同一库存批次不能分配给不同物料"}, nil
			}
			inventoryMaterials[inventoryId] = one.MaterialId
			confirmQuantity[one.MaterialId] = decimal.NewFromFloat(confirmQuantity[one.MaterialId]).Add(decimal.NewFromFloat(item.ShipmentQuantity)).InexactFloat64()
			inventorys[inventoryId] = inventorys[inventoryId].Add(decimal.NewFromFloat(item.ShipmentQuantity))
		}
		if confirmQuantity[one.MaterialId] > original.Quantity {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "确认数量不能超过出库单数量"}, nil
		}
	}

	//累计总金额与拆分后的定价状态
	confirmedTyped := make([]model.OutboundOrderMaterial, 0, len(req.Materials))
	restTyped := make([]model.OutboundOrderMaterial, 0)

	for _, one := range originMaterials {
		if _, ok := confirmMaterials[one.MaterialId]; ok {
			if one.Quantity > confirmQuantity[one.MaterialId] { //出货数量小于原定出货数量：差额存入其他物料数组
				restMaterial := model.OutboundOrderMaterial{
					OrderCode:     restCode,
					MaterialId:    one.MaterialId,
					Index:         one.Index,
					Price:         one.Price,
					Name:          one.Name,
					Model:         one.Model,
					Specification: one.Specification,
					Quantity:      decimal.NewFromFloat(one.Quantity).Sub(decimal.NewFromFloat(confirmQuantity[one.MaterialId])).InexactFloat64(),
					Unit:          one.Unit,
				}
				restMaterials = append(restMaterials, restMaterial)
				restTyped = append(restTyped, restMaterial)
			}

			one.Quantity = confirmQuantity[one.MaterialId]

			//确认后的分配替换预发货数据，避免重复保留旧批次。
			one.Inventorys = nil
			//记录物料库存拣货数量
			for _, inventory := range confirmMaterials[one.MaterialId].Inventorys {
				one.Inventorys = append(one.Inventorys, model.OutboundMaterialInventory{
					InventoryId:      inventory.InventoryId,
					ShipmentQuantity: inventory.ShipmentQuantity,
				})
			}

			materials = append(materials, one)
			confirmedTyped = append(confirmedTyped, one)
		} else { //没有选择的物料：全部存入其他物料数组
			restMaterial := model.OutboundOrderMaterial{
				OrderCode:     restCode,
				MaterialId:    one.MaterialId,
				Index:         one.Index,
				Price:         one.Price,
				Name:          one.Name,
				Model:         one.Model,
				Specification: one.Specification,
				Quantity:      one.Quantity,
				Unit:          one.Unit,
			}
			restMaterials = append(restMaterials, restMaterial)
			restTyped = append(restTyped, restMaterial)
		}
	}

	if len(materials) == 0 {
		resp.Code = http.StatusBadRequest
		resp.Msg = "请选择物料"
		return resp, nil
	}

	//3.2 删除旧物料列表，写入新物料列表
	deleteRes, err := l.svcCtx.OutboundMaterialModel.DeleteMany(l.ctx, bson.M{"order_code": req.Code})
	if err != nil {
		fmt.Printf("[Error]删除入库单[%s]旧物料:%s\n", req.Code, err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	if deleteRes.DeletedCount == 0 {
		fmt.Printf("[Error]没有有效删除入库单[%s]旧物料\n", req.Code)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	_, err = l.svcCtx.OutboundMaterialModel.InsertMany(l.ctx, materials)
	if err != nil {
		fmt.Printf("[Error]确认入库单[%s]物料：%s\n", req.Code, err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	//3.3 在对应的库存记录中，锁定相应的数量
	// 3.3.1 构建批量更新的过滤条件
	var bulkWrites = make([]mongo.WriteModel, 0)
	for inventoryId, shipmentQtyDec := range inventorys {
		shipmentQuantity := shipmentQtyDec.InexactFloat64()
		filter := bson.M{"_id": inventoryId, "material_id": inventoryMaterials[inventoryId], "$expr": bson.M{"$gte": bson.A{
			bson.M{"$subtract": bson.A{"$available_quantity", bson.M{"$add": bson.A{
				bson.M{"$ifNull": bson.A{"$locked_quantity", 0}}, bson.M{"$ifNull": bson.A{"$frozen_quantity", 0}},
			}}}}, shipmentQuantity,
		}}}
		update := bson.D{
			{Key: "$inc", Value: bson.D{{Key: "locked_quantity", Value: shipmentQuantity}}},
		}

		bulkWrite := mongo.NewUpdateOneModel()
		bulkWrite.SetFilter(filter)
		bulkWrite.SetUpdate(update)

		bulkWrites = append(bulkWrites, bulkWrite)
	}

	//3.3.2 执行批量更新操作
	bulkOptions := options.BulkWriteOptions{}
	bulkRes, err := l.svcCtx.InventoryModel.BulkWrite(l.ctx, bulkWrites, &bulkOptions)
	if err != nil {
		fmt.Printf("[Error]入库单[%s]批量更新库存：%s\n", req.Code, err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	fmt.Printf("入库单[%s]更新了%d条库存\n", req.Code, bulkRes.ModifiedCount)
	if bulkRes.MatchedCount != int64(len(bulkWrites)) {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "可用库存已变化，请刷新后重新确认"}, nil
	}

	//3.4 出库单状态：预发货->待拣货，并同步重算定价状态与财务分类
	confirmedAmount, confirmedPriceStatus := computeOutboundPricing(order, confirmedTyped)
	outboundTypeCode := order.TypeCode
	if outboundTypeCode == "" {
		outboundTypeCode = financeCode.OutboundTypeCodeFromLabel(order.Type)
	}
	defaultARStatus := financeCode.OutboundARStatusNotApplicable
	if financeCode.ShouldCreateReceivable(outboundTypeCode) {
		defaultARStatus = financeCode.OutboundARStatusPending
	}
	orderARStatus := order.ArStatus
	if orderARStatus == "" {
		orderARStatus = defaultARStatus
	}

	var update = bson.M{
		"$set": bson.M{
			"status":       "待拣货",
			"confirm_time": req.ConfirmTime,
			"total_amount": confirmedAmount.InexactFloat64(),
			"type_code":    outboundTypeCode,
			"price_status": confirmedPriceStatus,
			"ar_status":    orderARStatus,
			"updated_at":   time.Now().Unix(),
		},
		"$inc": bson.M{"revision_no": int64(1)},
	}
	orderUpdate, err := l.svcCtx.OutboundOrderModel.UpdateOne(l.ctx, outboundStateFilter(order), update)
	if err != nil {
		fmt.Printf("[Error]更新出库单[%s]状态(待拣货)：%s\n", req.Code, err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	if orderUpdate.MatchedCount != 1 {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "出库单已变化或已删除，请刷新后重试"}, nil
	}

	//3.5 存在发货数量差值列表时，用新的出库单保存，状态设置为【预发货】
	if len(restMaterials) > 0 {
		restAmount, restPriceStatus := computeOutboundPricing(model.OutboundOrder{}, restTyped)
		creatorId, _ := l.ctx.Value("uid").(string)
		creatorName, _ := l.ctx.Value("name").(string)
		var restOrder = model.OutboundOrder{
			Status:        "预发货",
			Type:          order.Type,
			TypeCode:      outboundTypeCode,
			Code:          restCode,
			SupplierId:    order.SupplierId,
			SupplierName:  order.SupplierName,
			CustomerId:    order.CustomerId,
			CustomerName:  order.CustomerName,
			TotalAmount:   restAmount.InexactFloat64(),
			PriceStatus:   restPriceStatus,
			ArStatus:      defaultARStatus,
			Remark:        order.Remark,
			Annex:         order.Annex,
			CreatorId:     creatorId,
			CreatorName:   creatorName,
			ConfirmTime:   0,
			PickingTime:   0,
			PackingTime:   0,
			WeighingTime:  0,
			DepartureTime: 0,
			ReceiptTime:   0,
			CreatedAt:     time.Now().Unix(),
		}

		_, err = l.svcCtx.OutboundOrderModel.InsertOne(l.ctx, &restOrder)
		if err != nil {
			fmt.Printf("[Error]为剩余物料创建新出库单[%s]:%s\n", restCode, err.Error())
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}

		_, err = l.svcCtx.OutboundMaterialModel.InsertMany(l.ctx, restMaterials)
		if err != nil {
			fmt.Printf("[Error]剩余物料保存到新出库单[%s]:%s\n", restCode, err.Error())
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
