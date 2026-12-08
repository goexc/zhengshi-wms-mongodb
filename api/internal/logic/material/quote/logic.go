package quote

import (
	"context"
	"errors"
	"net/http"
	"regexp"
	"strings"

	"api/internal/svc"
	"api/internal/types"
	"api/model"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
	"go.mongodb.org/mongo-driver/mongo/readconcern"
	"go.mongodb.org/mongo-driver/mongo/writeconcern"
)

type quoteService struct {
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

type quoteCalculation struct {
	costItems    []model.MaterialQuoteCostItem
	simplePrice  float64
	totalCost    float64
	profitRate   float64
	profitAmount float64
	taxAmount    float64
	finalPrice   float64
	totalAmount  float64
}

type businessError struct {
	message string
}

func (e businessError) Error() string {
	return e.message
}

func (l *quoteService) findDelivery(id string, resp *types.MaterialQuoteResponse) (model.CustomerMaterialDelivery, bool) {
	var delivery model.CustomerMaterialDelivery
	deliveryId, idErr := primitive.ObjectIDFromHex(strings.TrimSpace(id))
	if idErr != nil {
		resp.Code = http.StatusBadRequest
		resp.Msg = "客户新增物料记录不存在"
		return delivery, false
	}
	err := l.svcCtx.CustomerMaterialDeliveryModel.FindOne(l.ctx, bson.M{"_id": deliveryId}).Decode(&delivery)
	switch err {
	case nil:
		if !delivery.SourceValid && strings.TrimSpace(delivery.SourceInvalidReason) != "" {
			resp.Code = http.StatusBadRequest
			resp.Msg = "客户新增物料记录来源已失效，请重建记录后刷新列表"
			return delivery, false
		}
		return delivery, true
	case mongo.ErrNoDocuments:
		resp.Code = http.StatusBadRequest
		resp.Msg = "客户新增物料记录不存在"
		return delivery, false
	default:
		logx.WithContext(l.ctx).Errorf("查询客户新增物料记录[%s]失败: %v", id, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return delivery, false
	}
}

func (l *quoteService) validateQuoteActive(quote model.MaterialQuote) (string, error) {
	if !quote.SourceValid && strings.TrimSpace(quote.SourceInvalidReason) != "" {
		return "客户新增物料报价来源已失效，请重新生成报价", nil
	}
	return l.validateQuoteDeliveryActive(quote.DeliveryId)
}

func (l *quoteService) validateQuoteDeliveryActive(deliveryId string) (string, error) {
	id, err := primitive.ObjectIDFromHex(strings.TrimSpace(deliveryId))
	if err != nil {
		return "客户新增物料记录不存在", nil
	}

	var delivery model.CustomerMaterialDelivery
	err = l.svcCtx.CustomerMaterialDeliveryModel.FindOne(l.ctx, bson.M{"_id": id}).Decode(&delivery)
	switch err {
	case nil:
		if !delivery.SourceValid && strings.TrimSpace(delivery.SourceInvalidReason) != "" {
			return "客户新增物料记录来源已失效，请重建记录后刷新列表", nil
		}
		return "", nil
	case mongo.ErrNoDocuments:
		return "客户新增物料记录不存在", nil
	default:
		return "", err
	}
}

func (l *quoteService) page(req *types.MaterialQuotePageRequest) (resp *types.MaterialQuotePageResponse, err error) {
	resp = new(types.MaterialQuotePageResponse)
	filter := bson.M{"source_valid": bson.M{"$ne": false}}
	if strings.TrimSpace(req.CustomerId) != "" {
		filter["customer_id"] = strings.TrimSpace(req.CustomerId)
	}
	if strings.TrimSpace(req.MaterialId) != "" {
		filter["material_id"] = strings.TrimSpace(req.MaterialId)
	}
	if strings.TrimSpace(req.DeliveryId) != "" {
		filter["delivery_id"] = strings.TrimSpace(req.DeliveryId)
	}
	if strings.TrimSpace(req.Status) != "" {
		filter["status"] = strings.TrimSpace(req.Status)
	}
	if strings.TrimSpace(req.QuoteMode) != "" {
		filter["quote_mode"] = strings.TrimSpace(req.QuoteMode)
	}
	if strings.TrimSpace(req.MaterialName) != "" {
		filter["material_name"] = primitive.Regex{Pattern: regexp.QuoteMeta(strings.TrimSpace(req.MaterialName)), Options: "i"}
	}
	if strings.TrimSpace(req.MaterialModel) != "" {
		filter["material_model"] = primitive.Regex{Pattern: regexp.QuoteMeta(strings.TrimSpace(req.MaterialModel)), Options: "i"}
	}

	total, err := l.svcCtx.MaterialQuoteModel.CountDocuments(l.ctx, filter)
	if err != nil {
		logx.WithContext(l.ctx).Errorf("查询物料报价单数量失败: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	opts := options.Find().
		SetSort(bson.D{{Key: "updated_at", Value: -1}, {Key: "created_at", Value: -1}}).
		SetSkip((req.Page - 1) * req.Size).
		SetLimit(req.Size)
	cur, err := l.svcCtx.MaterialQuoteModel.Find(l.ctx, filter, opts)
	if err != nil {
		logx.WithContext(l.ctx).Errorf("查询物料报价单失败: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	defer cur.Close(l.ctx)

	var quotes []model.MaterialQuote
	if err = cur.All(l.ctx, &quotes); err != nil {
		logx.WithContext(l.ctx).Errorf("解析物料报价单列表失败: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	resp.Data.Total = total
	for _, one := range quotes {
		resp.Data.List = append(resp.Data.List, toTypeQuote(one))
	}
	return resp, nil
}

func (l *quoteService) info(req *types.MaterialQuoteIdRequest) (resp *types.MaterialQuoteResponse, err error) {
	resp = new(types.MaterialQuoteResponse)
	quote, ok := findQuoteById(l.ctx, l.svcCtx, req.Id, resp)
	if !ok {
		return resp, nil
	}
	if msg, e := l.validateQuoteActive(quote); e != nil {
		logx.WithContext(l.ctx).Errorf("校验物料报价单[%s]来源首次交付记录失败: %v", req.Id, e)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	} else if msg != "" {
		resp.Code = http.StatusBadRequest
		resp.Msg = msg
		return resp, nil
	}
	resp.Code = http.StatusOK
	resp.Msg = "成功"
	resp.Data = toTypeQuote(quote)
	return resp, nil
}

func findQuoteById(ctx context.Context, svcCtx *svc.ServiceContext, id string, resp *types.MaterialQuoteResponse) (model.MaterialQuote, bool) {
	var quote model.MaterialQuote
	quoteId, idErr := primitive.ObjectIDFromHex(strings.TrimSpace(id))
	if idErr != nil {
		resp.Code = http.StatusBadRequest
		resp.Msg = "报价单不存在"
		return quote, false
	}
	err := svcCtx.MaterialQuoteModel.FindOne(ctx, bson.M{"_id": quoteId}).Decode(&quote)
	switch err {
	case nil:
		return quote, true
	case mongo.ErrNoDocuments:
		resp.Code = http.StatusBadRequest
		resp.Msg = "报价单不存在"
		return quote, false
	default:
		logx.WithContext(ctx).Errorf("查询物料报价单[%s]失败: %v", id, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return quote, false
	}
}

func withTransaction(ctx context.Context, svcCtx *svc.ServiceContext, fn func(mongo.SessionContext) error) error {
	session, err := svcCtx.DBClient.StartSession()
	if err != nil {
		return err
	}
	defer session.EndSession(ctx)

	txnOpts := options.Transaction().
		SetReadConcern(readconcern.Snapshot()).
		SetWriteConcern(writeconcern.Majority())
	_, err = session.WithTransaction(ctx, func(dbCtx mongo.SessionContext) (interface{}, error) {
		if e := fn(dbCtx); e != nil {
			return nil, e
		}
		return nil, nil
	}, txnOpts)
	return err
}

func fillMutationError(resp *types.MaterialQuoteResponse, err error) {
	if isBusinessError(err) {
		resp.Code = http.StatusBadRequest
		resp.Msg = err.Error()
		return
	}
	resp.Code = http.StatusInternalServerError
	resp.Msg = "服务器内部错误"
}

func isBusinessError(err error) bool {
	var target businessError
	return errors.As(err, &target)
}
