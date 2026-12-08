package menu

import (
	"context"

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

func (l *RemoveLogic) Remove(req *types.MenuRemoveRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	// 1.参数解析
	id, err := primitive.ObjectIDFromHex(strings.TrimSpace(req.Id))
	if err != nil {
		l.Errorf("[Error]解析菜单id：%s", err.Error())
		resp.Msg = "参数错误"
		resp.Code = http.StatusInternalServerError
		return resp, nil
	}

	//2.菜单是否有子菜单
	filter := bson.D{
		{"parent_id", req.Id},
	}
	count, err := l.svcCtx.MenuModel.CountDocuments(l.ctx, filter)
	if err != nil {
		l.Errorf("[Error]统计子菜单:%s", err.Error())
		resp.Msg = "服务器内部错误"
		resp.Code = http.StatusInternalServerError
		return resp, nil
	}

	if count > 0 {
		resp.Msg = "请先删除子菜单"
		resp.Code = http.StatusBadRequest
		return resp, nil
	}

	// 3.删除菜单
	filter = bson.D{
		{"_id", id},
	}
	singleRes := l.svcCtx.MenuModel.FindOneAndDelete(l.ctx, filter)
	switch singleRes.Err() {
	case nil:
	case mongo.ErrNoDocuments:
		resp.Msg = "菜单不存在"
		resp.Code = http.StatusBadRequest
		return resp, nil
	default:
		l.Errorf("[Error]查询菜单：%s", singleRes.Err().Error())
		resp.Msg = "服务器内部错误"
		resp.Code = http.StatusInternalServerError
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
