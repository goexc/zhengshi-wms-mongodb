package receipt

import (
	customerfinance "api/internal/logic/customer/finance"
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

type FinanceRejectLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewFinanceRejectLogic(ctx context.Context, svcCtx *svc.ServiceContext) *FinanceRejectLogic {
	return &FinanceRejectLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

// FinanceReject 财务退回待修改：保持待核价状态并写入退回原因，提醒仓管核对附件/数量后重新修改提交。
func (l *FinanceRejectLogic) FinanceReject(req *types.InboundFinanceRejectRequest) (*types.BaseResponse, error) {
	return runInboundMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewFinanceRejectLogic(ctx, l.svcCtx).financeReject(req)
	})
}

func (l *FinanceRejectLogic) financeReject(req *types.InboundFinanceRejectRequest) (*types.BaseResponse, error) {
	now := time.Now().Unix()
	uid, uname := ctxActor(l.ctx)
	if uid == "" {
		return &types.BaseResponse{Code: http.StatusUnauthorized, Msg: "请登录"}, nil
	}
	receiptID, err := primitive.ObjectIDFromHex(strings.TrimSpace(req.Id))
	if err != nil || receiptID.IsZero() {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "入库单ID格式错误"}, nil
	}
	reason := strings.TrimSpace(req.Reason)
	if reason == "" {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "请填写退回原因"}, nil
	}

	var receipt model.InboundReceipt
	if err = l.svcCtx.InboundReceiptModel.FindOne(l.ctx, bson.M{"_id": receiptID}).Decode(&receipt); err != nil {
		if err == mongo.ErrNoDocuments {
			return &types.BaseResponse{Code: http.StatusNotFound, Msg: "入库单不存在"}, nil
		}
		return nil, err
	}
	if code.EffectiveInboundFinanceStatus(receipt.FinanceStatus) != code.InboundFinanceStatusPendingReview {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "该入库单已完成财务核验，不可退回；如需调整请使用原单修正"}, nil
	}
	if req.RevisionNo > 0 && req.RevisionNo != receipt.RevisionNo {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "入库单已被他人修改，请刷新后重试"}, nil
	}

	nextRev := receipt.RevisionNo + 1
	res, err := l.svcCtx.InboundReceiptModel.UpdateOne(l.ctx, inboundStateFilter(receipt.Id, receipt.Status, receipt.RevisionNo), bson.M{
		"$set": bson.M{
			"reject_reason": reason,
			"revision_no":   nextRev,
			"updated_at":    now,
		},
	})
	if err != nil {
		return nil, err
	}
	if res.MatchedCount != 1 {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "入库单状态已变化，请刷新后重试"}, nil
	}

	if err = customerfinance.WriteRevisionLog(l.ctx, l.svcCtx, model.OrderRevisionLog{
		DocType:      code.RevisionDocInbound,
		DocId:        receipt.Id.Hex(),
		DocCode:      receipt.Code,
		Action:       code.RevisionActionFinanceReject,
		RevisionNo:   nextRev,
		Reason:       reason,
		Before:       bson.M{"reject_reason": receipt.RejectReason},
		After:        bson.M{"reject_reason": reason},
		Operator:     uid,
		OperatorName: uname,
		CreatedAt:    now,
	}); err != nil {
		return nil, err
	}

	return &types.BaseResponse{Code: http.StatusOK, Msg: "已退回待修改，请通知仓管核改"}, nil
}
