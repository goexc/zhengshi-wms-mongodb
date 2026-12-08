package role

import (
	"context"
	"fmt"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"net/http"
	"strings"
	"time"

	"api/internal/svc"
	"api/internal/types"

	"github.com/zeromicro/go-zero/core/logx"
)

type StatusLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewStatusLogic(ctx context.Context, svcCtx *svc.ServiceContext) *StatusLogic {
	return &StatusLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *StatusLogic) Status(req *types.RoleStatusRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	if len(req.Id) == 0 {
		resp.Code = http.StatusBadRequest
		resp.Msg = "请选择角色"
		return resp, nil
	}

	// 1.角色是否存在
	var ids = make([]primitive.ObjectID, 0, len(req.Id))
	var hexIDs = make([]string, 0, len(req.Id))
	for _, rawID := range req.Id {
		trimmed := strings.TrimSpace(rawID)
		if req.Status != "启用" && trimmed == strings.TrimSpace(l.svcCtx.Config.Ids.Role) {
			resp.Code = http.StatusBadRequest
			resp.Msg = "禁止禁用或删除系统超级管理员角色"
			return resp, nil
		}
		roleId, e := primitive.ObjectIDFromHex(trimmed)
		if e != nil {
			l.Errorf("角色[%s]id转换: %v", rawID, e)
			resp.Code = http.StatusBadRequest
			resp.Msg = "参数错误"
			return resp, nil
		}
		ids = append(ids, roleId)
		hexIDs = append(hexIDs, trimmed)
	}

	var filter = bson.M{"_id": bson.M{"$in": ids}, "status": bson.M{"$ne": "删除"}}
	count, err := l.svcCtx.RoleModel.CountDocuments(l.ctx, filter)
	if err != nil {
		fmt.Printf("[Error]查询角色[%s]是否存在:%s\n", strings.Join(req.Id, ","), err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	fmt.Println("角色数量：", count, len(req.Id))
	if count < int64(len(req.Id)) {
		resp.Code = http.StatusBadRequest
		resp.Msg = "部分角色不存在"
		return resp, nil
	}

	//2.修改角色状态
	var update = bson.M{"$set": bson.M{
		"status":     req.Status,
		"updated_at": time.Now().Unix(),
	}}
	_, err = l.svcCtx.RoleModel.UpdateMany(l.ctx, filter, &update)
	if err != nil {
		l.Errorf("更新角色[%s]状态: %v", strings.Join(hexIDs, ","), err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	if req.Status == "删除" {
		rmFilter := bson.M{"role_id": bson.M{"$in": append(toBsonArray(ids), toStringBsonArray(hexIDs)...)}}
		if _, err = l.svcCtx.RoleMenuModel.DeleteMany(l.ctx, rmFilter); err != nil {
			l.Errorf("软删角色[%s]菜单绑定失败: %v", strings.Join(hexIDs, ","), err)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
		if l.svcCtx.Enforcer != nil {
			for _, hexID := range hexIDs {
				if _, err = l.svcCtx.Enforcer.DeleteRole(fmt.Sprintf("role_%s", hexID)); err != nil {
					l.Errorf("软删角色[%s]Casbin策略失败: %v", hexID, err)
					resp.Code = http.StatusInternalServerError
					resp.Msg = "服务内部错误"
					return resp, nil
				}
			}
		}
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
