package receipt

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"context"
	"fmt"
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

// 可删除的入库单状态
var canDeleteStatus = map[string]string{"待审核": "", "审核不通过": ""}

func (l *RemoveLogic) Remove(req *types.InboundReceiptIdRequest) (resp *types.BaseResponse, err error) {
	return runInboundMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewRemoveLogic(ctx, l.svcCtx).remove(req)
	})
}

func (l *RemoveLogic) remove(req *types.InboundReceiptIdRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	// 待审核、审核不通过的入库单可以删除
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
		if _, ok := canDeleteStatus[receipt.Status]; !ok {
			resp.Code = http.StatusBadRequest
			resp.Msg = fmt.Sprintf("无法删除[%s]状态的入库单", receipt.Status)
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

	// 二次防护：若已存在批次收货记录则禁止删除
	receiveCount, err := l.svcCtx.InboundReceiptReceiveModel.CountDocuments(l.ctx, bson.M{"inbound_receipt_id": id.Hex()})
	if err != nil {
		l.Errorf("查询入库单[%s]收货记录: %v", req.Id, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	if receiveCount > 0 {
		resp.Code = http.StatusBadRequest
		resp.Msg = "入库单已存在批次入库记录，不能删除"
		return resp, nil
	}

	deleteRes, err := l.svcCtx.InboundReceiptModel.DeleteOne(l.ctx, inboundStateFilter(id, receipt.Status, receipt.RevisionNo))
	if err != nil {
		l.Errorf("删除入库单[%s]: %v", req.Id, err)
		resp.Msg = "服务器内部错误"
		resp.Code = http.StatusInternalServerError
		return resp, nil
	}
	if deleteRes.DeletedCount != 1 {
		resp.Code = http.StatusConflict
		resp.Msg = "入库单状态已变化，请刷新后重试"
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
