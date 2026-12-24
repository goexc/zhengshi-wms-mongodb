package auth

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/cryptx"
	"api/pkg/jwtx"
	"context"
	"fmt"
	"net/http"
	"strings"
	"time"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/mongo"
)

type LoginLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewLoginLogic(ctx context.Context, svcCtx *svc.ServiceContext) *LoginLogic {
	return &LoginLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

const (
	userTokenKey          = "token:user:%s:%s"
	loginFailKeyPrefix    = "auth:login:fail:"
	loginMaxFailures      = 10
	loginLockWindow       = 15 * time.Minute
)

func (l *LoginLogic) Login(req *types.LoginRequest) (resp *types.LoginResponse, err error) {
	//1.响应初始化
	resp = new(types.LoginResponse)
	mobile := strings.TrimSpace(req.Mobile)
	password := strings.TrimSpace(req.Password)

	//1.1 登录防爆破限流检查（连续失败达到阈值后临时锁定 15 分钟）
	failKey := loginFailKeyPrefix + mobile
	var failCount int
	if l.svcCtx.Cache != nil && mobile != "" {
		if cacheErr := l.svcCtx.Cache.GetCtx(l.ctx, failKey, &failCount); cacheErr == nil && failCount >= loginMaxFailures {
			resp.Code = http.StatusTooManyRequests
			resp.Msg = "登录失败次数过多，请 15 分钟后再试"
			return resp, nil
		}
	}

	recordLoginFailure := func() {
		if l.svcCtx.Cache == nil || mobile == "" {
			return
		}
		_ = l.svcCtx.Cache.SetWithExpireCtx(l.ctx, failKey, failCount+1, loginLockWindow)
	}

	//2.查询账号
	filter := bson.M{
		"mobile": mobile,
		"status": bson.M{"$ne": "删除"},
	}
	res := l.svcCtx.UserModel.FindOne(l.ctx, filter)

	switch res.Err() {
	case nil:
	case mongo.ErrClientDisconnected:
		l.Errorf("账号查询: MongoDB连接断开")
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	case mongo.ErrNoDocuments:
		// 执行一次哑口令哈希以拉平响应时延，防止通过时延侧信道探测账号是否存在
		_ = cryptx.PasswordEncrypt(l.svcCtx.Config.Salt, password)
		recordLoginFailure()
		resp.Code = http.StatusBadRequest
		resp.Msg = "账号或密码错误"
		return resp, nil
	default:
		l.Errorf("账号查询失败: %v", res.Err())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	//3.账号解析
	var user model.User
	if err = res.Decode(&user); err != nil {
		l.Errorf("账号数据解析失败: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	//4.恒定时间密码校验
	if !cryptx.PasswordMatch(l.svcCtx.Config.Salt, password, user.Password) {
		recordLoginFailure()
		resp.Code = http.StatusBadRequest
		resp.Msg = "账号或密码错误"
		return resp, nil
	}

	switch user.Status {
	case "启用":
	case "禁用":
		resp.Code = http.StatusBadRequest
		resp.Msg = "账号已禁用"
		return resp, nil
	default:
		resp.Code = http.StatusBadRequest
		resp.Msg = "账号状态异常，请咨询管理员"
		return resp, nil
	}

	// 登录成功后清理失败计数
	if l.svcCtx.Cache != nil && mobile != "" && failCount > 0 {
		_ = l.svcCtx.Cache.DelCtx(l.ctx, failKey)
	}

	//5.生成token
	now := time.Now()
	deviceType := strings.TrimSpace(req.DeviceType)
	if deviceType == "" {
		deviceType = "web"
	}
	token, err := jwtx.GetTokenWithVersion(l.svcCtx.Config.Auth.AccessSecret, user.Id.Hex(), user.Name, deviceType, now.Unix(), l.svcCtx.Config.Auth.AccessExpire, user.TokenVersion)
	if err != nil {
		l.Errorf("账号[%s]生成token失败: %v", user.Name, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}

	logx.Infof("user id:%s", user.Id.Hex())
	//6.缓存token
	err = l.svcCtx.Cache.SetWithExpireCtx(l.ctx, fmt.Sprintf(userTokenKey, user.Id.Hex(), deviceType), token, time.Duration(l.svcCtx.Config.Auth.AccessExpire)*time.Second)
	if err != nil {
		l.Errorf("缓存用户[%s]Token失败: %v", user.Name, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}

	resp.Data = types.LoginData{
		Name:           user.Name,
		Avatar:         user.Avatar,
		Mobile:         user.Mobile,
		Email:          user.Email,
		DepartmentId:   user.DepartmentId,
		DepartmentName: user.DepartmentName,
		CompanyName:    svc.ResolveCompanyName(l.ctx, l.svcCtx),
		Token:          token,
		Exp:            now.Unix() + l.svcCtx.Config.Auth.AccessExpire,
	}
	resp.Code = http.StatusOK
	resp.Msg = "成功"

	return resp, nil
}
