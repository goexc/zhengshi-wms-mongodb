package app_version

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
	"context"
	"errors"
	"net/http"
	"time"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/mongo"
)

type RemoveLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

// 删除移动端版本
func NewRemoveLogic(ctx context.Context, svcCtx *svc.ServiceContext) *RemoveLogic {
	return &RemoveLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *RemoveLogic) Remove(req *types.AppVersionRemoveRequest) (*types.BaseResponse, error) {
	resp := &types.BaseResponse{Code: http.StatusBadRequest}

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
		l.Errorf("find app version %s for delete failed: %v", req.Id, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "查询版本记录失败"
		return resp, nil
	}

	if existing.Status == code.AppVersionStatusPublished {
		resp.Code = http.StatusConflict
		resp.Msg = "已发布版本不能删除，请先执行下架"
		return resp, nil
	}

	uid, _ := l.ctx.Value("uid").(string)
	uname, _ := l.ctx.Value("name").(string)
	now := time.Now().Unix()

	delRes, err := l.svcCtx.AppVersionModel.UpdateOne(
		l.ctx,
		bson.M{"_id": oid, "deleted_at": 0, "status": bson.M{"$ne": code.AppVersionStatusPublished}},
		bson.M{"$set": bson.M{
			"deleted_at":   now,
			"updater_id":   uid,
			"updater_name": uname,
			"updated_at":   now,
		}},
	)
	if err != nil {
		l.Errorf("soft delete app version %s failed: %v", req.Id, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "删除版本记录失败"
		return resp, nil
	}
	if delRes.MatchedCount != 1 {
		resp.Code = http.StatusConflict
		resp.Msg = "版本状态已变化或已发布，无法删除，请刷新后重试"
		return resp, nil
	}

	PruneApkFiles(l.ctx, l.svcCtx, existing.FileName)

	resp.Code = http.StatusOK
	resp.Msg = "删除成功"
	return resp, nil
}
