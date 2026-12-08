package transaction

import (
	"api/internal/logic/customer/finance"
	"api/internal/svc"
	"api/internal/types"
	financeCode "api/pkg/code"
	"context"

	"github.com/zeromicro/go-zero/core/logx"
)

type PageLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

// 供应商财务流水分页
func NewPageLogic(ctx context.Context, svcCtx *svc.ServiceContext) *PageLogic {
	return &PageLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *PageLogic) Page(req *types.SupplierTransactionPageRequest) (resp *types.PartnerTransactionsResponse, err error) {
	return finance.PaginatePartnerTransactions(l.ctx, finance.PartnerLedgerSpec{
		Kind:       financeCode.PartnerKindSupplier,
		Label:      "供应商",
		PartnerCol: l.svcCtx.SupplierModel,
		TxCol:      l.svcCtx.SupplierTransactionModel,
	}, req.SupplierId, req.Page, req.Size)
}
