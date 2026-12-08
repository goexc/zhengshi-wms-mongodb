package api

import (
	"api/model"
	"context"
	"fmt"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"net/http"
	"strings"
	"time"

	"api/internal/svc"
	"api/internal/types"

	"github.com/zeromicro/go-zero/core/logx"
)

type AddLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewAddLogic(ctx context.Context, svcCtx *svc.ServiceContext) *AddLogic {
	return &AddLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *AddLogic) Add(req *types.ApiRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	//1.api是否重复
	var name = strings.TrimSpace(req.Name)
	var uri = strings.TrimSpace(req.Uri)
	var method = strings.TrimSpace(req.Method)
	if len(name) == 0 {
		resp.Code = http.StatusBadRequest
		resp.Msg = "请填写 api 名称"
		return resp, nil
	}

	var filter = bson.M{
		"type":   req.Type,
		"name":   name,
		"uri":    uri,
		"method": method,
	}

	singleRes := l.svcCtx.ApiModel.FindOne(l.ctx, filter)
	switch singleRes.Err() {
	case nil:
		var api model.Api
		if err = singleRes.Decode(&api); err != nil {
			l.Errorf("[Error]解析重复api:%s", err.Error())
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}

		switch true {
		case api.Name == name:
			resp.Msg = "api名称已占用"
		default:
			resp.Msg = fmt.Sprintf("api[%s][%s]已占用", method, uri)
		}

		resp.Code = http.StatusBadRequest
		return resp, nil
	case mongo.ErrNoDocuments: //api未占用
	default:
		l.Errorf("[Error]查询Api：%s", singleRes.Err().Error())
		resp.Msg = "服务器内部错误"
		resp.Code = http.StatusInternalServerError
		return resp, nil
	}

	//2.上级id是否存在
	if strings.TrimSpace(req.ParentId) != "" {
		parentId, idErr := primitive.ObjectIDFromHex(strings.TrimSpace(req.ParentId))
		if idErr != nil {
			resp.Msg = "上级api参数错误"
			resp.Code = http.StatusBadRequest
			return resp, nil
		}
		filter = bson.M{"_id": parentId}
		singleRes = l.svcCtx.ApiModel.FindOne(l.ctx, filter)

		switch singleRes.Err() {
		case nil: //上级api存在
			var parent model.Api
			if err = singleRes.Decode(&parent); err != nil {
				l.Errorf("[Error]解析上级api[%s]:%s", req.ParentId, err.Error())
				resp.Code = http.StatusInternalServerError
				resp.Msg = "服务器内部错误"
				return resp, nil
			}
			//上级api必须是菜单类型，不能是api类型
			if parent.Type != 1 {
				resp.Msg = "上级api必须是菜单类型"
				resp.Code = http.StatusBadRequest
				return resp, nil
			}

		case mongo.ErrNoDocuments: //上级api不存在
			resp.Msg = "上级api不存在"
			resp.Code = http.StatusBadRequest
			return resp, nil
		default:
			l.Errorf("[Error]查询api上级id[%s]:%s", req.ParentId, singleRes.Err().Error())
			resp.Msg = "服务器内部错误"
			resp.Code = http.StatusInternalServerError
			return resp, nil

		}
	}

	//3.api入库
	var insert = model.Api{
		Type:      req.Type,
		SortId:    req.SortId,
		ParentId:  req.ParentId,
		Uri:       req.Uri,
		Method:    req.Method,
		Name:      req.Name,
		Remark:    req.Remark,
		CreatedAt: time.Now().Unix(),
		UpdatedAt: time.Now().Unix(),
	}
	_, err = l.svcCtx.ApiModel.InsertOne(l.ctx, &insert)
	if err != nil {
		l.Errorf("[Error]Api入库：%s", err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
