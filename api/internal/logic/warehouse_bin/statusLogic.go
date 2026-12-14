package warehouse_bin

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
	"context"
	"fmt"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"net/http"
	"strings"

	"github.com/zeromicro/go-zero/core/logx"
)

type StatusLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewStatusLogic(ctx context.Context, svcCtx *svc.ServiceContext) *StatusLogic {
	return &StatusLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *StatusLogic) Status(req *types.WarehouseBinStatusRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	//1.货位是否存在
	id, err := primitive.ObjectIDFromHex(req.Id)
	if err != nil {
		l.Errorf("[Error]货位[%s]id转换：%s", req.Id, err.Error())
		resp.Code = http.StatusBadRequest
		resp.Msg = "请选择货位"
		return resp, nil
	}
	filter := bson.M{
		"_id":    id,
		"status": bson.M{"$ne": code.WarehouseBinStatusCode("删除")},
	}
	singleRes := l.svcCtx.WarehouseBinModel.FindOne(l.ctx, filter)
	var bin model.WarehouseBin
	switch singleRes.Err() {
	case nil: //货位存在
		if err = singleRes.Decode(&bin); err != nil {
			l.Errorf("[Error]解析重复货位:%s", err.Error())
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}

	case mongo.ErrNoDocuments: //货位不存在
		resp.Code = http.StatusBadRequest
		resp.Msg = "货位不存在"
		return resp, nil
	default:
		l.Errorf("[Error]查询货位[%s]:%s", req.Id, singleRes.Err().Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	//2.货架是否存在
	filter = bson.M{
		"_id":    bin.WarehouseRackId,
		"status": bson.M{"$ne": code.WarehouseRackStatusCode("删除")},
	}
	singleRes = l.svcCtx.WarehouseRackModel.FindOne(l.ctx, filter)
	var rack model.WarehouseRack
	switch singleRes.Err() {
	case nil: //货架存在
		if err = singleRes.Decode(&rack); err != nil {
			l.Errorf("[Error]解析重复货架:%s", err.Error())
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
		if rack.Status != 10 {
			resp.Code = http.StatusBadRequest
			resp.Msg = "请先激活货位所属的货架"
			return resp, nil
		}

	case mongo.ErrNoDocuments: //货架不存在
		resp.Code = http.StatusBadRequest
		resp.Msg = "货架不存在"
		return resp, nil
	default:
		l.Errorf("[Error]查询货架[%s]:%s", req.Id, singleRes.Err().Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	//3.库区是否存在
	//激活状态的库区才可以执行库存管理和操作
	filter = bson.M{
		"_id":    bin.WarehouseZoneId,
		"status": bson.M{"$ne": code.WarehouseZoneStatusCode("删除")},
	}
	zoneRes := l.svcCtx.WarehouseZoneModel.FindOne(l.ctx, filter)
	var zone model.WarehouseZone
	switch zoneRes.Err() {
	case nil:
		if err = zoneRes.Decode(&zone); err != nil {
			l.Errorf("[Error]解析库区[%s]:%s", bin.WarehouseZoneId.Hex(), err.Error())
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
		//库区是否在激活状态
		switch zone.Status {
		case 10: //激活
		default: //非激活状态不能执行库存管理和操作
			resp.Code = http.StatusBadRequest
			resp.Msg = fmt.Sprintf("库区%s，无法执行操作", code.WarehouseZoneStatusText(zone.Status))
			return resp, nil
		}
	case mongo.ErrNoDocuments:
		resp.Code = http.StatusBadRequest
		resp.Msg = "所属库区不存在"
		return resp, nil
	default:
		l.Errorf("[Error]查询库区[%s]：%s", bin.WarehouseZoneId.Hex(), zoneRes.Err().Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	//3.仓库是否存在
	//激活状态的仓库才可以执行库存管理和操作
	filter = bson.M{
		"_id":    bin.WarehouseId,
		"status": bson.M{"$ne": code.WarehouseStatusCode("删除")},
	}
	warehouseRes := l.svcCtx.WarehouseModel.FindOne(l.ctx, filter)
	switch warehouseRes.Err() {
	case nil:
		var warehouse model.Warehouse
		if err = warehouseRes.Decode(&warehouse); err != nil {
			l.Errorf("[Error]解析仓库[%s]:%s", bin.WarehouseId.Hex(), err.Error())
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
		//仓库是否在激活状态
		switch warehouse.Status {
		case 10: //激活
		default: //非激活状态不能执行库存管理和操作
			resp.Code = http.StatusBadRequest
			resp.Msg = fmt.Sprintf("仓库%s，无法执行操作", code.WarehouseStatusText(warehouse.Status))
			return resp, nil
		}
	case mongo.ErrNoDocuments:
		resp.Code = http.StatusBadRequest
		resp.Msg = "所属仓库不存在"
		return resp, nil
	default:
		l.Errorf("[Error]查询仓库[%s]：%s", bin.WarehouseId.Hex(), warehouseRes.Err().Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	//4.货位状态修改为“删除”时，校验库存与未完结入库单引用
	if strings.TrimSpace(req.Status) == "删除" {
		invCount, invErr := l.svcCtx.InventoryModel.CountDocuments(l.ctx, bson.M{
			"warehouse_bin_id": id.Hex(),
			"$or": []bson.M{
				{"available_quantity": bson.M{"$gt": 0}},
				{"locked_quantity": bson.M{"$gt": 0}},
				{"frozen_quantity": bson.M{"$gt": 0}},
			},
		})
		if invErr != nil {
			l.Errorf("查询货位[%s]库存引用: %v", req.Id, invErr)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
		if invCount > 0 {
			resp.Code = http.StatusBadRequest
			resp.Msg = "货位中仍存在在库/锁定/冻结库存，不能删除"
			return resp, nil
		}
		inboundCount, inErr := l.svcCtx.InboundReceiptModel.CountDocuments(l.ctx, bson.M{
			"status":                     bson.M{"$nin": []string{"入库完成", "作废"}},
			"materials.warehouse_bin_id": id.Hex(),
		})
		if inErr != nil {
			l.Errorf("查询货位[%s]未完结入库单引用: %v", req.Id, inErr)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
		if inboundCount > 0 {
			resp.Code = http.StatusBadRequest
			resp.Msg = "货位仍被未完结的入库单引用，不能删除"
			return resp, nil
		}
	}

	//5.修改货位状态
	var update = bson.M{
		"$set": bson.M{
			"status": code.WarehouseBinStatusCode(req.Status),
		},
	}
	_, err = l.svcCtx.WarehouseBinModel.UpdateByID(l.ctx, id, &update)
	if err != nil {
		l.Errorf("[Error]修改货位[%s]状态：%s", req.Id, err.Error())
		resp.Msg = "服务器内部错误"
		resp.Code = http.StatusInternalServerError
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
