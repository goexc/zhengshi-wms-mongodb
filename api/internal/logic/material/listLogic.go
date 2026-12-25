package material

import (
	"api/model"
	"context"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo/options"
	"net/http"
	"regexp"
	"strings"

	"api/internal/svc"
	"api/internal/types"

	"github.com/zeromicro/go-zero/core/logx"
)

type ListLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewListLogic(ctx context.Context, svcCtx *svc.ServiceContext) *ListLogic {
	return &ListLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *ListLogic) List(req *types.MaterialsRequest) (resp *types.MaterialsResponse, err error) {
	resp = new(types.MaterialsResponse)

	//1.构造过滤条件
	var filter = bson.M{}
	var option = options.Find().SetSort(bson.M{"created_at": -1}).SetSkip((req.Page - 1) * req.Size).SetLimit(req.Size)
	if strings.TrimSpace(req.Name) != "" {
		//i 表示不区分大小写
		regex := bson.M{"$regex": primitive.Regex{Pattern: regexp.QuoteMeta(strings.TrimSpace(req.Name)), Options: "i"}}
		filter["name"] = regex
	}

	if strings.TrimSpace(req.Material) != "" {
		filter["material"] = strings.TrimSpace(req.Material)
	}

	if strings.TrimSpace(req.Specification) != "" { //TODO:修改为模糊搜索
		//filter["specification"] = strings.TrimSpace(req.Specification)

		//i 表示不区分大小写
		regex := bson.M{"$regex": primitive.Regex{Pattern: regexp.QuoteMeta(strings.TrimSpace(req.Specification)), Options: "i"}}
		filter["specification"] = regex
	}

	if strings.TrimSpace(req.Model) != "" {
		//i 表示不区分大小写
		regex := bson.M{"$regex": primitive.Regex{Pattern: regexp.QuoteMeta(strings.TrimSpace(req.Model)), Options: "i"}}
		filter["model"] = regex
	}

	if strings.TrimSpace(req.SurfaceTreatment) != "" {
		filter["surface_treatment"] = strings.TrimSpace(req.SurfaceTreatment)
	}

	if strings.TrimSpace(req.StrengthGrade) != "" {
		filter["strength_grade"] = strings.TrimSpace(req.StrengthGrade)
	}

	//2.查询分页
	cur, err := l.svcCtx.MaterialModel.Find(l.ctx, filter, option)
	if err != nil {
		l.Errorf("[Error]物料分页:%s", err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	defer cur.Close(l.ctx)

	var materials []model.Material
	if err = cur.All(l.ctx, &materials); err != nil {
		l.Errorf("[Error]解析物料分页:%s", err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}

	//3.统计总数
	total, err := l.svcCtx.MaterialModel.CountDocuments(l.ctx, filter)
	if err != nil {
		l.Error("[Error]物料总数量：", err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	//4.查询物料价格
	var materialsId = make([]string, 0)
	for _, one := range materials {
		materialsId = append(materialsId, one.Id.Hex())
	}

	cur, err = l.svcCtx.MaterialPriceModel.Find(l.ctx, bson.M{
		"material":     bson.M{"$in": materialsId},
		"source_valid": bson.M{"$ne": false},
	})
	if err != nil {
		l.Errorf("[Error]查询物料列表单价:%s", err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	defer cur.Close(l.ctx)

	var prices []model.MaterialPrice
	if err = cur.All(l.ctx, &prices); err != nil {
		l.Errorf("[Error]解析物料单价分页:%s", err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}

	var pricesMap = make(map[string][]types.MaterialPrice)
	for _, one := range prices {
		pricesMap[one.Material] = append(pricesMap[one.Material], types.MaterialPrice{
			Price:               one.Price,
			CustomerId:          one.CustomerId,
			CustomerName:        one.CustomerName,
			Since:               one.CreatedAt,
			SourceType:          one.SourceType,
			SourceQuoteId:       one.SourceQuoteId,
			SourceDeliveryId:    one.SourceDeliveryId,
			SourceValid:         one.SourceValid || strings.TrimSpace(one.SourceInvalidReason) == "",
			SourceInvalidReason: one.SourceInvalidReason,
		})
	}

	resp.Data.Total = total
	resp.Data.List = make([]types.Material, 0)
	for _, m := range materials {
		resp.Data.List = append(resp.Data.List, types.Material{
			Id:               m.Id.Hex(),
			Name:             m.Name,
			Image:            m.Image,
			Material:         m.Material,
			Specification:    m.Specification,
			Model:            m.Model,
			SurfaceTreatment: m.SurfaceTreatment,
			StrengthGrade:    m.StrengthGrade,
			Quantity:         m.Quantity,
			Unit:             m.Unit,
			Remark:           m.Remark,
			Prices:           pricesMap[m.Id.Hex()],
			Creator:          m.Creator.Hex(),
			CreatorName:      m.CreatorName,
			CreatedAt:        m.CreatedAt,
			UpdatedAt:        m.UpdatedAt,
		})
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
