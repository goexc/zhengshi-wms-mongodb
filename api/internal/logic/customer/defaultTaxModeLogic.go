package customer

import (
	"api/internal/svc"
	"api/internal/types"
	financeCode "api/pkg/code"
	"context"
	"net/http"
	"strings"
	"time"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
)

type DefaultTaxModeLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

// 设置客户默认计税方式
func NewDefaultTaxModeLogic(ctx context.Context, svcCtx *svc.ServiceContext) *DefaultTaxModeLogic {
	return &DefaultTaxModeLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *DefaultTaxModeLogic) DefaultTaxMode(req *types.PartnerDefaultTaxModeRequest) (*types.BaseResponse, error) {
	id, err := primitive.ObjectIDFromHex(strings.TrimSpace(req.Id))
	if err != nil || id.IsZero() {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "客户ID格式错误"}, nil
	}
	norm, ok := financeCode.NormalizePartnerDefaultTaxMode(req.DefaultTaxMode)
	if !ok || strings.TrimSpace(req.DefaultTaxMode) == "" {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "默认计税方式不合法"}, nil
	}
	res, err := l.svcCtx.CustomerModel.UpdateOne(
		l.ctx,
		bson.M{"_id": id, "is_deleted": bson.M{"$ne": true}, "status": bson.M{"$ne": "删除"}},
		bson.M{"$set": bson.M{"default_tax_mode": norm, "updated_at": time.Now().Unix()}},
	)
	if err != nil {
		l.Errorf("设置客户[%s]默认计税方式: %v", id.Hex(), err)
		return &types.BaseResponse{Code: http.StatusInternalServerError, Msg: "服务器内部错误"}, nil
	}
	if res.MatchedCount != 1 {
		return &types.BaseResponse{Code: http.StatusNotFound, Msg: "客户不存在"}, nil
	}
	return &types.BaseResponse{Code: http.StatusOK, Msg: "成功"}, nil
}
