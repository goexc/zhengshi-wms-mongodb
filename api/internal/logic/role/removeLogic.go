package role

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

func (l *RemoveLogic) Remove(req *types.RoleIdRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	//1.角色是否存在
	//2.删除角色
	trimmedID := strings.TrimSpace(req.Id)
	if trimmedID == strings.TrimSpace(l.svcCtx.Config.Ids.Role) {
		resp.Code = http.StatusBadRequest
		resp.Msg = "禁止删除系统超级管理员角色"
		return resp, nil
	}
	id, err := primitive.ObjectIDFromHex(trimmedID)
	if err != nil {
		l.Errorf("角色[%s]id转换: %v", req.Id, err)
		resp.Code = http.StatusBadRequest
		resp.Msg = "参数错误"
		return resp, nil
	}

	var filter = bson.M{"_id": id}
	singleRes := l.svcCtx.RoleModel.FindOneAndDelete(l.ctx, filter)
	switch singleRes.Err() {
	case nil:
	case mongo.ErrNoDocuments:
		resp.Msg = "角色不存在"
		resp.Code = http.StatusBadRequest
		return resp, nil
	default:
		l.Errorf("删除角色[%s]: %v", trimmedID, singleRes.Err())
		resp.Msg = "服务器内部错误"
		resp.Code = http.StatusInternalServerError
		return resp, nil
	}

	//3.删除角色绑定的菜单（role_id 为 ObjectID，同时兼容清理历史字符串残留）
	filter = bson.M{"role_id": bson.M{"$in": bson.A{id, trimmedID}}}
	_, err = l.svcCtx.RoleMenuModel.DeleteMany(l.ctx, filter)
	if err != nil {
		l.Errorf("删除角色[%s]绑定的菜单: %v", trimmedID, err)
		resp.Msg = "服务器内部错误"
		resp.Code = http.StatusInternalServerError
		return resp, nil
	}

	//4.删除角色在 Casbin 中的全部权限与用户-角色绑定关系（p 与 g 规则）
	_, err = l.svcCtx.Enforcer.DeleteRole(fmt.Sprintf("role_%s", trimmedID))
	if err != nil {
		l.Errorf("删除角色[%s]的Casbin策略: %v", trimmedID, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}

func toBsonArray(ids []primitive.ObjectID) bson.A {
	out := make(bson.A, 0, len(ids))
	for _, id := range ids {
		out = append(out, id)
	}
	return out
}

func toStringBsonArray(ids []string) bson.A {
	out := make(bson.A, 0, len(ids))
	for _, id := range ids {
		out = append(out, id)
	}
	return out
}
