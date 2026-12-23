package invoice

import (
	"api/internal/svc"
	"api/internal/types"
	"context"

	"github.com/zeromicro/go-zero/core/logx"
)

type AddLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewAddLogic(ctx context.Context, svcCtx *svc.ServiceContext) *AddLogic {
	return &AddLogic{Logger: logx.WithContext(ctx), ctx: ctx, svcCtx: svcCtx}
}

func (l *AddLogic) Add(req *types.SupplierInvoiceSaveRequest) (*types.SupplierInvoiceResponse, error) {
	return saveSupplierInvoice(l.ctx, l.svcCtx, req, true), nil
}
