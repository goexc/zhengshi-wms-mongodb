package plan

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"context"
	"net/http"
	"strings"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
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

func (l *RemoveLogic) Remove(req *types.PlanIdRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	planId, idErr := primitive.ObjectIDFromHex(strings.TrimSpace(req.Id))
	if idErr != nil {
		resp.Code = http.StatusBadRequest
		resp.Msg = "计划参数错误"
		return resp, nil
	}

	var existing model.Plan
	findRes := l.svcCtx.PlanModel.FindOne(l.ctx, bson.M{"_id": planId})
	switch findRes.Err() {
	case nil:
		if err = findRes.Decode(&existing); err != nil {
			l.Errorf("解析计划[%s]: %v", req.Id, err)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务内部错误"
			return resp, nil
		}
		if existing.Status == "已完成" {
			resp.Code = http.StatusBadRequest
			resp.Msg = "已完成的计划不允许删除"
			return resp, nil
		}
	case mongo.ErrNoDocuments:
		resp.Code = http.StatusBadRequest
		resp.Msg = "计划不存在"
		return resp, nil
	default:
		l.Errorf("查询计划[%s]: %v", req.Id, findRes.Err())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}

	deleteRes, err := l.svcCtx.PlanModel.DeleteOne(l.ctx, bson.M{"_id": planId, "status": bson.M{"$ne": "已完成"}})
	if err != nil {
		l.Errorf("删除计划[%s]: %v", req.Id, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}
	if deleteRes.DeletedCount != 1 {
		resp.Code = http.StatusConflict
		resp.Msg = "计划状态已变化，请刷新后重试"
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
