package account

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

func (l *ChangePasswordLogic) ChangePassword(req *types.ProfilePasswordRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	uid, ok := l.ctx.Value("uid").(string)
	uid = strings.TrimSpace(uid)
	if !ok || uid == "" {
		resp.Code = http.StatusUnauthorized
		resp.Msg = "请登录"
		return resp, nil
	}

	// 1.个人是否存在
	id, err := primitive.ObjectIDFromHex(uid)
	if err != nil {
		l.Errorf("个人[%s]id转换: %v", uid, err)
		resp.Code = http.StatusBadRequest
		resp.Msg = "参数错误"
		return resp, nil
	}

	var filter = bson.M{"_id": id}
	update := bson.M{
		"$set": bson.M{
			"password":   cryptx.PasswordEncrypt(l.svcCtx.Config.Salt, strings.TrimSpace(req.Password)),
			"updated_at": time.Now().Unix(),
		},
		"$inc": bson.M{
			"token_version": 1,
		},
	}

	singleRes := l.svcCtx.UserModel.FindOneAndUpdate(l.ctx, filter, &update)
	switch singleRes.Err() {
	case nil: //个人存在
	case mongo.ErrNoDocuments: //个人不存在
		l.Errorf("个人[%s]不存在", uid)
		resp.Code = http.StatusBadRequest
		resp.Msg = "个人不存在"
		return resp, nil
	default: //其他错误
		l.Errorf("查询并修改个人[%s]密码: %v", uid, singleRes.Err())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
