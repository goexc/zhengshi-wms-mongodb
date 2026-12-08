package transaction

import (
	"api/internal/logic/customer/finance"
	"api/internal/svc"
	"api/internal/types"
	financeCode "api/pkg/code"
	"context"

	"github.com/zeromicro/go-zero/core/logx"
)

type AddLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

// 添加供应商财务流水
func NewAddLogic(ctx context.Context, svcCtx *svc.ServiceContext) *AddLogic {
	return &AddLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *AddLogic) Add(req *types.SupplierTransactionAddRequest) (resp *types.BaseResponse, err error) {
	return finance.PostPartnerTransaction(l.ctx, l.svcCtx, finance.PartnerLedgerSpec{
		Kind:       financeCode.PartnerKindSupplier,
		Label:      "供应商",
		PartnerCol: l.svcCtx.SupplierModel,
		TxCol:      l.svcCtx.SupplierTransactionModel,
	}, finance.PartnerPostInput{
		PartnerId:       req.SupplierId,
		TransactionType: req.TransactionType,
		Direction:       req.Direction,
		IdempotencyKey:  req.IdempotencyKey,
		Amount:          req.Amount,
		Time:            req.Time,
		SourceCode:      req.SourceCode,
		Annex:           req.Annex,
		Remark:          req.Remark,
	})
}
