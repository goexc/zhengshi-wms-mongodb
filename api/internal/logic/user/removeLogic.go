package user

import (
	"context"
	"fmt"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"net/http"
	"strings"

	"api/internal/svc"
	"api/internal/types"

	"github.com/zeromicro/go-zero/core/logx"
)

type RemoveLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewRemoveLogic(ctx context.Context, svcCtx *svc.ServiceContext) *RemoveLogic {
	return &RemoveLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *RemoveLogic) Remove(req *types.UserIdRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	//1.确定用户存在并删除
	targetUID := strings.TrimSpace(req.Id)
	id, err := primitive.ObjectIDFromHex(targetUID)
	if err != nil {
		l.Errorf("解析用户id[%s]: %v", req.Id, err)
		resp.Msg = "参数错误"
		resp.Code = http.StatusBadRequest
		return resp, nil
	}

	if targetUID == l.svcCtx.Config.Ids.User || (actorUID(l.ctx) != "" && targetUID == actorUID(l.ctx)) {
		resp.Code = http.StatusBadRequest
		resp.Msg = "禁止删除系统根账号或当前登录账号"
		return resp, nil
	}
	actorSuper, err := isActorSuperAdmin(l.ctx, l.svcCtx)
	if err != nil {
		l.Errorf("校验操作人权限失败: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	targetSuper, err := isTargetSuperAdmin(l.ctx, l.svcCtx, targetUID)
	if err != nil {
		l.Errorf("校验目标用户权限失败: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	if !actorSuper && targetSuper {
		resp.Code = http.StatusForbidden
		resp.Msg = "仅超级管理员可删除超级管理员账号"
		return resp, nil
	}

	var filter = bson.M{"_id": id}
	singleRes := l.svcCtx.UserModel.FindOneAndDelete(l.ctx, filter)
	switch singleRes.Err() {
	case nil: //发现并成功删除
	case mongo.ErrNoDocuments:
		resp.Msg = "用户不存在"
		resp.Code = http.StatusBadRequest
		return resp, nil
	default:
		l.Errorf("查询并删除用户[%s]: %v", targetUID, singleRes.Err())
		resp.Msg = "服务器内部错误"
		resp.Code = http.StatusInternalServerError
		return resp, nil
	}

	//2.解绑旧角色
	_, err = l.svcCtx.Enforcer.DeleteRolesForUser(fmt.Sprintf("user_%s", targetUID))
	if err != nil {
		l.Errorf("用户[%s]清空角色: %v", targetUID, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
