package customer

import (
	"api/internal/svc"
	"api/internal/types"
	"api/pkg/timex"
	"context"
	"net/http"
	"strings"
	"time"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
)

type ReconciledDateLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewReconciledDateLogic(ctx context.Context, svcCtx *svc.ServiceContext) *ReconciledDateLogic {
	return &ReconciledDateLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *ReconciledDateLogic) ReconciledDate(req *types.PartnerReconciledDateRequest) (*types.BaseResponse, error) {
	id, err := primitive.ObjectIDFromHex(strings.TrimSpace(req.Id))
	if err != nil || id.IsZero() {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "客户ID格式错误"}, nil
	}
	reconciledUntilUnix, dateErr := timex.ParseOptionalDateStart(req.ReconciledUntilDate)
	if dateErr != nil {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "已对账截至" + dateErr.Error()}, nil
	}
	res, err := l.svcCtx.CustomerModel.UpdateOne(
		l.ctx,
		bson.M{"_id": id, "is_deleted": bson.M{"$ne": true}, "status": bson.M{"$ne": "删除"}},
		bson.M{"$set": bson.M{"reconciled_until_date": reconciledUntilUnix, "updated_at": time.Now().Unix()}},
	)
	if err != nil {
		l.Errorf("设置客户[%s]已对账截至日期: %v", id.Hex(), err)
		return &types.BaseResponse{Code: http.StatusInternalServerError, Msg: "服务器内部错误"}, nil
	}
	if res.MatchedCount != 1 {
		return &types.BaseResponse{Code: http.StatusNotFound, Msg: "客户不存在"}, nil
	}
	return &types.BaseResponse{Code: http.StatusOK, Msg: "成功"}, nil
}
