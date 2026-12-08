package outbound

import (
	customerfinance "api/internal/logic/customer/finance"
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	financeCode "api/pkg/code"
	"context"
	"fmt"
	"net/http"
	"strings"
	"time"

	"github.com/shopspring/decimal"
	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/mongo"
)

type ReceiptLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewReceiptLogic(ctx context.Context, svcCtx *svc.ServiceContext) *ReceiptLogic {
	return &ReceiptLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *ReceiptLogic) Receipt(req *types.OutboundOrderReceiptRequest) (resp *types.BaseResponse, err error) {
	return runOutboundMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewReceiptLogic(ctx, l.svcCtx).receipt(req)
	})
}

func (l *ReceiptLogic) receipt(req *types.OutboundOrderReceiptRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	//1.查询出库单
	orderCode := strings.TrimSpace(req.Code)
	singleRes := l.svcCtx.OutboundOrderModel.FindOne(l.ctx, bson.M{"code": orderCode})
	switch singleRes.Err() {
	case nil:
	case mongo.ErrNoDocuments:
		resp.Code = http.StatusBadRequest
		resp.Msg = "出库单不存在"
		return resp, nil
	default:
		l.Errorf("查询出库单[%s]: %v", orderCode, singleRes.Err())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}

	var order model.OutboundOrder
	if err = singleRes.Decode(&order); err != nil {
		l.Errorf("解析出库单[%s]: %v", orderCode, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	//1.2 出库单状态必须是“已出库”
	switch order.Status {
	case "预发货", "待拣货", "已拣货", "已打包", "已称重":
		resp.Code = http.StatusBadRequest
		resp.Msg = fmt.Sprintf("%s出库单无法签收", order.Status)
		return resp, nil
	case "已出库":
	default:
		resp.Code = http.StatusBadRequest
		resp.Msg = "不能重复签收"
		return resp, nil
	}

	//1.3 签收时间不能超过当前时间
	if req.ReceiptTime > time.Now().Unix() {
		resp.Code = http.StatusBadRequest
		resp.Msg = "出库单签收时间不能超过当前时间"
		return resp, nil
	}

	//1.4 计算出库单总金额
	cur, err := l.svcCtx.OutboundMaterialModel.Find(l.ctx, bson.M{"order_code": orderCode})
	if err != nil {
		l.Errorf("检索出库单[%s]物料列表: %v", orderCode, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	defer cur.Close(l.ctx)

	var materials []model.OutboundOrderMaterial
	if err = cur.All(l.ctx, &materials); err != nil {
		l.Errorf("解析出库单[%s]物料列表: %v", orderCode, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	var amount decimal.Decimal
	unpricedCount := 0
	for _, one := range materials {
		if one.Price <= 0 {
			unpricedCount++
		}
		amount = decimal.NewFromFloat(one.Quantity).Mul(decimal.NewFromFloat(one.Price)).Add(amount)
	}
	amount = amount.Add(decimal.NewFromFloat(order.CarrierCost)).Add(decimal.NewFromFloat(order.OtherCost))

	priceStatus := financeCode.OutboundPriceStatusFullyPriced
	switch {
	case len(materials) > 0 && unpricedCount == len(materials):
		priceStatus = financeCode.OutboundPriceStatusUnpriced
	case unpricedCount > 0:
		priceStatus = financeCode.OutboundPriceStatusPartialPriced
	}
	outboundTypeCode := order.TypeCode
	if outboundTypeCode == "" {
		outboundTypeCode = financeCode.OutboundTypeCodeFromLabel(order.Type)
	}
	arStatus := financeCode.OutboundARStatusNotApplicable
	shouldCreateAR := financeCode.ShouldCreateReceivable(outboundTypeCode)
	if shouldCreateAR {
		arStatus = financeCode.OutboundARStatusPending
		if priceStatus == financeCode.OutboundPriceStatusFullyPriced {
			arStatus = financeCode.OutboundARStatusPosted
		}
	}

	// 合并已有附件与本次签收附件，避免空签收附件覆盖清空出库单原附件
	mergedAnnex := mergeNonEmptyAnnex(order.Annex, req.Annex)
	now := time.Now().Unix()

	//2.修改发货单状态：已出库->已签收
	set := bson.M{
		"$set": bson.M{
			"status":       "已签收",
			"annex":        mergedAnnex,
			"total_amount": amount.InexactFloat64(),
			"type_code":    outboundTypeCode,
			"price_status": priceStatus,
			"ar_status":    arStatus,
			"receipt_time": req.ReceiptTime,
			"updated_at":   now,
		},
		"$inc": bson.M{"revision_no": int64(1)},
	}

	updateRes, err := l.svcCtx.OutboundOrderModel.UpdateOne(l.ctx, outboundStateFilter(order), set)
	if err != nil {
		l.Errorf("更新出库单[%s]状态(已签收): %v", orderCode, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	if updateRes.MatchedCount != 1 {
		resp.Code = http.StatusConflict
		resp.Msg = "出库单状态已变化，请刷新后重试"
		return resp, nil
	}

	if shouldCreateAR && priceStatus == financeCode.OutboundPriceStatusFullyPriced {
		//3.添加客户交易记录。未完全定价的签收单只进入 pending，应收在补齐价格后生成。
		uid, uname := ctxActor(l.ctx)
		_, err = customerfinance.PostTransaction(l.ctx, l.svcCtx, customerfinance.PostTransactionRequest{
			TransactionType: financeCode.TransactionTypeOutboundAR,
			Status:          financeCode.TransactionStatusConfirmed,
			Code:            financeCode.NextCustomerTransactionCode(),
			OrderCode:       order.Code,
			SourceType:      financeCode.SourceTypeOutboundOrder,
			SourceId:        order.Id.Hex(),
			SourceCode:      order.Code,
			IdempotencyKey:  financeCode.IdempotencyKey(financeCode.TransactionTypeOutboundAR, order.Id.Hex()),
			CustomerId:      order.CustomerId,
			CustomerName:    order.CustomerName,
			Amount:          amount.InexactFloat64(),
			Annex:           mergedAnnex,
			Time:            req.ReceiptTime,
			Creator:         uid,
			CreatorName:     uname,
			CreatedAt:       now,
		})
		if err != nil {
			l.Errorf("添加客户[%s]订单[%s]应收账款: %v", order.CustomerName, order.Code, err)
			if msg, isBusiness := customerfinance.IsBusinessError(err); isBusiness {
				resp.Code = http.StatusBadRequest
				resp.Msg = msg
				return resp, nil
			}
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
