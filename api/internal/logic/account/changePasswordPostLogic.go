// Code scaffolded by goctl. Safe to edit.
// goctl 1.10.2

package account

import (
	"context"

	"api/internal/svc"
	"api/internal/types"

	"github.com/zeromicro/go-zero/core/logx"
)

type ChangePasswordPostLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

// 修改个人密码（兼容 uni-app x 等不支持 PATCH 的客户端）
func NewChangePasswordPostLogic(ctx context.Context, svcCtx *svc.ServiceContext) *ChangePasswordPostLogic {
	return &ChangePasswordPostLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *ChangePasswordPostLogic) ChangePasswordPost(req *types.ProfilePasswordRequest) (resp *types.BaseResponse, err error) {
	return NewChangePasswordLogic(l.ctx, l.svcCtx).ChangePassword(req)
}
