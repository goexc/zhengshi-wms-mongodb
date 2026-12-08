package app_version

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

type CheckLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

// 移动端版本检测
func NewCheckLogic(ctx context.Context, svcCtx *svc.ServiceContext) *CheckLogic {
	return &CheckLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *CheckLogic) Check(req *types.AppVersionCheckRequest) (*types.AppVersionCheckResponse, error) {
	resp := &types.AppVersionCheckResponse{Code: http.StatusBadRequest}

	platform := strings.ToLower(strings.TrimSpace(req.Platform))
	if !code.IsValidAppPlatform(platform) {
		resp.Msg = "仅支持 Android / Windows 平台版本检测"
		return resp, nil
	}
	if req.VersionCode < 1 {
		resp.Msg = "客户端版本号必须大于 0"
		return resp, nil
	}

	appID := NormalizeAppIDForPlatform(req.AppId, platform)
	opts := options.Find().SetSort(bson.D{{Key: "version_code", Value: -1}, {Key: "updated_at", Value: -1}})
	cursor, err := l.svcCtx.AppVersionModel.Find(l.ctx, bson.M{
		"deleted_at": 0,
		"app_id":     appID,
		"platform":   platform,
		"status":     code.AppVersionStatusPublished,
	}, opts)
	if err != nil {
		l.Errorf("query published app versions failed: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "版本检测失败，请稍后重试"
		return resp, nil
	}
	defer cursor.Close(l.ctx)

	var published []model.AppVersion
	if err = cursor.All(l.ctx, &published); err != nil {
		l.Errorf("decode published app versions failed: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "版本检测失败，请稍后重试"
		return resp, nil
	}

	// Ensure candidate downloadable versions actually exist on disk so a missing file never bricks clients.
	dir, dirErr := ReleaseDir(l.svcCtx)
	for i := range published {
		if !published[i].FilePruned && strings.TrimSpace(published[i].FileName) != "" {
			if dirErr != nil || !FileExistsOnDisk(dir, published[i].FileName) {
				l.Errorf("published app version %s (%d) apk missing on disk: %s", published[i].VersionName, published[i].VersionCode, published[i].FileName)
				published[i].FilePruned = true
			}
		}
	}

	latest, updateMode, effectiveMinCode := EvaluateUpdate(req.VersionCode, published)
	resp.Code = http.StatusOK
	resp.Msg = "成功"
	if latest == nil {
		resp.Data = types.AppVersionCheckData{
			HasUpdate:               false,
			UpdateMode:              code.AppUpdateModeNone,
			MinSupportedVersionCode: effectiveMinCode,
		}
		return resp, nil
	}

	hasUpdate := updateMode != code.AppUpdateModeNone
	resp.Data = types.AppVersionCheckData{
		HasUpdate:               hasUpdate,
		UpdateMode:              updateMode,
		LatestVersionName:       latest.VersionName,
		LatestVersionCode:       latest.VersionCode,
		MinSupportedVersionCode: effectiveMinCode,
		Title:                   latest.Title,
		ReleaseNotes:            latest.ReleaseNotes,
		DownloadUrl:             BuildDownloadURL(l.svcCtx.Config.AppRelease.PublicBaseUrl, latest.Id.Hex(), latest.VersionCode),
		FileSize:                latest.FileSize,
		Sha256:                  latest.Sha256,
		PublishedAt:             latest.PublishedAt,
	}
	return resp, nil
}
