package receipt

import (
	"api/internal/svc"
	"api/model"
	"api/pkg/code"
	"context"
	"errors"
	"fmt"
	"strings"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
)

// Warehousing 校验并查询多物料的四级仓储位置（对各层级 ID 去重，并验证四级父子归属关系与激活状态）。
// list: map[物料id][]string（按 [仓库, 库区, 货架, 货位] 顺序）
func Warehousing(ctx context.Context, svcCtx *svc.ServiceContext, list map[string][]string) (warehouses map[string]model.Warehouse, warehouseZones map[string]model.WarehouseZone, warehouseRacks map[string]model.WarehouseRack, warehouseBins map[string]model.WarehouseBin, err error) {
	warehouseIDSet := make(map[string]primitive.ObjectID)
	zoneIDSet := make(map[string]primitive.ObjectID)
	rackIDSet := make(map[string]primitive.ObjectID)
	binIDSet := make(map[string]primitive.ObjectID)

	warehouses = make(map[string]model.Warehouse)
	warehouseZones = make(map[string]model.WarehouseZone)
	warehouseRacks = make(map[string]model.WarehouseRack)
	warehouseBins = make(map[string]model.WarehouseBin)

	type posTuple struct {
		warehouseID string
		zoneID      string
		rackID      string
		binID       string
	}
	tuples := make([]posTuple, 0, len(list))

	for _, one := range list {
		var t posTuple
		if len(one) >= 1 && strings.TrimSpace(one[0]) != "" {
			idHex := strings.TrimSpace(one[0])
			oid, e := primitive.ObjectIDFromHex(idHex)
			if e != nil {
				return nil, nil, nil, nil, errors.New("仓库参数错误")
			}
			t.warehouseID = idHex
			warehouseIDSet[idHex] = oid
		}
		if len(one) >= 2 && strings.TrimSpace(one[1]) != "" {
			idHex := strings.TrimSpace(one[1])
			oid, e := primitive.ObjectIDFromHex(idHex)
			if e != nil {
				return nil, nil, nil, nil, errors.New("库区参数错误")
			}
			t.zoneID = idHex
			zoneIDSet[idHex] = oid
		}
		if len(one) >= 3 && strings.TrimSpace(one[2]) != "" {
			idHex := strings.TrimSpace(one[2])
			oid, e := primitive.ObjectIDFromHex(idHex)
			if e != nil {
				return nil, nil, nil, nil, errors.New("货架参数错误")
			}
			t.rackID = idHex
			rackIDSet[idHex] = oid
		}
		if len(one) >= 4 && strings.TrimSpace(one[3]) != "" {
			idHex := strings.TrimSpace(one[3])
			oid, e := primitive.ObjectIDFromHex(idHex)
			if e != nil {
				return nil, nil, nil, nil, errors.New("货位参数错误")
			}
			t.binID = idHex
			binIDSet[idHex] = oid
		}
		tuples = append(tuples, t)
	}

	toSlice := func(m map[string]primitive.ObjectID) []primitive.ObjectID {
		out := make([]primitive.ObjectID, 0, len(m))
		for _, v := range m {
			out = append(out, v)
		}
		return out
	}

	warehousesID := toSlice(warehouseIDSet)
	zonesID := toSlice(zoneIDSet)
	racksID := toSlice(rackIDSet)
	binsID := toSlice(binIDSet)

	// 1. 查询仓库
	if len(warehousesID) > 0 {
		var cur *mongo.Cursor
		cur, err = svcCtx.WarehouseModel.Find(ctx, bson.M{"_id": bson.M{"$in": warehousesID}, "status": bson.M{"$ne": code.WarehouseStatusCode("删除")}})
		if err != nil {
			logx.WithContext(ctx).Errorf("查询仓库列表失败: %v", err)
			return nil, nil, nil, nil, errors.New("服务内部错误")
		}
		defer cur.Close(ctx)

		var ws []model.Warehouse
		if err = cur.All(ctx, &ws); err != nil {
			logx.WithContext(ctx).Errorf("解析仓库列表失败: %v", err)
			return nil, nil, nil, nil, errors.New("服务内部错误")
		}
		for _, one := range ws {
			warehouses[one.Id.Hex()] = one
		}
	}
	if len(warehousesID) > len(warehouses) {
		return nil, nil, nil, nil, errors.New("部分仓库不存在")
	}
	for _, one := range warehouses {
		if one.Status != code.WarehouseStatusCode("激活") {
			return nil, nil, nil, nil, fmt.Errorf("仓库[%s]%s，请选择其他仓库。", one.Name, code.WarehouseStatusText(one.Status))
		}
	}

	// 2. 查询库区
	if len(zonesID) > 0 {
		var cur *mongo.Cursor
		cur, err = svcCtx.WarehouseZoneModel.Find(ctx, bson.M{"_id": bson.M{"$in": zonesID}, "status": bson.M{"$ne": code.WarehouseZoneStatusCode("删除")}})
		if err != nil {
			logx.WithContext(ctx).Errorf("查询库区列表失败: %v", err)
			return nil, nil, nil, nil, errors.New("服务内部错误")
		}
		defer cur.Close(ctx)

		var zs []model.WarehouseZone
		if err = cur.All(ctx, &zs); err != nil {
			logx.WithContext(ctx).Errorf("解析库区列表失败: %v", err)
			return nil, nil, nil, nil, errors.New("服务内部错误")
		}
		for _, one := range zs {
			warehouseZones[one.Id.Hex()] = one
		}
	}
	if len(zonesID) > len(warehouseZones) {
		return nil, nil, nil, nil, errors.New("部分库区不存在")
	}
	for _, one := range warehouseZones {
		if one.Status != code.WarehouseZoneStatusCode("激活") {
			return nil, nil, nil, nil, fmt.Errorf("库区[%s]%s，请选择其他库区。", one.Name, code.WarehouseZoneStatusText(one.Status))
		}
	}

	// 3. 查询货架
	if len(racksID) > 0 {
		var cur *mongo.Cursor
		cur, err = svcCtx.WarehouseRackModel.Find(ctx, bson.M{"_id": bson.M{"$in": racksID}, "status": bson.M{"$ne": code.WarehouseRackStatusCode("删除")}})
		if err != nil {
			logx.WithContext(ctx).Errorf("查询货架列表失败: %v", err)
			return nil, nil, nil, nil, errors.New("服务内部错误")
		}
		defer cur.Close(ctx)

		var rs []model.WarehouseRack
		if err = cur.All(ctx, &rs); err != nil {
			logx.WithContext(ctx).Errorf("解析货架列表失败: %v", err)
			return nil, nil, nil, nil, errors.New("服务内部错误")
		}
		for _, one := range rs {
			warehouseRacks[one.Id.Hex()] = one
		}
	}
	if len(racksID) > len(warehouseRacks) {
		return nil, nil, nil, nil, errors.New("部分货架不存在")
	}
	for _, one := range warehouseRacks {
		if one.Status != code.WarehouseRackStatusCode("激活") {
			return nil, nil, nil, nil, fmt.Errorf("货架[%s]%s，请选择其他货架。", one.Name, code.WarehouseRackStatusText(one.Status))
		}
	}

	// 4. 查询货位
	if len(binsID) > 0 {
		var cur *mongo.Cursor
		cur, err = svcCtx.WarehouseBinModel.Find(ctx, bson.M{"_id": bson.M{"$in": binsID}, "status": bson.M{"$ne": code.WarehouseBinStatusCode("删除")}})
		if err != nil {
			logx.WithContext(ctx).Errorf("查询货位列表失败: %v", err)
			return nil, nil, nil, nil, errors.New("服务内部错误")
		}
		defer cur.Close(ctx)

		var bs []model.WarehouseBin
		if err = cur.All(ctx, &bs); err != nil {
			logx.WithContext(ctx).Errorf("解析货位列表失败: %v", err)
			return nil, nil, nil, nil, errors.New("服务内部错误")
		}
		for _, one := range bs {
			warehouseBins[one.Id.Hex()] = one
		}
	}
	if len(binsID) > len(warehouseBins) {
		return nil, nil, nil, nil, errors.New("部分货位不存在")
	}
	for _, one := range warehouseBins {
		if one.Status != code.WarehouseBinStatusCode("激活") {
			return nil, nil, nil, nil, fmt.Errorf("货位[%s]%s，请选择其他货位。", one.Name, code.WarehouseBinStatusText(one.Status))
		}
	}

	// 5. 校验四级父子级联归属
	for _, t := range tuples {
		if t.zoneID != "" {
			if t.warehouseID == "" {
				return nil, nil, nil, nil, errors.New("选择库区前必须先指定仓库")
			}
			if zone := warehouseZones[t.zoneID]; zone.WarehouseId.Hex() != t.warehouseID {
				return nil, nil, nil, nil, fmt.Errorf("库区[%s]不属于所选仓库", zone.Name)
			}
		}
		if t.rackID != "" {
			if t.zoneID == "" {
				return nil, nil, nil, nil, errors.New("选择货架前必须先指定库区")
			}
			if rack := warehouseRacks[t.rackID]; rack.WarehouseZoneId.Hex() != t.zoneID || (t.warehouseID != "" && rack.WarehouseId.Hex() != t.warehouseID) {
				return nil, nil, nil, nil, fmt.Errorf("货架[%s]不属于所选库区", rack.Name)
			}
		}
		if t.binID != "" {
			if t.rackID == "" {
				return nil, nil, nil, nil, errors.New("选择货位前必须先指定货架")
			}
			if bin := warehouseBins[t.binID]; bin.WarehouseRackId.Hex() != t.rackID || (t.zoneID != "" && bin.WarehouseZoneId.Hex() != t.zoneID) || (t.warehouseID != "" && bin.WarehouseId.Hex() != t.warehouseID) {
				return nil, nil, nil, nil, fmt.Errorf("货位[%s]不属于所选货架", bin.Name)
			}
		}
	}

	return warehouses, warehouseZones, warehouseRacks, warehouseBins, nil
}
