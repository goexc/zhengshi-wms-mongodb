package operating_entity

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
	"context"
	"net/http"
	"regexp"
	"strings"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/mongo/options"
)

type PageLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

// 经营主体分页
func NewPageLogic(ctx context.Context, svcCtx *svc.ServiceContext) *PageLogic {
	return &PageLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *PageLogic) Page(req *types.OperatingEntityPageRequest) (resp *types.OperatingEntityPageResponse, err error) {
	resp = &types.OperatingEntityPageResponse{
		Code: http.StatusOK,
		Msg:  "成功",
		Data: types.OperatingEntityPaginate{
			List: make([]types.OperatingEntity, 0),
		},
	}

	filter := bson.M{"is_deleted": false}
	if status := strings.TrimSpace(req.Status); status != "" {
		normalized, ok := code.NormalizeOperatingEntityStatus(status)
		if !ok {
			resp.Code = http.StatusBadRequest
			resp.Msg = "经营主体状态参数无效"
			return resp, nil
		}
		filter["status"] = normalized
	}
	if taxpayerType := strings.TrimSpace(req.TaxpayerType); taxpayerType != "" {
		normalized, ok := code.NormalizeTaxpayerType(taxpayerType)
		if !ok {
			resp.Code = http.StatusBadRequest
			resp.Msg = "纳税人类型参数无效"
			return resp, nil
		}
		filter["taxpayer_type"] = normalized
	}
	if kw := strings.TrimSpace(req.Keyword); kw != "" {
		escaped := regexp.QuoteMeta(kw)
		pattern := bson.M{"$regex": escaped, "$options": "i"}
		filter["$or"] = bson.A{
			bson.M{"name": pattern},
			bson.M{"short_name": pattern},
			bson.M{"code": pattern},
			bson.M{"unified_social_credit_identifier": pattern},
			bson.M{"legal_representative": pattern},
		}
	}

	total, err := l.svcCtx.OperatingEntityModel.CountDocuments(l.ctx, filter)
	if err != nil {
		l.Errorf("count operating entities failed: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "查询经营主体总数失败"
		return resp, nil
	}
	resp.Data.Total = total
	if total == 0 {
		return resp, nil
	}

	skip := (req.Page - 1) * req.Size
	findOpts := options.Find().
		SetSort(bson.D{
			{Key: "is_default", Value: -1},
			{Key: "sort_id", Value: 1},
			{Key: "created_at", Value: 1},
		}).
		SetSkip(skip).
		SetLimit(req.Size)

	cursor, err := l.svcCtx.OperatingEntityModel.Find(l.ctx, filter, findOpts)
	if err != nil {
		l.Errorf("find operating entities failed: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "查询经营主体列表失败"
		return resp, nil
	}
	defer cursor.Close(l.ctx)

	var docs []model.OperatingEntity
	if err = cursor.All(l.ctx, &docs); err != nil {
		l.Errorf("decode operating entities failed: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "解析经营主体列表失败"
		return resp, nil
	}

	list := make([]types.OperatingEntity, 0, len(docs))
	for _, doc := range docs {
		list = append(list, toOperatingEntityDTO(doc))
	}
	resp.Data.List = list
	return resp, nil
}
