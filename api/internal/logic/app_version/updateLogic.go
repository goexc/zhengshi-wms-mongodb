package app_version

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
	"context"
	"errors"
	"net/http"
	"strings"
	"time"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/mongo"
)

type UpdateLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

// 编辑移动端版本
func NewUpdateLogic(ctx context.Context, svcCtx *svc.ServiceContext) *UpdateLogic {
	return &UpdateLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *UpdateLogic) Update(req *types.AppVersionSaveRequest) (*types.AppVersionSaveResponse, error) {
	resp := &types.AppVersionSaveResponse{Code: http.StatusBadRequest}

	oid, err := parseObjectID(req.Id)
	if err != nil {
		resp.Msg = "版本 ID 无效"
		return resp, nil
	}

	var existing model.AppVersion
	err = l.svcCtx.AppVersionModel.FindOne(l.ctx, bson.M{"_id": oid, "deleted_at": 0}).Decode(&existing)
	if err != nil {
		if errors.Is(err, mongo.ErrNoDocuments) {
			resp.Code = http.StatusNotFound
			resp.Msg = "版本记录不存在"
			return resp, nil
		}
		l.Errorf("find app version %s failed: %v", req.Id, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "查询版本记录失败"
		return resp, nil
	}

	if platform := strings.ToLower(strings.TrimSpace(req.Platform)); platform != "" && platform != existing.Platform {
		resp.Msg = "不允许修改已有版本的平台类型"
		return resp, nil
	}
	if req.VersionCode != 0 && req.VersionCode != existing.VersionCode {
		resp.Msg = "不允许修改已有版本的整型版本号"
		return resp, nil
	}

	versionName := strings.TrimSpace(req.VersionName)
	if !ValidateVersionName(versionName) {
		resp.Msg = "展示版本号格式不正确（示例：2.0.4）"
		return resp, nil
	}
	if req.MinSupportedVersionCode < 0 || req.MinSupportedVersionCode > existing.VersionCode {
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

	uid, _ := l.ctx.Value("uid").(string)
	uname, _ := l.ctx.Value("name").(string)
	now := time.Now().Unix()

	updateFields := bson.M{
		"version_name":               versionName,
		"min_supported_version_code": req.MinSupportedVersionCode,
		"force_update":               req.ForceUpdate,
		"title":                      title,
		"release_notes":              releaseNotes,
		"updater_id":                 uid,
		"updater_name":               uname,
		"updated_at":                 now,
	}

	nextFileName := strings.TrimSpace(req.FileName)
	var releasedOldFile string
	if nextFileName != "" && nextFileName != existing.FileName {
		if existing.Status == code.AppVersionStatusPublished {
			resp.Code = http.StatusConflict
			resp.Msg = "已发布版本不允许替换安装包，请先下架或新建更高版本"
			return resp, nil
		}
		if !ValidateFileNameForPlatform(existing.Platform, nextFileName) {
			resp.Msg = "安装包文件名格式与目标平台不匹配"
			return resp, nil
		}
		dir, dirErr := ReleaseDir(l.svcCtx)
		if dirErr != nil {
			l.Errorf("resolve release dir failed: %v", dirErr)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务端安装包目录配置异常"
			return resp, nil
		}
		fileSize, shaDigest, inspectErr := InspectPackageFile(dir, existing.Platform, nextFileName)
		if inspectErr != nil {
			resp.Msg = inspectErr.Error()
			return resp, nil
		}
		if existing.Platform == code.AppPlatformAndroid {
			if _, apkErr := VerifyAndroidApkOnDisk(dir, nextFileName, ExpectedAndroidPackageName(l.svcCtx), existing.VersionCode, versionName); apkErr != nil {
				resp.Msg = apkErr.Error()
				return resp, nil
			}
		}
		originalName := strings.TrimSpace(req.OriginalFileName)
		if originalName == "" {
			originalName = nextFileName
		}
		updateFields["file_name"] = nextFileName
		updateFields["original_file_name"] = originalName
		updateFields["file_size"] = fileSize
		updateFields["sha256"] = shaDigest
		updateFields["file_pruned"] = false
		updateFields["file_pruned_at"] = int64(0)

		releasedOldFile = existing.FileName
		existing.FileName = nextFileName
		existing.OriginalFileName = originalName
		existing.FileSize = fileSize
		existing.Sha256 = shaDigest
		existing.FilePruned = false
		existing.FilePrunedAt = 0
	} else if existing.Platform == code.AppPlatformAndroid && versionName != existing.VersionName && !existing.FilePruned && strings.TrimSpace(existing.FileName) != "" {
		if dir, dirErr := ReleaseDir(l.svcCtx); dirErr == nil && FileExistsOnDisk(dir, existing.FileName) {
			if _, apkErr := VerifyAndroidApkOnDisk(dir, existing.FileName, ExpectedAndroidPackageName(l.svcCtx), existing.VersionCode, versionName); apkErr != nil {
				resp.Msg = apkErr.Error()
				return resp, nil
			}
		}
	}

	updateFilter := bson.M{"_id": oid, "deleted_at": 0}
	if releasedOldFile != "" {
		// 替换安装包时原子校验记录仍未处于已发布状态，防 TOCTOU 竞态
		updateFilter["status"] = bson.M{"$ne": code.AppVersionStatusPublished}
	}
	updateRes, err := l.svcCtx.AppVersionModel.UpdateOne(l.ctx, updateFilter, bson.M{"$set": updateFields})
	if err != nil {
		l.Errorf("update app version %s failed: %v", req.Id, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "更新版本记录失败"
		return resp, nil
	}
	if updateRes.MatchedCount != 1 {
		resp.Code = http.StatusConflict
		resp.Msg = "版本状态已变化或已发布，请刷新后重试"
		return resp, nil
	}

	if releasedOldFile != "" {
		PruneApkFiles(l.ctx, l.svcCtx, releasedOldFile)
	}

	existing.VersionName = versionName
	existing.MinSupportedVersionCode = req.MinSupportedVersionCode
	existing.ForceUpdate = req.ForceUpdate
	existing.Title = title
	existing.ReleaseNotes = releaseNotes
	existing.UpdaterId = uid
	existing.UpdaterName = uname
	existing.UpdatedAt = now

	resp.Code = http.StatusOK
	resp.Msg = "更新成功"
	resp.Data = ToAppVersionItem(existing, l.svcCtx.Config.AppRelease.PublicBaseUrl)
	return resp, nil
}
