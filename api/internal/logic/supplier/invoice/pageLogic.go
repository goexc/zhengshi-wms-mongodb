package invoice

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"context"
	"math"
	"regexp"
	"strconv"
	"strings"
	"unicode/utf8"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
)

type PageLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewPageLogic(ctx context.Context, svcCtx *svc.ServiceContext) *PageLogic {
	return &PageLogic{Logger: logx.WithContext(ctx), ctx: ctx, svcCtx: svcCtx}
}

func (l *PageLogic) Page(req *types.SupplierInvoicePageRequest) (*types.SupplierInvoicePageResponse, error) {
	resp := &types.SupplierInvoicePageResponse{Data: types.SupplierInvoicePage{List: []types.SupplierInvoice{}}}
	page, size := req.Page, req.Size
	if page == 0 {
		page = 1
	}
	if size == 0 {
		size = 20
	}
	if page < 1 || page > 1000000 || size < 1 || size > 100 {
		resp.Code, resp.Msg = responseStatus(l.ctx, invalid("页码或每页条数错误（每页1至100条）"))
		return resp, nil
	}
	skip := (page - 1) * size

	filter := bson.M{}
	if strings.TrimSpace(req.SupplierId) != "" {
		id, err := parseOID(req.SupplierId)
		if err != nil {
			resp.Code, resp.Msg = responseStatus(l.ctx, err)
			return resp, nil
		}
		filter["supplier_id"] = id.Hex()
	}
	if strings.TrimSpace(req.OperatingEntityId) != "" {
		eid, err := parseOID(req.OperatingEntityId)
		if err != nil {
			resp.Code, resp.Msg = responseStatus(l.ctx, invalid("我方交易主体 ID 格式错误"))
			return resp, nil
		}
		filter["operating_entity_id"] = eid.Hex()
	}
	if st := strings.TrimSpace(req.Status); st != "" {
		if st != "active" && st != "voided" {
			resp.Code, resp.Msg = responseStatus(l.ctx, invalid("状态筛选不合法"))
			return resp, nil
		}
		filter["status"] = st
	}
	if kw := strings.TrimSpace(req.Keyword); kw != "" {
		if utf8.RuneCountInString(kw) > 128 {
			resp.Code, resp.Msg = responseStatus(l.ctx, invalid("搜索内容最多128字"))
			return resp, nil
		}
		pat := primitive.Regex{Pattern: regexp.QuoteMeta(kw), Options: "i"}
		filter["$or"] = bson.A{bson.M{"invoice_number": pat}, bson.M{"supplier_name": pat}}
	}
	if !validDate(req.DateStart, true) || !validDate(req.DateEnd, true) || (req.DateEnd > 0 && req.DateStart > req.DateEnd) {
		resp.Code, resp.Msg = responseStatus(l.ctx, invalid("日期范围不合法"))
		return resp, nil
	}
	if req.DateStart > 0 || req.DateEnd > 0 {
		r := bson.M{}
		if req.DateStart > 0 {
			r["$gte"] = req.DateStart
		}
		if req.DateEnd > 0 {
			r["$lte"] = req.DateEnd
		}
		filter["invoice_date"] = r
	}
	if tr := strings.TrimSpace(req.TaxRate); tr != "" {
		rate, err := strconv.ParseFloat(tr, 64)
		if err != nil || math.IsNaN(rate) || math.IsInf(rate, 0) || rate < 0 || rate > 100 {
			resp.Code, resp.Msg = responseStatus(l.ctx, invalid("税率筛选不合法"))
			return resp, nil
		}
		filter["tax_rate"] = rate
	}

	sumEffective := func(field string) bson.M {
		return bson.M{"$sum": bson.M{"$cond": bson.A{bson.M{"$eq": bson.A{"$status", "voided"}}, 0, "$" + field}}}
	}
	sumVoided := bson.M{"$sum": bson.M{"$cond": bson.A{bson.M{"$eq": bson.A{"$status", "voided"}}, "$total_amount_minor", 0}}}
	pipeline := mongo.Pipeline{
		bson.D{{Key: "$match", Value: filter}},
		bson.D{{Key: "$facet", Value: bson.M{
			"list": bson.A{
				bson.M{"$sort": bson.D{{Key: "invoice_date", Value: -1}, {Key: "_id", Value: -1}}},
				bson.M{"$skip": skip},
				bson.M{"$limit": size},
			},
			"summary": bson.A{
				bson.M{"$group": bson.M{
					"_id":    nil,
					"count":  bson.M{"$sum": 1},
					"net":    sumEffective("amount_excluding_tax_minor"),
					"tax":    sumEffective("tax_amount_minor"),
					"total":  sumEffective("total_amount_minor"),
					"voided": sumVoided,
				}},
			},
		}}},
	}
	cur, err := l.svcCtx.SupplierInvoiceModel.Aggregate(l.ctx, pipeline, options.Aggregate().SetAllowDiskUse(true))
	if err == nil {
		defer cur.Close(l.ctx)
		var results []struct {
			List    []model.SupplierInvoice `bson:"list"`
			Summary []struct {
				Count  int64 `bson:"count"`
				Net    int64 `bson:"net"`
				Tax    int64 `bson:"tax"`
				Total  int64 `bson:"total"`
				Voided int64 `bson:"voided"`
			} `bson:"summary"`
		}
		err = cur.All(l.ctx, &results)
		if err == nil && len(results) > 0 {
			for _, r := range results[0].List {
				resp.Data.List = append(resp.Data.List, viewSupplierInvoice(r))
			}
			if len(results[0].Summary) > 0 {
				sum := results[0].Summary[0]
				resp.Data.Total = sum.Count
				resp.Data.Summary = types.CustomerInvoiceSummary{
					Count: sum.Count, AmountExcludingTax: major(sum.Net),
					TaxAmount: major(sum.Tax), TotalAmount: major(sum.Total), VoidedAmount: major(sum.Voided),
				}
			}
		}
	}
	resp.Code, resp.Msg = responseStatus(l.ctx, err)
	return resp, nil
}
