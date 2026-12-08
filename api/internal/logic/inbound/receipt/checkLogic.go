package receipt

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"context"
	"net/http"
	"strings"
	"time"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
)

type CheckLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewCheckLogic(ctx context.Context, svcCtx *svc.ServiceContext) *CheckLogic {
	return &CheckLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *CheckLogic) Check(req *types.InboundReceiptCheckRequest) (resp *types.BaseResponse, err error) {
	return runInboundMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewCheckLogic(ctx, l.svcCtx).check(req)
	})
}

func (l *CheckLogic) check(req *types.InboundReceiptCheckRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	// 审核：只有待审核入库单可以审核，审核结果：审核不通过、审核通过
	id, idErr := primitive.ObjectIDFromHex(strings.TrimSpace(req.Id))
	if idErr != nil {
		resp.Code = http.StatusBadRequest
		resp.Msg = "入库单参数错误"
		return resp, nil
	}

	var receipt model.InboundReceipt
	singleRes := l.svcCtx.InboundReceiptModel.FindOne(l.ctx, bson.M{"_id": id})
	switch singleRes.Err() {
	case nil:
		if err = singleRes.Decode(&receipt); err != nil {
			l.Errorf("解析入库单[%s]: %v", req.Id, err)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
		if receipt.Status != "待审核" {
			resp.Code = http.StatusBadRequest
			resp.Msg = "入库单不能重复审核"
			return resp, nil
		}
	case mongo.ErrNoDocuments:
		resp.Code = http.StatusBadRequest
		resp.Msg = "入库单不存在"
		return resp, nil
	default:
		l.Errorf("查询入库单[%s]是否存在: %v", req.Id, singleRes.Err())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	update := bson.M{
		"$set": bson.M{
			"status":     req.Status,
			"updated_at": time.Now().Unix(),
		},
		"$inc": bson.M{"revision_no": int64(1)},
	}
	updateRes, err := l.svcCtx.InboundReceiptModel.UpdateOne(l.ctx, inboundStateFilter(id, "待审核", receipt.RevisionNo), &update)
	if err != nil {
		l.Errorf("审核入库单[%s]: %v", req.Id, err)
		resp.Msg = "服务器内部错误"
		resp.Code = http.StatusInternalServerError
		return resp, nil
	}
	if updateRes.MatchedCount != 1 {
		resp.Code = http.StatusConflict
		resp.Msg = "入库单状态已变化，请刷新后重试"
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
