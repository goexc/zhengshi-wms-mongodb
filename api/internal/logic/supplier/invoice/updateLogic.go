package invoice

import (
	"api/internal/svc"
	"api/internal/types"
	"context"

	"github.com/zeromicro/go-zero/core/logx"
)

type UpdateLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewUpdateLogic(ctx context.Context, svcCtx *svc.ServiceContext) *UpdateLogic {
	return &UpdateLogic{Logger: logx.WithContext(ctx), ctx: ctx, svcCtx: svcCtx}
}

func (l *UpdateLogic) Update(req *types.SupplierInvoiceSaveRequest) (*types.SupplierInvoiceResponse, error) {
	return saveSupplierInvoice(l.ctx, l.svcCtx, req, false), nil
}
