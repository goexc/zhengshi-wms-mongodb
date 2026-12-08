package user

import (
	"api/pkg/cryptx"
	"context"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"net/http"
	"strings"
	"time"

	"api/internal/svc"
	"api/internal/types"

	"github.com/zeromicro/go-zero/core/logx"
)

type ChangePasswordLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewChangePasswordLogic(ctx context.Context, svcCtx *svc.ServiceContext) *ChangePasswordLogic {
	return &ChangePasswordLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *ChangePasswordLogic) ChangePassword(req *types.ChangePasswordRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	if strings.TrimSpace(req.Id) == "" {
		resp.Code = http.StatusBadRequest
		resp.Msg = "请选择用户"
		return resp, nil
	}

	// 1.用户是否存在
	targetUID := strings.TrimSpace(req.Id)
	id, err := primitive.ObjectIDFromHex(targetUID)
	if err != nil {
		l.Errorf("用户[%s]id转换: %v", req.Id, err)
		resp.Code = http.StatusBadRequest
		resp.Msg = "参数错误"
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
		resp.Msg = "仅超级管理员可修改超级管理员密码"
		return resp, nil
	}

	var filter = bson.M{"_id": id}
	singleRes := l.svcCtx.UserModel.FindOne(l.ctx, filter)
	switch singleRes.Err() {
	case nil: //用户存在
	case mongo.ErrNoDocuments: //用户不存在
		l.Errorf("用户[%s]不存在", targetUID)
		resp.Code = http.StatusBadRequest
		resp.Msg = "用户不存在"
		return resp, nil
	default: //其他错误
		l.Errorf("查询用户[%s]是否存在: %v", targetUID, singleRes.Err())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}

	//2.修改用户密码并递增 token_version 立即失效旧令牌
	update := bson.M{
		"$set": bson.M{
			"password":   cryptx.PasswordEncrypt(l.svcCtx.Config.Salt, strings.TrimSpace(req.Password)),
			"updated_at": time.Now().Unix(),
		},
		"$inc": bson.M{
			"token_version": 1,
		},
	}

	_, err = l.svcCtx.UserModel.UpdateByID(l.ctx, id, &update)
	if err != nil {
		l.Errorf("修改用户[%s]密码: %v", targetUID, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
