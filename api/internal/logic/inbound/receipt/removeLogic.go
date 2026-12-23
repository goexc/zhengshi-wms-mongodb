package receipt

import (
	customerfinance "api/internal/logic/customer/finance"
	"api/internal/svc"
	"api/internal/types"
	"context"
	"net/http"
	"strings"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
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

// Remove 安全删除未锁定的入库单：事务内重新校验 preview_token 与三道轻锁，
// 同步删除本单产生的供应商应付（purchase_ap/ap_adjustment）或客户退货冲减（return_credit/ar_adjustment）并重建往来余额，
// 绝不影响手工付款/回款流水。
func (l *RemoveLogic) Remove(req *types.InboundReceiptRemoveRequest) (*types.BaseResponse, error) {
	return runInboundMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewRemoveLogic(ctx, l.svcCtx).remove(req)
	})
}

func (l *RemoveLogic) remove(req *types.InboundReceiptRemoveRequest) (*types.BaseResponse, error) {
	plan, status, msg, err := buildInboundRemovalPlan(l.ctx, l.svcCtx, req.Id)
	if err != nil {
		l.Errorf("构建入库单删除方案[%s]失败: %v", req.Id, err)
		return nil, err
	}
	if status != http.StatusOK {
		return &types.BaseResponse{Code: status, Msg: msg}, nil
	}
	if !plan.Preview.Allowed {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: plan.Preview.BlockReason}, nil
	}
	if token := strings.TrimSpace(req.PreviewToken); token != "" && token != plan.Preview.PreviewToken {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "入库单或往来流水已变化，请重新预览后删除"}, nil
	}

	if len(plan.SupplierTxIDs) > 0 && plan.Receipt.SupplierId != "" {
		if _, err = l.svcCtx.SupplierTransactionModel.DeleteMany(l.ctx, bson.M{"_id": bson.M{"$in": plan.SupplierTxIDs}}); err != nil {
			return nil, err
		}
		pOID, pErr := primitive.ObjectIDFromHex(plan.Receipt.SupplierId)
		if pErr != nil {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "供应商ID格式错误"}, nil
		}
		if _, _, err = customerfinance.RebuildPartnerBalanceInSession(l.ctx, customerfinance.SupplierLedgerSpec(l.svcCtx), pOID); err != nil {
			if bizMsg, ok := customerfinance.IsBusinessError(err); ok {
				return &types.BaseResponse{Code: http.StatusConflict, Msg: bizMsg}, nil
			}
			return nil, err
		}
	}

	if len(plan.CustomerTxIDs) > 0 && plan.Receipt.CustomerId != "" {
		if _, err = l.svcCtx.CustomerTransactionModel.DeleteMany(l.ctx, bson.M{"_id": bson.M{"$in": plan.CustomerTxIDs}}); err != nil {
			return nil, err
		}
		cOID, cErr := primitive.ObjectIDFromHex(plan.Receipt.CustomerId)
		if cErr != nil {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "客户ID格式错误"}, nil
		}
		if err = customerfinance.RebuildCustomerBalance(l.ctx, l.svcCtx, cOID); err != nil {
			if bizMsg, ok := customerfinance.IsBusinessError(err); ok {
				return &types.BaseResponse{Code: http.StatusConflict, Msg: bizMsg}, nil
			}
			return nil, err
		}
	}

	deleteRes, err := l.svcCtx.InboundReceiptModel.DeleteOne(
		l.ctx,
		inboundStateFilter(plan.Receipt.Id, plan.Receipt.Status, plan.Receipt.RevisionNo),
	)
	if err != nil {
		return nil, err
	}
	if deleteRes.DeletedCount != 1 {
		return &types.BaseResponse{Code: http.StatusConflict, Msg: "入库单状态已变化，请刷新后重试"}, nil
	}

	return &types.BaseResponse{Code: http.StatusOK, Msg: "删除成功"}, nil
}
