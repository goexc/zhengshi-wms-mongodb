package plan

import (
	"context"
	"errors"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"net/http"
	"strings"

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

func (l *StatusLogic) Status(req *types.PlanStatusRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	//1.查询并修改计划的状态
	planId, idErr := primitive.ObjectIDFromHex(strings.TrimSpace(req.Id))
	if idErr != nil {
		resp.Code = http.StatusBadRequest
		resp.Msg = "计划不存在"
		return resp, nil
	}
	var current struct {
		Status string `bson:"status"`
	}
	findErr := l.svcCtx.PlanModel.FindOne(l.ctx, bson.M{"_id": planId}).Decode(&current)
	switch {
	case findErr == nil:
		if current.Status == "已完成" {
			resp.Code = http.StatusBadRequest
			resp.Msg = "已完成的计划不能再修改状态"
			return resp, nil
		}
	case errors.Is(findErr, mongo.ErrNoDocuments):
		l.Errorf("[Error]计划[%s]不存在", req.Id)
		resp.Code = http.StatusBadRequest
		resp.Msg = "计划不存在"
		return resp, nil
	default:
		l.Errorf("[Error]查询计划[%s]状态:%s", req.Id, findErr.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}

	var update = bson.M{"$set": bson.M{
		"status": req.Status,
	}}

	res, updateErr := l.svcCtx.PlanModel.UpdateOne(l.ctx, bson.M{"_id": planId, "status": bson.M{"$ne": "已完成"}}, &update)
	if updateErr != nil {
		l.Errorf("[Error]修改计划[%s]状态:%s", req.Id, updateErr.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}
	if res.MatchedCount != 1 {
		resp.Code = http.StatusConflict
		resp.Msg = "计划状态已变化或已完成，请刷新后重试"
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
