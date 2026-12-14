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

type StatusLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

// 变更移动端版本状态
func NewStatusLogic(ctx context.Context, svcCtx *svc.ServiceContext) *StatusLogic {
	return &StatusLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *StatusLogic) Status(req *types.AppVersionStatusRequest) (*types.BaseResponse, error) {
	resp := &types.BaseResponse{Code: http.StatusBadRequest}

	oid, err := parseObjectID(req.Id)
	if err != nil {
		resp.Msg = "版本 ID 无效"
		return resp, nil
	}
	targetStatus := strings.TrimSpace(req.Status)
	if !code.IsValidAppVersionStatus(targetStatus) {
		resp.Msg = "目标状态不合法（仅支持 draft / published / disabled）"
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
		l.Errorf("find app version %s for status update failed: %v", req.Id, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "查询版本记录失败"
		return resp, nil
	}

	if targetStatus == code.AppVersionStatusPublished {
		if existing.FilePruned || strings.TrimSpace(existing.FileName) == "" {
			resp.Msg = "该版本安装包已被清理，请重新上传安装包后再发布"
			return resp, nil
		}
		dir, dirErr := ReleaseDir(l.svcCtx)
		if dirErr != nil {
			l.Errorf("resolve release dir failed: %v", dirErr)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务端安装包目录配置异常"
			return resp, nil
		}
		if !FileExistsOnDisk(dir, existing.FileName) {
			resp.Msg = "服务器磁盘中未找到该版本安装包文件，请重新上传后再发布"
			return resp, nil
		}
		// 发布前复验文件大小、SHA-256 与 Android APK 清单一致性，防御磁盘文件被篡改或旧草稿失配
		diskSize, diskSha, inspectErr := InspectPackageFile(dir, existing.Platform, existing.FileName)
		if inspectErr != nil {
			l.Errorf("inspect package before publish %s: %v", req.Id, inspectErr)
			resp.Msg = "安装包校验失败，请重新上传后再发布"
			return resp, nil
		}
		if (existing.FileSize > 0 && diskSize != existing.FileSize) ||
			(strings.TrimSpace(existing.Sha256) != "" && !strings.EqualFold(diskSha, strings.TrimSpace(existing.Sha256))) {
			resp.Code = http.StatusConflict
			resp.Msg = "服务器磁盘安装包摘要或大小与记录不一致，请重新上传后再发布"
			return resp, nil
		}
		if existing.Platform == code.AppPlatformAndroid {
			if _, apkErr := VerifyAndroidApkOnDisk(dir, existing.FileName, ExpectedAndroidPackageName(l.svcCtx), existing.VersionCode, existing.VersionName); apkErr != nil {
				resp.Msg = apkErr.Error()
				return resp, nil
			}
		}
	}

	uid, _ := l.ctx.Value("uid").(string)
	uname, _ := l.ctx.Value("name").(string)
	now := time.Now().Unix()

	updateFields := bson.M{
		"status":       targetStatus,
		"updater_id":   uid,
		"updater_name": uname,
		"updated_at":   now,
	}
	if targetStatus == code.AppVersionStatusPublished && existing.PublishedAt == 0 {
		updateFields["published_at"] = now
	}

	statusRes, err := l.svcCtx.AppVersionModel.UpdateOne(
		l.ctx,
		bson.M{"_id": oid, "deleted_at": 0, "status": existing.Status},
		bson.M{"$set": updateFields},
	)
	if err != nil {
		l.Errorf("update app version %s status failed: %v", req.Id, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "状态变更失败"
		return resp, nil
	}
	if statusRes.MatchedCount != 1 {
		resp.Code = http.StatusConflict
		resp.Msg = "版本状态已变化，请刷新后重试"
		return resp, nil
	}

	PruneApkFiles(l.ctx, l.svcCtx)

	resp.Code = http.StatusOK
	resp.Msg = "状态已更新为" + code.AppVersionStatusLabel(targetStatus)
	return resp, nil
}
