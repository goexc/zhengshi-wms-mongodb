package user

import (
	"api/internal/svc"
	"api/internal/types"
	"context"
	"fmt"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"net/http"
	"strings"
	"time"

	"github.com/zeromicro/go-zero/core/logx"
)

type StatusLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewStatusLogic(ctx context.Context, svcCtx *svc.ServiceContext) *StatusLogic {
	return &StatusLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *StatusLogic) Status(req *types.UserStatusRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	if len(req.Id) == 0 {
		resp.Code = http.StatusBadRequest
		resp.Msg = "请选择用户"
		return resp, nil
	}

	// 1.用户是否存在
	var ids = make([]primitive.ObjectID, 0, len(req.Id))
	var hexIDs = make([]string, 0, len(req.Id))
	actorSuper, err := isActorSuperAdmin(l.ctx, l.svcCtx)
	if err != nil {
		l.Errorf("校验操作人权限失败: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	currentActor := actorUID(l.ctx)
	for _, rawID := range req.Id {
		trimmed := strings.TrimSpace(rawID)
		userId, e := primitive.ObjectIDFromHex(trimmed)
		if e != nil {
			l.Errorf("用户[%s]id转换: %v", rawID, e)
			resp.Code = http.StatusBadRequest
			resp.Msg = "参数错误"
			return resp, nil
		}
		if req.Status != "启用" {
			if trimmed == l.svcCtx.Config.Ids.User || (currentActor != "" && trimmed == currentActor) {
				resp.Code = http.StatusBadRequest
				resp.Msg = "禁止禁用或删除系统根账号或当前登录账号"
				return resp, nil
			}
		}
		if !actorSuper {
			targetSuper, e := isTargetSuperAdmin(l.ctx, l.svcCtx, trimmed)
			if e != nil {
				l.Errorf("校验目标用户[%s]权限失败: %v", trimmed, e)
				resp.Code = http.StatusInternalServerError
				resp.Msg = "服务器内部错误"
				return resp, nil
			}
			if targetSuper {
				resp.Code = http.StatusForbidden
				resp.Msg = "仅超级管理员可变更超级管理员状态"
				return resp, nil
			}
		}
		ids = append(ids, userId)
		hexIDs = append(hexIDs, trimmed)
	}

	var filter = bson.M{"_id": bson.M{"$in": ids}, "status": bson.M{"$ne": "删除"}}
	count, err := l.svcCtx.UserModel.CountDocuments(l.ctx, filter)
	if err != nil {
		l.Errorf("查询用户[%s]是否存在: %v", strings.Join(hexIDs, ","), err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	if count < int64(len(ids)) {
		resp.Code = http.StatusBadRequest
		resp.Msg = "部分用户不存在"
		return resp, nil
	}

	//2.修改用户状态（非启用态同步递增 token_version 立即吊销所有旧令牌）
	update := bson.M{
		"$set": bson.M{
			"status":     req.Status,
			"updated_at": time.Now().Unix(),
		},
	}
	if req.Status != "启用" {
		update["$inc"] = bson.M{"token_version": 1}
	}

	_, err = l.svcCtx.UserModel.UpdateMany(l.ctx, filter, &update)
	if err != nil {
		l.Errorf("更新用户[%s]状态: %v", strings.Join(hexIDs, ","), err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	if req.Status == "删除" && l.svcCtx.Enforcer != nil {
		for _, hexID := range hexIDs {
			if _, e := l.svcCtx.Enforcer.DeleteRolesForUser(fmt.Sprintf("user_%s", hexID)); e != nil {
				l.Errorf("软删用户[%s]清空角色失败: %v", hexID, e)
				resp.Code = http.StatusInternalServerError
				resp.Msg = "服务内部错误"
				return resp, nil
			}
		}
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"

	return resp, nil
}
