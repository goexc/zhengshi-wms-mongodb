package outbound

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"context"
	"net/http"
	"regexp"
	"strings"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo/options"
)

type CustomerMaterialsLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewCustomerMaterialsLogic(ctx context.Context, svcCtx *svc.ServiceContext) *CustomerMaterialsLogic {
	return &CustomerMaterialsLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

// CustomerMaterials 查询某客户历史常购物料列表（无任何价格字段，供仓库极速开单快捷勾选）。
func (l *CustomerMaterialsLogic) CustomerMaterials(req *types.OutboundCustomerMaterialsRequest) (*types.OutboundCustomerMaterialsResponse, error) {
	resp := &types.OutboundCustomerMaterialsResponse{
		Data: make([]types.OutboundCustomerMaterialItem, 0),
	}

	customerId := strings.TrimSpace(req.CustomerId)
	if _, err := primitive.ObjectIDFromHex(customerId); err != nil {
		resp.Code = http.StatusBadRequest
		resp.Msg = "客户参数错误"
		return resp, nil
	}

	limit := req.Limit
	if limit <= 0 {
		limit = 50
	}
	if limit > 200 {
		limit = 200
	}

	filter := bson.M{
		"customer_id":  customerId,
		"source_valid": bson.M{"$ne": false},
	}
	keyword := strings.TrimSpace(req.Keyword)
	if keyword != "" {
		rx := bson.M{"$regex": primitive.Regex{Pattern: regexp.QuoteMeta(keyword), Options: "i"}}
		filter["$or"] = bson.A{
			bson.M{"material_name": rx},
			bson.M{"material_model": rx},
			bson.M{"material_specification": rx},
		}
	}

	opts := options.Find().
		SetSort(bson.D{{Key: "last_delivery_time", Value: -1}, {Key: "delivery_count", Value: -1}}).
		SetLimit(limit)

	cur, err := l.svcCtx.CustomerMaterialDeliveryModel.Find(l.ctx, filter, opts)
	if err != nil {
		l.Errorf("查询客户[%s]常购物料失败: %v", customerId, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	defer cur.Close(l.ctx)

	var deliveries []model.CustomerMaterialDelivery
	if err = cur.All(l.ctx, &deliveries); err != nil {
		l.Errorf("解析客户[%s]常购物料失败: %v", customerId, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	if len(deliveries) == 0 {
		resp.Code = http.StatusOK
		resp.Msg = "成功"
		return resp, nil
	}

	matOIDs := make([]primitive.ObjectID, 0, len(deliveries))
	for _, d := range deliveries {
		if oid, oidErr := primitive.ObjectIDFromHex(strings.TrimSpace(d.MaterialId)); oidErr == nil {
			matOIDs = append(matOIDs, oid)
		}
	}
	matMap := make(map[string]model.Material, len(matOIDs))
	if len(matOIDs) > 0 {
		mCur, mErr := l.svcCtx.MaterialModel.Find(l.ctx, bson.M{"_id": bson.M{"$in": matOIDs}})
		if mErr != nil {
			l.Errorf("关联查询物料档案失败: %v", mErr)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
		defer mCur.Close(l.ctx)
		var ms []model.Material
		if mErr = mCur.All(l.ctx, &ms); mErr != nil {
			l.Errorf("解析物料档案失败: %v", mErr)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
		for _, m := range ms {
			matMap[m.Id.Hex()] = m
		}
	}

	for _, d := range deliveries {
		m, exists := matMap[d.MaterialId]
		if !exists {
			continue
		}
		resp.Data = append(resp.Data, types.OutboundCustomerMaterialItem{
			MaterialId:       m.Id.Hex(),
			Name:             m.Name,
			Model:            m.Model,
			Specification:    m.Specification,
			Unit:             m.Unit,
			Material:         m.Material,
			SurfaceTreatment: m.SurfaceTreatment,
			StrengthGrade:    m.StrengthGrade,
			LastDeliveryTime: d.LastDeliveryTime,
			DeliveryCount:    d.DeliveryCount,
		})
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
