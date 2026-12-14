package app_version

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
	"context"
	"net/http"
	"strings"
	"time"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
)

type AddLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

// 新增移动端版本
func NewAddLogic(ctx context.Context, svcCtx *svc.ServiceContext) *AddLogic {
	return &AddLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *AddLogic) Add(req *types.AppVersionSaveRequest) (*types.AppVersionSaveResponse, error) {
	resp := &types.AppVersionSaveResponse{Code: http.StatusBadRequest}

	platform := strings.ToLower(strings.TrimSpace(req.Platform))
	if platform == "" {
		platform = code.AppPlatformAndroid
	}
	if !code.IsValidAppPlatform(platform) {
		resp.Msg = "仅支持 Android / Windows 平台"
		return resp, nil
	}

	versionName := strings.TrimSpace(req.VersionName)
	if !ValidateVersionName(versionName) {
		resp.Msg = "展示版本号格式不正确（示例：2.0.4）"
		return resp, nil
	}
	if req.VersionCode < 1 {
		resp.Msg = "整型版本号必须为大于 0 的整数"
		return resp, nil
	}
	if req.MinSupportedVersionCode < 0 || req.MinSupportedVersionCode > req.VersionCode {
		resp.Msg = "最低兼容版本号不能小于 0 且不能大于当前版本号"
		return resp, nil
	}

	title := strings.TrimSpace(req.Title)
	if title == "" || len([]rune(title)) > 100 {
		resp.Msg = "请填写 1~100 字的更新标题"
		return resp, nil
	}
	releaseNotes := strings.TrimSpace(req.ReleaseNotes)
	if releaseNotes == "" || len([]rune(releaseNotes)) > 4000 {
		resp.Msg = "请填写 1~4000 字的更新说明"
		return resp, nil
	}

	fileName := strings.TrimSpace(req.FileName)
	if !ValidateFileNameForPlatform(platform, fileName) {
		resp.Msg = "请先上传与目标平台匹配的有效安装包"
		return resp, nil
	}

	dir, err := ReleaseDir(l.svcCtx)
	if err != nil {
		l.Errorf("resolve release dir failed: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务端安装包目录配置异常"
		return resp, nil
	}

	fileSize, shaDigest, err := InspectPackageFile(dir, platform, fileName)
	if err != nil {
		resp.Msg = err.Error()
		return resp, nil
	}
	if platform == code.AppPlatformAndroid {
		if _, apkErr := VerifyAndroidApkOnDisk(dir, fileName, ExpectedAndroidPackageName(l.svcCtx), req.VersionCode, versionName); apkErr != nil {
			resp.Msg = apkErr.Error()
			return resp, nil
		}
	}

	appID := code.DefaultAppIDForPlatform(platform)
	existingCount, err := l.svcCtx.AppVersionModel.CountDocuments(l.ctx, bson.M{
		"deleted_at":   0,
		"app_id":       appID,
		"platform":     platform,
		"version_code": req.VersionCode,
	})
	if err != nil {
		l.Errorf("check duplicate app version_code failed: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "校验版本号唯一性失败"
		return resp, nil
	}
	if existingCount > 0 {
		resp.Code = http.StatusConflict
		resp.Msg = "该整型版本号已存在，请递增版本号后重试"
		return resp, nil
	}

	uid, _ := l.ctx.Value("uid").(string)
	uname, _ := l.ctx.Value("name").(string)
	now := time.Now().Unix()

	originalName := strings.TrimSpace(req.OriginalFileName)
	if originalName == "" {
		originalName = fileName
	}

	doc := model.AppVersion{
		Id:                      primitive.NewObjectID(),
		AppId:                   appID,
		Platform:                platform,
		VersionName:             versionName,
		VersionCode:             req.VersionCode,
		MinSupportedVersionCode: req.MinSupportedVersionCode,
		ForceUpdate:             req.ForceUpdate,
		Title:                   title,
		ReleaseNotes:            releaseNotes,
		FileName:                fileName,
		OriginalFileName:        originalName,
		FileSize:                fileSize,
		Sha256:                  shaDigest,
		FilePruned:              false,
		FilePrunedAt:            0,
		Status:                  code.AppVersionStatusDraft,
		PublishedAt:             0,
		CreatorId:               uid,
		CreatorName:             uname,
		UpdaterId:               uid,
		UpdaterName:             uname,
		CreatedAt:               now,
		UpdatedAt:               now,
		DeletedAt:               0,
	}

	if _, err = l.svcCtx.AppVersionModel.InsertOne(l.ctx, &doc); err != nil {
		if isDuplicateKeyErr(err) {
			resp.Code = http.StatusConflict
			resp.Msg = "该整型版本号已存在，请递增版本号后重试"
			return resp, nil
		}
		l.Errorf("insert app version failed: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "保存版本记录失败"
		return resp, nil
	}

	PruneApkFiles(l.ctx, l.svcCtx)

	resp.Code = http.StatusOK
	resp.Msg = "创建成功（当前为草稿状态，请确认后发布）"
	resp.Data = ToAppVersionItem(doc, l.svcCtx.Config.AppRelease.PublicBaseUrl)
	return resp, nil
}
