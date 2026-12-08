package app_version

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
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo/options"
)

type PaginateLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

// 移动端版本分页
func NewPaginateLogic(ctx context.Context, svcCtx *svc.ServiceContext) *PaginateLogic {
	return &PaginateLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *PaginateLogic) Paginate(req *types.AppVersionPageRequest) (*types.AppVersionPageResponse, error) {
	resp := &types.AppVersionPageResponse{Code: http.StatusBadRequest}

	page := req.Page
	size := req.Size
	if page < 1 {
		resp.Msg = "页数必须大于等于 1"
		return resp, nil
	}
	if size < 5 || size > 100 {
		resp.Msg = "每页条数须在 5 到 100 之间"
		return resp, nil
	}

	filter := bson.M{"deleted_at": 0}
	if platform := strings.ToLower(strings.TrimSpace(req.Platform)); platform != "" {
		if !code.IsValidAppPlatform(platform) {
			resp.Msg = "不支持的平台类型"
			return resp, nil
		}
		filter["platform"] = platform
	}
	if status := strings.TrimSpace(req.Status); status != "" {
		if !code.IsValidAppVersionStatus(status) {
			resp.Msg = "不支持的版本状态"
			return resp, nil
		}
		filter["status"] = status
	}
	if keyword := strings.TrimSpace(req.Keyword); keyword != "" {
		escaped := regexp.QuoteMeta(keyword)
		pattern := primitive.Regex{Pattern: escaped, Options: "i"}
		filter["$or"] = bson.A{
			bson.M{"version_name": pattern},
			bson.M{"title": pattern},
			bson.M{"release_notes": pattern},
		}
	}

	total, err := l.svcCtx.AppVersionModel.CountDocuments(l.ctx, filter)
	if err != nil {
		l.Errorf("count app versions failed: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "查询版本数量失败"
		return resp, nil
	}

	opts := options.Find().
		SetSort(bson.D{{Key: "version_code", Value: -1}, {Key: "created_at", Value: -1}}).
		SetSkip((page - 1) * size).
		SetLimit(size)
	cursor, err := l.svcCtx.AppVersionModel.Find(l.ctx, filter, opts)
	if err != nil {
		l.Errorf("paginate app versions failed: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "查询版本列表失败"
		return resp, nil
	}
	defer cursor.Close(l.ctx)

	var docs []model.AppVersion
	if err = cursor.All(l.ctx, &docs); err != nil {
		l.Errorf("decode app versions failed: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "解析版本列表失败"
		return resp, nil
	}

	items := make([]types.AppVersionItem, 0, len(docs))
	baseURL := l.svcCtx.Config.AppRelease.PublicBaseUrl
	for _, doc := range docs {
		items = append(items, ToAppVersionItem(doc, baseURL))
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	resp.Data = types.AppVersionPaginate{
		Total:           total,
		KeepLatestFiles: KeepLatestFiles(l.svcCtx),
		List:            items,
	}
	return resp, nil
}
