package outbound

import (
	customerfinance "api/internal/logic/customer/finance"
	materialdelivery "api/internal/logic/material/delivery"
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	financeCode "api/pkg/code"
	"context"
	"fmt"
	"net/http"
	"strings"
	"time"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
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

// FinanceReject 财务退回重签：将尚未入应收的待核验已签收单据退回「已出库」，并清理仅由本单触发的首次交付投影。
func (l *FinanceRejectLogic) FinanceReject(req *types.OutboundFinanceRejectRequest) (*types.BaseResponse, error) {
	return runOutboundMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewFinanceRejectLogic(ctx, l.svcCtx).financeReject(req)
	})
}

func (l *FinanceRejectLogic) financeReject(req *types.OutboundFinanceRejectRequest) (*types.BaseResponse, error) {
	now := time.Now().Unix()
	uid, uname := ctxActor(l.ctx)
	if uid == "" {
		return &types.BaseResponse{Code: http.StatusUnauthorized, Msg: "请登录"}, nil
	}

	orderCode := strings.TrimSpace(req.Code)
	reason := strings.TrimSpace(req.Reason)
	if orderCode == "" {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "出库单号不能为空"}, nil
	}
	if reason == "" {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "请填写退回原因"}, nil
	}

	var order model.OutboundOrder
	if err := l.svcCtx.OutboundOrderModel.FindOne(l.ctx, bson.M{"code": orderCode}).Decode(&order); err != nil {
		if err == mongo.ErrNoDocuments {
			return &types.BaseResponse{Code: http.StatusNotFound, Msg: "出库单不存在"}, nil
		}
		return nil, fmt.Errorf("查询出库单[%s]: %w", orderCode, err)
	}
	if order.Status != financeCode.OutboundStatusSigned {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "仅已签收单据可退回重签"}, nil
	}
	if req.RevisionNo > 0 && req.RevisionNo != order.RevisionNo {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "出库单已被他人修改，请刷新后重试"}, nil
	}
	if financeCode.EffectiveOutboundFinanceStatus(order.FinanceStatus) != financeCode.OutboundFinanceStatusPendingReview {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "该出库单已完成财务核验，不可退回重签；如需调整请使用原单修正"}, nil
	}

	// 严格防止已生成应收流水的单据被退回
	postedAmount, _, _, err := NewReviseLogic(l.ctx, l.svcCtx).orderPostedAmount(l.ctx, order)
	if err != nil {
		if msg, isBusiness := customerfinance.IsBusinessError(err); isBusiness {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: msg}, nil
		}
		return nil, fmt.Errorf("校验出库单应收状态: %w", err)
	}
	if !postedAmount.IsZero() {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "该出库单已产生应收流水，禁止退回重签"}, nil
	}

	// 校验是否已被有效报价引用
	referenced, err := materialdelivery.HasOutboundQuoteReference(l.ctx, l.svcCtx, order.Code)
	if err != nil {
		return nil, fmt.Errorf("校验出库单报价引用: %w", err)
	}
	if referenced {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "该出库单已关联客户新增物料报价，无法退回重签"}, nil
	}

	cur, err := l.svcCtx.OutboundMaterialModel.Find(l.ctx, bson.M{"order_code": order.Code})
	if err != nil {
		return nil, fmt.Errorf("查询出库明细: %w", err)
	}
	defer cur.Close(l.ctx)
	var materials []model.OutboundOrderMaterial
	if err = cur.All(l.ctx, &materials); err != nil {
		return nil, fmt.Errorf("解析出库明细: %w", err)
	}

	nextRev := order.RevisionNo + 1
	updateRes, err := l.svcCtx.OutboundOrderModel.UpdateOne(l.ctx, outboundStateFilter(order), bson.M{
		"$set": bson.M{
			"status":         financeCode.OutboundStatusDispatched,
			"finance_status": financeCode.OutboundFinanceStatusPendingReview,
			"receipt_time":   int64(0),
			"reject_reason":  reason,
			"revision_no":    nextRev,
			"updated_at":     now,
		},
	})
	if err != nil {
		return nil, fmt.Errorf("退回出库单状态: %w", err)
	}
	if updateRes.MatchedCount != 1 {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "出库单已被他人修改，请刷新后重试"}, nil
	}

	// 单据已退回已出库，定向重建首次交付投影以撤回本单触发的新交付记录
	if err = materialdelivery.RebuildAfterOutboundRemoval(l.ctx, l.svcCtx, order, materials); err != nil {
		return nil, fmt.Errorf("重建退回后首次交付记录: %w", err)
	}

	if err = customerfinance.WriteRevisionLog(l.ctx, l.svcCtx, model.OrderRevisionLog{
		DocType:      financeCode.RevisionDocOutbound,
		DocId:        order.Id.Hex(),
		DocCode:      order.Code,
		Action:       financeCode.RevisionActionFinanceReject,
		RevisionNo:   nextRev,
		Reason:       reason,
		Before:       bson.M{"status": order.Status, "receipt_time": order.ReceiptTime},
		After:        bson.M{"status": financeCode.OutboundStatusDispatched, "reject_reason": reason},
		Operator:     uid,
		OperatorName: uname,
		CreatedAt:    now,
	}); err != nil {
		return nil, fmt.Errorf("写入退回重签日志: %w", err)
	}

	return &types.BaseResponse{Code: http.StatusOK, Msg: "已退回待签收，请通知发货人员重新签收"}, nil
}
