package invoice

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"context"
	"strings"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/mongo"
)

type VoidLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewVoidLogic(ctx context.Context, svcCtx *svc.ServiceContext) *VoidLogic {
	return &VoidLogic{Logger: logx.WithContext(ctx), ctx: ctx, svcCtx: svcCtx}
}

func (l *VoidLogic) Void(req *types.CustomerDocumentVoidRequest) (*types.SupplierInvoiceResponse, error) {
	resp := &types.SupplierInvoiceResponse{}
	id, err := parseOID(req.Id)
	reqKey := strings.TrimSpace(req.IdempotencyKey)
	var reason string
	if err == nil && (reqKey == "" || len(reqKey) > 128) {
		err = invalid("缺少有效幂等键，请重新打开表单")
	}
	if err == nil {
		reason, err = cleanRemark(req.Reason)
	}
	if err == nil && reason == "" {
		err = invalid("作废原因必填")
	}
	if err != nil {
		resp.Code, resp.Msg = responseStatus(ctxErr(l.ctx), err)
		return resp, nil
	}

	reqHash := hashJSON([]any{"void", id.Hex(), req.Version, reason})
	var result model.SupplierInvoice
	err = runTx(l.ctx, l.svcCtx, func(dbCtx mongo.SessionContext) error {
		var current model.SupplierInvoice
		if e := l.svcCtx.SupplierInvoiceModel.FindOne(dbCtx, bson.M{"_id": id}).Decode(&current); e != nil {
			return e
		}
		if repeated, e := replayHistory(current.History, reqKey, reqHash); e != nil {
			return e
		} else if repeated {
			result = current
			return nil
		}
		if current.Status != "active" {
			return conflict("该发票已作废，请刷新核对")
		}
		if req.Version < 1 || current.Version != req.Version {
			return conflict("记录已被修改，请刷新后重试")
		}
		if _, e := touchSupplier(dbCtx, l.svcCtx, current.SupplierId); e != nil {
			return e
		}
		ev := makeHistory(l.ctx, "void", reason, reqKey, reqHash)
		res, e := l.svcCtx.SupplierInvoiceModel.UpdateOne(
			dbCtx,
			bson.M{"_id": id, "version": req.Version, "status": "active"},
			bson.M{"$set": bson.M{"status": "voided", "updated_at": ev.Time}, "$inc": bson.M{"version": 1}, "$push": bson.M{"history": ev}},
		)
		if e != nil {
			return e
		}
		if res.MatchedCount != 1 {
			return conflict("记录状态或版本已变化，请刷新后重试")
		}
		return l.svcCtx.SupplierInvoiceModel.FindOne(dbCtx, bson.M{"_id": id}).Decode(&result)
	})
	resp.Code, resp.Msg = responseStatus(l.ctx, err)
	if err == nil {
		resp.Data = viewSupplierInvoice(result)
	}
	return resp, nil
}

func ctxErr(ctx context.Context) context.Context { return ctx }
