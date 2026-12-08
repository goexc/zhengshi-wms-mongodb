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

// 添加承运商财务流水
func NewAddLogic(ctx context.Context, svcCtx *svc.ServiceContext) *AddLogic {
	return &AddLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *AddLogic) Add(req *types.CarrierTransactionAddRequest) (resp *types.BaseResponse, err error) {
	return finance.PostPartnerTransaction(l.ctx, l.svcCtx, finance.PartnerLedgerSpec{
		Kind:       financeCode.PartnerKindCarrier,
		Label:      "承运商",
		PartnerCol: l.svcCtx.CarrierModel,
		TxCol:      l.svcCtx.CarrierTransactionModel,
	}, finance.PartnerPostInput{
		PartnerId:       req.CarrierId,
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
