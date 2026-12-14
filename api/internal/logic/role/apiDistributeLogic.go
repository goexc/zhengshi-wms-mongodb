package role

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"context"
	"fmt"
	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"net/http"
	"strings"
)

type ApiDistributeLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewApiDistributeLogic(ctx context.Context, svcCtx *svc.ServiceContext) *ApiDistributeLogic {
	return &ApiDistributeLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *ApiDistributeLogic) ApiDistribute(req *types.RoleApisRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	//Api权限写入casbin
	//1.角色是否存在
	trimmedRoleID := strings.TrimSpace(req.Id)
	id, err := primitive.ObjectIDFromHex(trimmedRoleID)
	if err != nil {
		l.Errorf("[Error]角色[%s]id转换：%s", req.Id, err.Error())
		resp.Code = http.StatusBadRequest
		resp.Msg = "参数错误"
		return resp, nil
	}

	operatorUID, _ := l.ctx.Value("uid").(string)
	operatorUID = strings.TrimSpace(operatorUID)
	isSuper := false
	if operatorUID != "" && l.svcCtx.Enforcer != nil {
		var authErr error
		_, isSuper, authErr = l.svcCtx.EnabledRoleIDs(l.ctx, operatorUID)
		if authErr != nil {
			l.Errorf("[Error]校验操作者权限失败: %v", authErr)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
		if superRoleID := strings.TrimSpace(l.svcCtx.Config.Ids.Role); superRoleID != "" && trimmedRoleID == superRoleID && !isSuper {
			resp.Code = http.StatusForbidden
			resp.Msg = "无权修改系统超级管理员角色权限"
			return resp, nil
		}
	}

	var filter = bson.M{"_id": id, "status": bson.M{"$ne": "删除"}}
	count, err := l.svcCtx.RoleModel.CountDocuments(l.ctx, filter)
	if err != nil {
		l.Errorf("[Error]查询角色[%s]:%s", trimmedRoleID, err.Error())
		resp.Msg = "服务器内部错误"
		resp.Code = http.StatusInternalServerError
		return resp, nil
	}

	if count == 0 {
		resp.Msg = "角色不存在"
		resp.Code = http.StatusBadRequest
		return resp, nil
	}

	//2.查询分配的api是否存在（去重并处理空列表）
	apisId := make(bson.A, 0, len(req.ApisId))
	seenAPIIDs := make(map[primitive.ObjectID]struct{}, len(req.ApisId))
	for _, apiId := range req.ApisId {
		aId, e := primitive.ObjectIDFromHex(strings.TrimSpace(apiId))
		if e != nil {
			l.Errorf("解析待绑定Api id[%s]: %v", apiId, e)
			resp.Code = http.StatusBadRequest
			resp.Msg = "参数错误"
			return resp, nil
		}
		if _, exists := seenAPIIDs[aId]; exists {
			continue
		}
		seenAPIIDs[aId] = struct{}{}
		apisId = append(apisId, aId)
	}

	var apis []model.Api
	if len(apisId) > 0 {
		filter = bson.M{"_id": bson.M{"$in": apisId}}
		cur, err := l.svcCtx.ApiModel.Find(l.ctx, filter)
		if err != nil {
			l.Errorf("[Error]查询待绑定Api是否存在:%s", err.Error())
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
		defer cur.Close(l.ctx)

		if err = cur.All(l.ctx, &apis); err != nil {
			l.Errorf("[Error]解析待绑定Api是否存在:%s", err.Error())
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}

		if len(apis) != len(apisId) {
			l.Errorf("[Error]待绑定Api数：%d，可查询Api数：%d", len(apisId), len(apis))
			resp.Code = http.StatusBadRequest
			resp.Msg = "部分Api不存在"
			return resp, nil
		}
	}

	// 2.1 非超管不可授予超出自身权限集合的 API（防越权提权）
	var permissions [][]string
	for _, api := range apis {
		if api.Type == 1 || api.Uri == "" {
			continue
		}
		if operatorUID != "" && !isSuper && l.svcCtx.Enforcer != nil {
			allowed, enforceErr := l.svcCtx.EnforceEnabledRoles(l.ctx, operatorUID, api.Uri, api.Method)
			if enforceErr != nil {
				l.Errorf("[Error]校验操作者Api权限失败: %v", enforceErr)
				resp.Code = http.StatusInternalServerError
				resp.Msg = "服务内部错误"
				return resp, nil
			}
			if !allowed {
				resp.Code = http.StatusForbidden
				resp.Msg = "无权分配超出自身权限范围的接口"
				return resp, nil
			}
		}
		permissions = append(permissions, []string{fmt.Sprintf("role_%s", trimmedRoleID), api.Uri, api.Method})
	}

	//3.删除角色绑定的api
	_, err = l.svcCtx.Enforcer.DeletePermissionsForUser(fmt.Sprintf("role_%s", trimmedRoleID))
	if err != nil {
		l.Errorf("[Error]删除角色[%s]的api:%s", trimmedRoleID, err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}

	//4.角色添加权限
	l.Info("待添加权限：", permissions)
	if len(permissions) == 0 {
		resp.Code = http.StatusOK
		resp.Msg = "成功"
		return resp, nil
	}
	_, err = l.svcCtx.Enforcer.AddPolicies(permissions)
	if err != nil {
		l.Errorf("角色[%s]添加权限: %v", trimmedRoleID, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}
	// Casbin AutoSave 已自动增量持久化策略，严禁调用 SavePolicy()（redis-adapter 会先 DEL 全库再 RPUSH）

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
