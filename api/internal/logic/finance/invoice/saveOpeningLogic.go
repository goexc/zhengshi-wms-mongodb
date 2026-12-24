package invoice

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
	"api/pkg/timex"
	"context"
	"errors"
	"math"
	"net/http"
	"strings"
	"time"
	"unicode/utf8"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
)

type SaveOpeningLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewSaveOpeningLogic(ctx context.Context, svcCtx *svc.ServiceContext) *SaveOpeningLogic {
	return &SaveOpeningLogic{Logger: logx.WithContext(ctx), ctx: ctx, svcCtx: svcCtx}
}

func (l *SaveOpeningLogic) SaveOpening(req *types.InvoiceOpeningSaveRequest) (*types.InvoiceOpeningResponse, error) {
	resp := &types.InvoiceOpeningResponse{}
	partnerType := strings.TrimSpace(req.PartnerType)
	if partnerType != code.ReconcileSideSupplier && partnerType != code.ReconcileSideCustomer {
		resp.Code = http.StatusBadRequest
		resp.Msg = "partner_type 必须是 supplier 或 customer"
		return resp, nil
	}
	oid, err := primitive.ObjectIDFromHex(strings.TrimSpace(req.PartnerId))
	if err != nil || oid.IsZero() {
		resp.Code = http.StatusBadRequest
		resp.Msg = "伙伴ID格式错误"
		return resp, nil
	}
	if strings.TrimSpace(req.AsOfDate) == "" {
		resp.Code = http.StatusBadRequest
		resp.Msg = "期初截点日期必填"
		return resp, nil
	}
	asOfDate, dateErr := timex.ParseDateStart(req.AsOfDate)
	if dateErr != nil {
		resp.Code = http.StatusBadRequest
		resp.Msg = "期初截点日期格式错误，请使用 YYYY-MM-DD"
		return resp, nil
	}
	if math.IsNaN(req.Amount) || math.IsInf(req.Amount, 0) || math.Abs(req.Amount) > 9999999999.99 {
		resp.Code = http.StatusBadRequest
		resp.Msg = "期初金额超出允许范围"
		return resp, nil
	}
	remark := strings.TrimSpace(req.Remark)
	if utf8.RuneCountInString(remark) > 500 {
		resp.Code = http.StatusBadRequest
		resp.Msg = "备注最多500字"
		return resp, nil
	}

	partnerName := ""
	if partnerType == code.ReconcileSideSupplier {
		var sup model.Supplier
		if e := l.svcCtx.SupplierModel.FindOne(l.ctx, bson.M{"_id": oid, "status": bson.M{"$ne": "删除"}}).Decode(&sup); e != nil {
			resp.Code = http.StatusBadRequest
			resp.Msg = "供应商不存在"
			return resp, nil
		}
		partnerName = sup.Name
	} else {
		var cus model.Customer
		if e := l.svcCtx.CustomerModel.FindOne(l.ctx, bson.M{"_id": oid, "is_deleted": bson.M{"$ne": true}, "status": bson.M{"$ne": "删除"}}).Decode(&cus); e != nil {
			resp.Code = http.StatusBadRequest
			resp.Msg = "客户不存在"
			return resp, nil
		}
		partnerName = cus.Name
	}

	amountMinor := code.MoneyToMinor(req.Amount)
	uid, _ := l.ctx.Value("uid").(string)
	uname, _ := l.ctx.Value("name").(string)
	now := time.Now().Unix()

	var current model.InvoiceOpeningBalance
	findErr := l.svcCtx.InvoiceOpeningBalanceModel.FindOne(l.ctx, bson.M{
		"partner_type": partnerType,
		"partner_id":   oid.Hex(),
	}).Decode(&current)

	if errors.Is(findErr, mongo.ErrNoDocuments) {
		doc := model.InvoiceOpeningBalance{
			Id:          primitive.NewObjectID(),
			PartnerType: partnerType,
			PartnerId:   oid.Hex(),
			PartnerName: partnerName,
			AsOfDate:    asOfDate,
			AmountMinor: amountMinor,
			Remark:      remark,
			Version:     1,
			UpdatedAt:   now,
			History: []model.DocumentHistory{{
				Action: "create", Remark: remark, Time: now, Operator: uid, OperatorName: uname,
			}},
		}
		if _, err = l.svcCtx.InvoiceOpeningBalanceModel.InsertOne(l.ctx, &doc); err != nil {
			if mongo.IsDuplicateKeyError(err) {
				resp.Code = http.StatusConflict
				resp.Msg = "期初记录已被创建，请刷新后重试"
				return resp, nil
			}
			l.Errorf("创建期初差额: %v", err)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
		resp.Code = http.StatusOK
		resp.Msg = "成功"
		resp.Data = types.InvoiceOpeningItem{
			Id: doc.Id.Hex(), PartnerType: doc.PartnerType, PartnerId: doc.PartnerId, PartnerName: doc.PartnerName,
			AsOfDate: doc.AsOfDate, Amount: code.MinorToMoney(doc.AmountMinor), Remark: doc.Remark,
			Version: doc.Version, UpdatedAt: doc.UpdatedAt,
		}
		return resp, nil
	} else if findErr != nil {
		l.Errorf("查询期初差额: %v", findErr)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	if req.Version > 0 && req.Version != current.Version {
		resp.Code = http.StatusConflict
		resp.Msg = "期初记录已被他人修改，请刷新后重试"
		return resp, nil
	}
	ev := model.DocumentHistory{
		Action: "update", Remark: remark, Time: now, Operator: uid, OperatorName: uname,
		Before: bson.M{"as_of_date": current.AsOfDate, "amount_minor": current.AmountMinor, "remark": current.Remark},
	}
	res, err := l.svcCtx.InvoiceOpeningBalanceModel.UpdateOne(
		l.ctx,
		bson.M{"_id": current.Id, "version": current.Version},
		bson.M{
			"$set":  bson.M{"partner_name": partnerName, "as_of_date": asOfDate, "amount_minor": amountMinor, "remark": remark, "updated_at": now},
			"$inc":  bson.M{"version": 1},
			"$push": bson.M{"history": ev},
		},
	)
	if err != nil {
		l.Errorf("更新期初差额: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	if res.MatchedCount != 1 {
		resp.Code = http.StatusConflict
		resp.Msg = "期初记录已被他人修改，请刷新后重试"
		return resp, nil
	}
	resp.Code = http.StatusOK
	resp.Msg = "成功"
	resp.Data = types.InvoiceOpeningItem{
		Id: current.Id.Hex(), PartnerType: partnerType, PartnerId: oid.Hex(), PartnerName: partnerName,
		AsOfDate: asOfDate, Amount: code.MinorToMoney(amountMinor), Remark: remark,
		Version: current.Version + 1, UpdatedAt: now,
	}
	return resp, nil
}
