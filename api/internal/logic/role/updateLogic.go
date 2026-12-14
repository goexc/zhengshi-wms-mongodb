package role

import (
	"context"
	"fmt"
	"net/http"
	"strings"
	"time"

	"api/internal/svc"
	"api/internal/types"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
)

type UpdateLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewUpdateLogic(ctx context.Context, svcCtx *svc.ServiceContext) *UpdateLogic {
	return &UpdateLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *UpdateLogic) Update(req *types.RoleRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	trimmedID := strings.TrimSpace(req.Id)
	id, err := primitive.ObjectIDFromHex(trimmedID)
	if err != nil {
		l.Errorf("[Error]角色[%s]id转换：%s", req.Id, err.Error())
		resp.Code = http.StatusBadRequest
		resp.Msg = "参数错误"
		return resp, nil
	}

	superRoleID := strings.TrimSpace(l.svcCtx.Config.Ids.Role)
	if superRoleID != "" && trimmedID == superRoleID {
		if req.Status != "启用" {
			resp.Code = http.StatusBadRequest
			resp.Msg = "禁止禁用或删除系统超级管理员角色"
			return resp, nil
		}
		if uid, ok := l.ctx.Value("uid").(string); ok && strings.TrimSpace(uid) != "" && l.svcCtx.Enforcer != nil {
			_, isSuper, authErr := l.svcCtx.EnabledRoleIDs(l.ctx, uid)
			if authErr != nil {
				l.Errorf("校验操作者超管身份失败: %v", authErr)
				resp.Code = http.StatusInternalServerError
				resp.Msg = "服务器内部错误"
				return resp, nil
			}
			if !isSuper {
				resp.Code = http.StatusForbidden
				resp.Msg = "无权修改系统超级管理员角色"
				return resp, nil
			}
		}
	}

	var filter = bson.M{"_id": id, "status": bson.M{"$ne": "删除"}}
	// 仅更新可编辑字段，避免覆盖清零 sort_id 与 created_at
	var update = bson.M{
		"$set": bson.M{
			"name":       strings.TrimSpace(req.Name),
			"parent_id":  strings.TrimSpace(req.ParentId),
			"status":     req.Status,
			"remark":     req.Remark,
			"updated_at": time.Now().Unix(),
		},
	}
	singleRes := l.svcCtx.RoleModel.FindOneAndUpdate(l.ctx, filter, update)
	switch singleRes.Err() {
	case nil:
	case mongo.ErrNoDocuments:
		resp.Msg = "角色不存在"
		resp.Code = http.StatusBadRequest
		return resp, nil
	default:
		l.Errorf("修改角色[%s]: %v", req.Id, singleRes.Err())
		resp.Msg = "服务器内部错误"
		resp.Code = http.StatusInternalServerError
		return resp, nil
	}

	if req.Status == "删除" {
		rmFilter := bson.M{"role_id": bson.M{"$in": bson.A{id, trimmedID}}}
		if _, err = l.svcCtx.RoleMenuModel.DeleteMany(l.ctx, rmFilter); err != nil {
			l.Errorf("软删角色[%s]菜单绑定失败: %v", trimmedID, err)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
		if l.svcCtx.Enforcer != nil {
			if _, err = l.svcCtx.Enforcer.DeleteRole(fmt.Sprintf("role_%s", trimmedID)); err != nil {
				l.Errorf("软删角色[%s]Casbin策略失败: %v", trimmedID, err)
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
