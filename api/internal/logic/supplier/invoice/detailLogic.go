package invoice

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"context"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
)

type DetailLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewDetailLogic(ctx context.Context, svcCtx *svc.ServiceContext) *DetailLogic {
	return &DetailLogic{Logger: logx.WithContext(ctx), ctx: ctx, svcCtx: svcCtx}
}

func (l *DetailLogic) Detail(req *types.CustomerDocumentDetailRequest) (*types.SupplierInvoiceResponse, error) {
	resp := &types.SupplierInvoiceResponse{}
	var row model.SupplierInvoice
	id, err := parseOID(req.Id)
	if err == nil {
		err = l.svcCtx.SupplierInvoiceModel.FindOne(l.ctx, bson.M{"_id": id}).Decode(&row)
	}
	resp.Code, resp.Msg = responseStatus(l.ctx, err)
	if err == nil {
		resp.Data = viewSupplierInvoice(row)
	}
	return resp, nil
}
