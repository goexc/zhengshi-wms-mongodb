package plan

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/timex"
	"context"
	"net/http"
	"strings"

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

func (l *UpdateLogic) Update(req *types.PlanUpdateRequest) (resp *types.BaseResponse, err error) {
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
			resp.Msg = "已完成的计划不允许修改"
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

	deadlineUnix, dateErr := timex.ParseDateStart(req.Deadline)
	if dateErr != nil {
		resp.Code = http.StatusBadRequest
		resp.Msg = "截止" + dateErr.Error()
		return resp, nil
	}

	update := bson.M{"$set": bson.M{
		"material_quantity": req.MaterialQuantity,
		"deadline":          deadlineUnix,
	}}
	updateRes, err := l.svcCtx.PlanModel.UpdateOne(l.ctx, bson.M{"_id": planId, "status": bson.M{"$ne": "已完成"}}, &update)
	if err != nil {
		l.Errorf("修改计划[%s]: %v", req.Id, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}
	if updateRes.MatchedCount != 1 {
		resp.Code = http.StatusConflict
		resp.Msg = "计划状态已变化，请刷新后重试"
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
