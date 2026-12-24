package operating_entity

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
	"context"
	"fmt"
	"net/http"
	"strings"
	"time"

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

// 删除经营主体
func NewRemoveLogic(ctx context.Context, svcCtx *svc.ServiceContext) *RemoveLogic {
	return &RemoveLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *RemoveLogic) Remove(req *types.OperatingEntityRemoveRequest) (*types.BaseResponse, error) {
	return runOperatingEntityMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewRemoveLogic(ctx, l.svcCtx).remove(req)
	})
}

func (l *RemoveLogic) remove(req *types.OperatingEntityRemoveRequest) (*types.BaseResponse, error) {
	resp := &types.BaseResponse{Code: http.StatusBadRequest}

	entityHex := strings.TrimSpace(req.Id)
	oid, err := primitive.ObjectIDFromHex(entityHex)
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
		l.Errorf("find operating entity[%s] failed: %v", entityHex, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "查询经营主体失败"
		return resp, nil
	}

	if existing.IsDefault {
		resp.Msg = "默认经营主体不可删除，请先将其他启用中的经营主体设为默认"
		return resp, nil
	}

	refLabel, err := checkOperatingEntityReferences(l.ctx, l.svcCtx, entityHex)
	if err != nil {
		l.Errorf("check operating entity references[%s] failed: %v", entityHex, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "检查经营主体引用关系失败"
		return resp, nil
	}
	if refLabel != "" {
		resp.Code = http.StatusConflict
		resp.Msg = fmt.Sprintf("该经营主体已被%s引用，不可删除；若不再使用请执行停用", refLabel)
		return resp, nil
	}

	uid, uname := currentOperator(l.ctx)
	now := time.Now().Unix()
	if _, err = l.svcCtx.OperatingEntityModel.UpdateOne(
		l.ctx,
		bson.M{"_id": oid, "is_deleted": false},
		bson.M{"$set": bson.M{
			"is_deleted":  true,
			"is_default":  false,
			"status":      code.OperatingEntityStatusDisabled,
			"editor":      uid,
			"editor_name": uname,
			"updated_at":  now,
		}},
	); err != nil {
		l.Errorf("soft delete operating entity[%s] failed: %v", entityHex, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "删除经营主体失败"
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "删除经营主体成功"
	return resp, nil
}
