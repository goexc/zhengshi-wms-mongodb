package auth

import (
	"api/internal/svc"
	"api/internal/types"
	"api/pkg/jwtx"
	"context"
	"fmt"
	"net/http"
	"time"

	"github.com/zeromicro/go-zero/core/logx"
)

type LogoutLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewLogoutLogic(ctx context.Context, svcCtx *svc.ServiceContext) *LogoutLogic {
	return &LogoutLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

// Logout 把当前 token 加入吊销列表（保存到 token 过期为止），全局中间件会拒绝已吊销的 token。
// 只吊销本次请求使用的 token，同一账号在其他设备或浏览器上的登录不受影响。
func (l *LogoutLogic) Logout() (resp *types.BaseResponse, err error) {
	uid, _ := l.ctx.Value("uid").(string)
	deviceType, _ := l.ctx.Value("device_type").(string)
	if deviceType == "" {
		deviceType = "web"
	}
	token, _ := l.ctx.Value(jwtx.ContextTokenKey).(string)
	if uid == "" || token == "" {
		return &types.BaseResponse{Code: http.StatusUnauthorized, Msg: "请登录"}, nil
	}

	exp, err := jwtx.ExpiresAt(token)
	if err != nil {
		l.Errorf("解析用户[%s]token过期时间: %v", uid, err)
		return &types.BaseResponse{Code: http.StatusInternalServerError, Msg: "服务内部错误"}, nil
	}
	if ttl := time.Until(time.Unix(exp, 0)); ttl > 0 {
		if err = l.svcCtx.Cache.SetWithExpireCtx(l.ctx, jwtx.RevokedTokenKey(token), "1", ttl+time.Minute); err != nil {
			l.Errorf("吊销用户[%s]token: %v", uid, err)
			return &types.BaseResponse{Code: http.StatusInternalServerError, Msg: "服务内部错误"}, nil
		}
	}

	// 清理登录时写入的 token 缓存（历史行为，保持兼容）
	if err = l.svcCtx.Cache.DelCtx(l.ctx, fmt.Sprintf(userTokenKey, uid, deviceType)); err != nil {
		l.Errorf("删除用户[%s]token缓存: %v", uid, err)
	}

	return &types.BaseResponse{Code: http.StatusOK, Msg: "成功"}, nil
}
