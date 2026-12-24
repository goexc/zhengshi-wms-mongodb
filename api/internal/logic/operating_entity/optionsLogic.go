package operating_entity

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
	"context"
	"net/http"
	"strings"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/mongo/options"
)

type OptionsLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

// 经营主体下拉选项
func NewOptionsLogic(ctx context.Context, svcCtx *svc.ServiceContext) *OptionsLogic {
	return &OptionsLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *OptionsLogic) Options(req *types.OperatingEntityOptionsRequest) (resp *types.OperatingEntityOptionsResponse, err error) {
	resp = &types.OperatingEntityOptionsResponse{
		Code: http.StatusOK,
		Msg:  "成功",
		Data: make([]types.OperatingEntityOption, 0),
	}

	filter := bson.M{"is_deleted": false}
	switch strings.ToLower(strings.TrimSpace(req.Status)) {
	case "", code.OperatingEntityStatusActive:
		filter["status"] = code.OperatingEntityStatusActive
	case code.OperatingEntityStatusDisabled:
		filter["status"] = code.OperatingEntityStatusDisabled
	case "all":
		// 全部未删除主体（供历史筛选使用）
	default:
		resp.Code = http.StatusBadRequest
		resp.Msg = "状态筛选参数无效"
		return resp, nil
	}

	findOpts := options.Find().SetSort(bson.D{
		{Key: "is_default", Value: -1},
		{Key: "sort_id", Value: 1},
		{Key: "created_at", Value: 1},
	})
	cursor, err := l.svcCtx.OperatingEntityModel.Find(l.ctx, filter, findOpts)
	if err != nil {
		l.Errorf("find operating entity options failed: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "查询经营主体选项失败"
		return resp, nil
	}
	defer cursor.Close(l.ctx)

	var docs []model.OperatingEntity
	if err = cursor.All(l.ctx, &docs); err != nil {
		l.Errorf("decode operating entity options failed: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "解析经营主体选项失败"
		return resp, nil
	}

	opts := make([]types.OperatingEntityOption, 0, len(docs))
	for _, doc := range docs {
		opts = append(opts, toOperatingEntityOptionDTO(doc))
	}
	resp.Data = opts
	return resp, nil
}
