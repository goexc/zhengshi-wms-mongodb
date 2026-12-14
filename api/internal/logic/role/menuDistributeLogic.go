package role

import (
	"api/model"
	"context"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"net/http"
	"strings"
	"time"

	"api/internal/svc"
	"api/internal/types"

	"github.com/zeromicro/go-zero/core/logx"
)

type MenuDistributeLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewMenuDistributeLogic(ctx context.Context, svcCtx *svc.ServiceContext) *MenuDistributeLogic {
	return &MenuDistributeLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *MenuDistributeLogic) MenuDistribute(req *types.RoleMenusRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	//1.角色是否存在
	trimmedRoleID := strings.TrimSpace(req.Id)
	role_id, idErr := primitive.ObjectIDFromHex(trimmedRoleID)
	if idErr != nil {
		resp.Code = http.StatusBadRequest
		resp.Msg = "角色不存在"
		return resp, nil
	}

	operatorUID, _ := l.ctx.Value("uid").(string)
	operatorUID = strings.TrimSpace(operatorUID)
	var operatorRoles []string
	isSuper := false
	if operatorUID != "" && l.svcCtx.Enforcer != nil {
		var authErr error
		operatorRoles, isSuper, authErr = l.svcCtx.EnabledRoleIDs(l.ctx, operatorUID)
		if authErr != nil {
			l.Errorf("[Error]校验操作者权限失败: %v", authErr)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
		if superRoleID := strings.TrimSpace(l.svcCtx.Config.Ids.Role); superRoleID != "" && trimmedRoleID == superRoleID && !isSuper {
			resp.Code = http.StatusForbidden
			resp.Msg = "无权修改系统超级管理员角色菜单"
			return resp, nil
		}
	}

	var filter bson.M
	filter = bson.M{"_id": role_id, "status": bson.M{"$ne": "删除"}}
	count, err := l.svcCtx.RoleModel.CountDocuments(l.ctx, filter)
	if err != nil {
		l.Errorf("[Error]查询角色[%s]是否存在:%s", trimmedRoleID, err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	if count == 0 {
		resp.Code = http.StatusBadRequest
		resp.Msg = "角色不存在"
		return resp, nil
	}

	//2.菜单是否存在（去重并处理空列表）
	menusId := make(bson.A, 0, len(req.MenusId))
	seenMenuIDs := make(map[primitive.ObjectID]struct{}, len(req.MenusId))
	for _, menuId := range req.MenusId {
		mId, mErr := primitive.ObjectIDFromHex(strings.TrimSpace(menuId))
		if mErr != nil {
			resp.Code = http.StatusBadRequest
			resp.Msg = "菜单ID格式错误"
			return resp, nil
		}
		if _, exists := seenMenuIDs[mId]; exists {
			continue
		}
		seenMenuIDs[mId] = struct{}{}
		menusId = append(menusId, mId)
	}
	l.Info("待查询菜单：", menusId)
	if len(menusId) > 0 {
		filter = bson.M{"_id": bson.M{"$in": menusId}}
		count, err = l.svcCtx.MenuModel.CountDocuments(l.ctx, filter)
		if err != nil {
			l.Errorf("[Error]查询待绑定菜单id是否存在:%s", err.Error())
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
		if count != int64(len(menusId)) {
			l.Errorf("[Error]待绑定菜单数：%d，可查询菜单数：%d", len(menusId), count)
			resp.Code = http.StatusBadRequest
			resp.Msg = "部分菜单不存在"
			return resp, nil
		}

		// 2.1 非超管不可分配超出自身已拥有菜单范围的菜单
		if operatorUID != "" && !isSuper && l.svcCtx.Enforcer != nil {
			roleFilters := make(bson.A, 0, len(operatorRoles)*2)
			for _, rid := range operatorRoles {
				roleFilters = append(roleFilters, rid)
				if oid, parseErr := primitive.ObjectIDFromHex(rid); parseErr == nil {
					roleFilters = append(roleFilters, oid)
				}
			}
			ownedMenus := make(map[primitive.ObjectID]struct{})
			if len(roleFilters) > 0 {
				rmCur, rmErr := l.svcCtx.RoleMenuModel.Find(l.ctx, bson.M{"role_id": bson.M{"$in": roleFilters}})
				if rmErr != nil {
					l.Errorf("[Error]查询操作者已拥有菜单失败: %v", rmErr)
					resp.Code = http.StatusInternalServerError
					resp.Msg = "服务器内部错误"
					return resp, nil
				}
				var owned []model.RoleMenu
				decodeErr := rmCur.All(l.ctx, &owned)
				_ = rmCur.Close(l.ctx)
				if decodeErr != nil {
					l.Errorf("[Error]解析操作者已拥有菜单失败: %v", decodeErr)
					resp.Code = http.StatusInternalServerError
					resp.Msg = "服务器内部错误"
					return resp, nil
				}
				for _, item := range owned {
					ownedMenus[item.MenuId] = struct{}{}
				}
			}
			for mId := range seenMenuIDs {
				if _, ok := ownedMenus[mId]; !ok {
					resp.Code = http.StatusForbidden
					resp.Msg = "无权分配超出自身权限范围的菜单"
					return resp, nil
				}
			}
		}
	}

	//3.删除角色对应的菜单
	filter = bson.M{"role_id": role_id}
	_, err = l.svcCtx.RoleMenuModel.DeleteMany(l.ctx, filter)
	if err != nil {
		l.Errorf("[Error]删除角色[%s]对应的菜单:%s", trimmedRoleID, err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	//4.角色绑定菜单
	if len(menusId) > 0 {
		var now = time.Now()
		var docs = make([]interface{}, 0, len(menusId))
		for _, menuId := range menusId {
			docs = append(docs, model.RoleMenu{
				RoleId:    role_id,
				MenuId:    menuId.(primitive.ObjectID),
				CreatedAt: now.Unix(),
			})
		}

		_, err = l.svcCtx.RoleMenuModel.InsertMany(l.ctx, docs)
		if err != nil {
			l.Errorf("[Error]角色[%s]绑定菜单列表:%s", trimmedRoleID, err.Error())
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
