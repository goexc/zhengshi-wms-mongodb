package invoice

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
	"context"
	"net/http"
	"strings"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
)

type OpeningLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewOpeningLogic(ctx context.Context, svcCtx *svc.ServiceContext) *OpeningLogic {
	return &OpeningLogic{Logger: logx.WithContext(ctx), ctx: ctx, svcCtx: svcCtx}
}

func (l *OpeningLogic) Opening(req *types.InvoiceOpeningQueryRequest) (*types.InvoiceOpeningListResponse, error) {
	resp := &types.InvoiceOpeningListResponse{Data: []types.InvoiceOpeningItem{}}
	partnerType := strings.TrimSpace(req.PartnerType)
	if partnerType != code.ReconcileSideSupplier && partnerType != code.ReconcileSideCustomer {
		resp.Code = http.StatusBadRequest
		resp.Msg = "partner_type 必须是 supplier 或 customer"
		return resp, nil
	}
	filter := bson.M{"partner_type": partnerType}
	if pid := strings.TrimSpace(req.PartnerId); pid != "" {
		filter["partner_id"] = pid
	}
	cur, err := l.svcCtx.InvoiceOpeningBalanceModel.Find(l.ctx, filter)
	if err != nil {
		l.Errorf("查询发票期初差额: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	defer cur.Close(l.ctx)
	var rows []model.InvoiceOpeningBalance
	if err = cur.All(l.ctx, &rows); err != nil {
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	for _, r := range rows {
		resp.Data = append(resp.Data, types.InvoiceOpeningItem{
			Id: r.Id.Hex(), PartnerType: r.PartnerType, PartnerId: r.PartnerId, PartnerName: r.PartnerName,
			AsOfDate: r.AsOfDate, Amount: code.MinorToMoney(r.AmountMinor), Remark: r.Remark,
			Version: r.Version, UpdatedAt: r.UpdatedAt,
		})
	}
	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
