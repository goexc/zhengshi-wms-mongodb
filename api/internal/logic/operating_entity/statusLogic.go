package operating_entity

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
	"context"
	"net/http"
	"strings"
	"time"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
)

type StatusLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

// 修改经营主体状态
func NewStatusLogic(ctx context.Context, svcCtx *svc.ServiceContext) *StatusLogic {
	return &StatusLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *StatusLogic) Status(req *types.OperatingEntityStatusRequest) (*types.BaseResponse, error) {
	return runOperatingEntityMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewStatusLogic(ctx, l.svcCtx).status(req)
	})
}

func (l *StatusLogic) status(req *types.OperatingEntityStatusRequest) (*types.BaseResponse, error) {
	resp := &types.BaseResponse{Code: http.StatusBadRequest}

	oid, err := primitive.ObjectIDFromHex(strings.TrimSpace(req.Id))
	if err != nil {
		resp.Msg = "经营主体 ID 格式错误"
		return resp, nil
	}
	targetStatus, ok := code.NormalizeOperatingEntityStatus(req.Status)
	if !ok {
		resp.Msg = "状态参数无效"
		return resp, nil
	}

	var existing model.OperatingEntity
	err = l.svcCtx.OperatingEntityModel.FindOne(l.ctx, bson.M{
		"_id":        oid,
		"is_deleted": false,
	}).Decode(&existing)
	if err == mongo.ErrNoDocuments {
		resp.Code = http.StatusNotFound
		resp.Msg = "经营主体不存在或已删除"
		return resp, nil
	}
	if err != nil {
		l.Errorf("find operating entity[%s] failed: %v", req.Id, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "查询经营主体失败"
		return resp, nil
	}

	if targetStatus == code.OperatingEntityStatusDisabled && existing.IsDefault {
		resp.Msg = "默认经营主体不可停用，请先将其他启用中的经营主体设为默认"
		return resp, nil
	}

	uid, uname := currentOperator(l.ctx)
	now := time.Now().Unix()
	if _, err = l.svcCtx.OperatingEntityModel.UpdateOne(
		l.ctx,
		bson.M{"_id": oid, "is_deleted": false},
		bson.M{"$set": bson.M{
			"status":      targetStatus,
			"editor":      uid,
			"editor_name": uname,
			"updated_at":  now,
		}},
	); err != nil {
		l.Errorf("update operating entity status[%s] failed: %v", req.Id, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "更新经营主体状态失败"
		return resp, nil
	}

	resp.Code = http.StatusOK
	if targetStatus == code.OperatingEntityStatusActive {
		resp.Msg = "已启用经营主体"
	} else {
		resp.Msg = "已停用经营主体"
	}
	return resp, nil
}
