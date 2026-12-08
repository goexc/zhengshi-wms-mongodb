package account

import (
	"api/model"
	"context"
	"fmt"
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

type EditProfileLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewEditProfileLogic(ctx context.Context, svcCtx *svc.ServiceContext) *EditProfileLogic {
	return &EditProfileLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *EditProfileLogic) EditProfile(req *types.ProfileRequest) (resp *types.BaseResponse, err error) {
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
		fmt.Printf("[Error]个人[%s]id转换：%s\n", uid, err.Error())
		resp.Code = http.StatusBadRequest
		resp.Msg = "参数错误"
		return resp, nil
	}

	var filter = bson.M{"_id": id}
	singleRes := l.svcCtx.UserModel.FindOne(l.ctx, filter)
	switch singleRes.Err() {
	case nil: //个人存在
	case mongo.ErrNoDocuments: //个人不存在
		fmt.Printf("[Error]个人[%s]不存在\n", uid)
		resp.Code = http.StatusBadRequest
		resp.Msg = "个人不存在"
		return resp, nil
	default: //其他错误
		l.Errorf("查询个人[%s]: %v", uid, singleRes.Err())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}

	//2.账号名称、手机号码、Email是否重复
	var or = []bson.M{
		{"name": strings.TrimSpace(req.Name)},
		{"mobile": strings.TrimSpace(req.Mobile)},
	}
	if strings.TrimSpace(req.Email) != "" {
		or = append(or, bson.M{"email": req.Email})
	}

	filter = bson.M{
		"_id": bson.M{
			"$ne": id,
		},
		"$or": or,
	}

	singleRes = l.svcCtx.UserModel.FindOne(l.ctx, filter)
	switch singleRes.Err() {
	case nil:
		var one model.User
		if err = singleRes.Decode(&one); err != nil {
			fmt.Printf("[Error]解析重复个人:%s\n", err.Error())
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}

		switch true {
		case one.Name == strings.TrimSpace(req.Name):
			resp.Msg = "账号名称重复"
		case one.Mobile == strings.TrimSpace(req.Mobile):
			resp.Msg = "手机号码重复"
		case one.Email != "" && one.Email == strings.TrimSpace(req.Email):
			resp.Msg = "Email重复"
		}

		resp.Code = http.StatusBadRequest
		return resp, nil
	case mongo.ErrNoDocuments: //账号名称、手机号码、Email未占用
	default:
		fmt.Printf("[Error]查询重复个人:%s\n", singleRes.Err().Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	//3.更新个人基础资料（禁止在个人中心接口修改部门、角色、状态与头像，密码和头像请走专用接口）
	update := bson.M{
		"$set": bson.M{
			"name":       strings.TrimSpace(req.Name),
			"mobile":     strings.TrimSpace(req.Mobile),
			"email":      strings.TrimSpace(req.Email),
			"sex":        strings.TrimSpace(req.Sex),
			"remark":     strings.TrimSpace(req.Remark),
			"updated_at": time.Now().Unix(),
		},
	}

	_, err = l.svcCtx.UserModel.UpdateByID(l.ctx, id, &update)
	if err != nil {
		fmt.Printf("[Error]更新个人[%s]信息：%s\n", uid, err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
