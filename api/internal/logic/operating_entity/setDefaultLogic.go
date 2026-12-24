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

type SetDefaultLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

// 设为默认经营主体
func NewSetDefaultLogic(ctx context.Context, svcCtx *svc.ServiceContext) *SetDefaultLogic {
	return &SetDefaultLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *SetDefaultLogic) SetDefault(req *types.OperatingEntityDefaultRequest) (*types.BaseResponse, error) {
	return runOperatingEntityMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewSetDefaultLogic(ctx, l.svcCtx).setDefault(req)
	})
}

func (l *SetDefaultLogic) setDefault(req *types.OperatingEntityDefaultRequest) (*types.BaseResponse, error) {
	resp := &types.BaseResponse{Code: http.StatusBadRequest}

	oid, err := primitive.ObjectIDFromHex(strings.TrimSpace(req.Id))
	if err != nil {
		resp.Msg = "经营主体 ID 格式错误"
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

	if existing.Status != code.OperatingEntityStatusActive {
		resp.Msg = "已停用的经营主体不能设为默认主体，请先启用"
		return resp, nil
	}

	uid, uname := currentOperator(l.ctx)
	now := time.Now().Unix()

	if _, err = l.svcCtx.OperatingEntityModel.UpdateMany(
		l.ctx,
		bson.M{"is_deleted": false, "is_default": true, "_id": bson.M{"$ne": oid}},
		bson.M{"$set": bson.M{"is_default": false, "updated_at": now}},
	); err != nil {
		l.Errorf("unset previous default operating entity failed: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "切换默认经营主体失败"
		return resp, nil
	}

	if _, err = l.svcCtx.OperatingEntityModel.UpdateOne(
		l.ctx,
		bson.M{"_id": oid, "is_deleted": false},
		bson.M{"$set": bson.M{
			"is_default":  true,
			"editor":      uid,
			"editor_name": uname,
			"updated_at":  now,
		}},
	); err != nil {
		l.Errorf("set default operating entity[%s] failed: %v", req.Id, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "设置默认经营主体失败"
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "已设为默认经营主体"
	return resp, nil
}
