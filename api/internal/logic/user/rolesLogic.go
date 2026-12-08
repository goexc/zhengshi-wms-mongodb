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

type RolesLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewRolesLogic(ctx context.Context, svcCtx *svc.ServiceContext) *RolesLogic {
	return &RolesLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *RolesLogic) Roles(req *types.UserRolesRequest) (resp *types.BaseResponse, err error) {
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
	if !actorSuper && (targetSuper || containsSuperAdminRole(l.svcCtx, req.RolesId)) {
		resp.Code = http.StatusForbidden
		resp.Msg = "仅超级管理员可分配或修改超级管理员角色"
		return resp, nil
	}
	if targetUID == l.svcCtx.Config.Ids.User && !containsSuperAdminRole(l.svcCtx, req.RolesId) {
		resp.Code = http.StatusBadRequest
		resp.Msg = "禁止移除系统根账号的超级管理员角色"
		return resp, nil
	}

	//2.角色是否存在
	var rolesId bson.A
	for _, one := range req.RolesId {
		roleId, e := primitive.ObjectIDFromHex(strings.TrimSpace(one))
		if e != nil {
			fmt.Printf("[Error]解析角色id[%s]：%s\n", one, e.Error())
			resp.Msg = "角色参数错误"
			resp.Code = http.StatusBadRequest
			return resp, nil
		}
		rolesId = append(rolesId, roleId)
	}

	filter = bson.M{"_id": bson.M{"$in": rolesId}}
	count, err := l.svcCtx.RoleModel.CountDocuments(l.ctx, filter)
	if err != nil {
		fmt.Printf("[Error]查询角色列表是否存在:%s\n", err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	if count != int64(len(req.RolesId)) {
		resp.Code = http.StatusBadRequest
		resp.Msg = "部分角色不存在"
		return resp, nil
	}

	//解绑旧角色,绑定新角色
	var roles []string
	for _, roleId := range req.RolesId {
		roles = append(roles, fmt.Sprintf("role_%s", strings.TrimSpace(roleId)))
	}

	_, err = l.svcCtx.Enforcer.DeleteRolesForUser(fmt.Sprintf("user_%s", targetUID))
	if err != nil {
		l.Errorf("用户[%s]清空角色: %v", targetUID, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}

	if len(roles) > 0 {
		_, err = l.svcCtx.Enforcer.AddRolesForUser(fmt.Sprintf("user_%s", targetUID), roles)
		if err != nil {
			l.Errorf("用户[%s]分配角色: %v", targetUID, err)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务内部错误"
			return resp, nil
		}
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
