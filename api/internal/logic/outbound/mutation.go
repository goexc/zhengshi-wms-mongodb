package outbound

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	financeCode "api/pkg/code"
	"api/pkg/timex"
	"context"
	"errors"
	"fmt"
	"math"
	"net/http"
	"regexp"
	"strconv"
	"strings"
	"time"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
	"go.mongodb.org/mongo-driver/mongo/readconcern"
	"go.mongodb.org/mongo-driver/mongo/writeconcern"
)

var errOutboundMutationRejected = errors.New("outbound mutation rejected")

var outboundBeijingZone = timex.BeijingZone

// resolveDispatchDepartureTime 校验并解析极速开单的出库日期（YYYY-MM-DD；留空默认北京时间当日零时，不得晚于当前时间）。
func resolveDispatchDepartureTime(reqDepartureTime string, now int64) (int64, string) {
	s := strings.TrimSpace(reqDepartureTime)
	if s == "" {
		return timex.StartOfDayUnix(now), ""
	}
	ts, err := timex.ParseDateStart(s)
	if err != nil {
		return 0, "出库日期格式错误，请使用YYYY-MM-DD"
	}
	if ts > now {
		return 0, "出库时间不能超过当前时间"
	}
	return ts, ""
}

// resolveUpdateDispatchDepartureTime 校验并解析极速开单修改时的出库日期（YYYY-MM-DD；留空沿用原值，非空不得晚于当前时间）。
func resolveUpdateDispatchDepartureTime(reqDepartureTime string, existingDepartureTime, now int64) (int64, string) {
	s := strings.TrimSpace(reqDepartureTime)
	if s == "" {
		return existingDepartureTime, ""
	}
	ts, err := timex.ParseDateStart(s)
	if err != nil {
		return 0, "出库日期格式错误，请使用YYYY-MM-DD"
	}
	if ts > now {
		return 0, "出库时间不能超过当前时间"
	}
	return ts, ""
}

// runOutboundMutation keeps the order and its inventory/material changes in one
// transaction, including when a business validation rejects a partial mutation.
func runOutboundMutation(ctx context.Context, svcCtx *svc.ServiceContext, apply func(context.Context) (*types.BaseResponse, error)) (*types.BaseResponse, error) {
	session, err := svcCtx.DBClient.StartSession()
	if err != nil {
		logx.WithContext(ctx).Errorf("start outbound mutation: %v", err)
		return &types.BaseResponse{Code: http.StatusInternalServerError, Msg: "创建出库事务失败"}, nil
	}
	defer session.EndSession(ctx)
	txnOpts := options.Transaction().
		SetReadConcern(readconcern.Snapshot()).
		SetWriteConcern(writeconcern.Majority())
	var response *types.BaseResponse
	_, err = session.WithTransaction(ctx, func(sc mongo.SessionContext) (interface{}, error) {
		var applyErr error
		response, applyErr = apply(sc)
		if applyErr != nil {
			return nil, applyErr
		}
		if response == nil || response.Code != http.StatusOK {
			return nil, errOutboundMutationRejected
		}
		return nil, nil
	}, txnOpts)
	if errors.Is(err, errOutboundMutationRejected) && response != nil {
		return response, nil
	}
	if err != nil {
		logx.WithContext(ctx).Errorf("commit outbound mutation: %v", err)
		return &types.BaseResponse{Code: http.StatusInternalServerError, Msg: "出库操作未确认完成，请刷新单据后重试"}, nil
	}
	return response, nil
}

// runOutboundDispatchMutation 在事务内执行返回 OutboundDispatchResponse 的开单操作。
func runOutboundDispatchMutation(ctx context.Context, svcCtx *svc.ServiceContext, apply func(context.Context) (*types.OutboundDispatchResponse, error)) (*types.OutboundDispatchResponse, error) {
	session, err := svcCtx.DBClient.StartSession()
	if err != nil {
		logx.WithContext(ctx).Errorf("start outbound dispatch mutation: %v", err)
		return &types.OutboundDispatchResponse{Code: http.StatusInternalServerError, Msg: "创建出库事务失败"}, nil
	}
	defer session.EndSession(ctx)
	txnOpts := options.Transaction().
		SetReadConcern(readconcern.Snapshot()).
		SetWriteConcern(writeconcern.Majority())
	var response *types.OutboundDispatchResponse
	_, err = session.WithTransaction(ctx, func(sc mongo.SessionContext) (interface{}, error) {
		var applyErr error
		response, applyErr = apply(sc)
		if applyErr != nil {
			return nil, applyErr
		}
		if response == nil || response.Code != http.StatusOK {
			return nil, errOutboundMutationRejected
		}
		return nil, nil
	}, txnOpts)
	if errors.Is(err, errOutboundMutationRejected) && response != nil {
		return response, nil
	}
	if err != nil {
		logx.WithContext(ctx).Errorf("commit outbound dispatch mutation: %v", err)
		return &types.OutboundDispatchResponse{Code: http.StatusInternalServerError, Msg: "极速开单未确认完成，请刷新后重试"}, nil
	}
	return response, nil
}

func outboundStateFilter(order model.OutboundOrder) bson.M {
	filter := outboundRevisionFilter(order.Id, order.RevisionNo)
	filter["status"] = order.Status
	return filter
}

func ctxActor(ctx context.Context) (string, string) {
	uid, _ := ctx.Value("uid").(string)
	name, _ := ctx.Value("name").(string)
	return strings.TrimSpace(uid), strings.TrimSpace(name)
}

// mergeNonEmptyAnnex merges incoming attachment keys with existing ones without
// dropping previously saved attachments when the caller submits an empty slice.
func mergeNonEmptyAnnex(existing string, incoming []string) string {
	seen := make(map[string]struct{})
	merged := make([]string, 0, len(incoming)+2)
	add := func(raw string) {
		v := strings.TrimSpace(raw)
		if v == "" {
			return
		}
		if _, exists := seen[v]; exists {
			return
		}
		seen[v] = struct{}{}
		merged = append(merged, v)
	}
	for _, item := range strings.Split(existing, ",") {
		add(item)
	}
	for _, item := range incoming {
		add(item)
	}
	return strings.Join(merged, ",")
}

// nextDispatchOrderCode 生成当日递增的极速开单流水号（D-YYYYMMDD-001），与手写单号 O-YYYYMM- 清晰隔离。
func nextDispatchOrderCode(ctx context.Context, svcCtx *svc.ServiceContext, departureTime int64) (string, error) {
	ts := departureTime
	if ts <= 0 {
		ts = time.Now().Unix()
	}
	dayPrefix := "D-" + time.Unix(ts, 0).In(outboundBeijingZone).Format("20060102") + "-"
	pattern := "^" + regexp.QuoteMeta(dayPrefix) + "[0-9]+$"
	cur, err := svcCtx.OutboundOrderModel.Find(
		ctx,
		bson.M{"code": bson.M{"$regex": primitive.Regex{Pattern: pattern}}},
		options.Find().SetProjection(bson.M{"code": 1}),
	)
	if err != nil {
		return "", err
	}
	defer cur.Close(ctx)

	maxSeq := 0
	for cur.Next(ctx) {
		var row struct {
			Code string `bson:"code"`
		}
		if err = cur.Decode(&row); err != nil {
			return "", err
		}
		suffix := strings.TrimPrefix(row.Code, dayPrefix)
		if n, convErr := strconv.Atoi(suffix); convErr == nil && n > maxSeq {
			maxSeq = n
		}
	}
	if err = cur.Err(); err != nil {
		return "", err
	}

	// 兼容检查已被删除但仍被历史报价引用的单号
	if svcCtx.MaterialQuoteModel != nil {
		qCur, qErr := svcCtx.MaterialQuoteModel.Find(
			ctx,
			bson.M{"source_order_code": bson.M{"$regex": primitive.Regex{Pattern: pattern}}},
			options.Find().SetProjection(bson.M{"source_order_code": 1}),
		)
		if qErr != nil {
			return "", qErr
		}
		defer qCur.Close(ctx)
		for qCur.Next(ctx) {
			var row struct {
				SourceOrderCode string `bson:"source_order_code"`
			}
			if qErr = qCur.Decode(&row); qErr != nil {
				return "", qErr
			}
			suffix := strings.TrimPrefix(row.SourceOrderCode, dayPrefix)
			if n, convErr := strconv.Atoi(suffix); convErr == nil && n > maxSeq {
				maxSeq = n
			}
		}
		if qErr = qCur.Err(); qErr != nil {
			return "", qErr
		}
	}

	return fmt.Sprintf("%s%03d", dayPrefix, maxSeq+1), nil
}

func buildDispatchSnapshots(materials []model.OutboundOrderMaterial) []model.OutboundDispatchSnapshot {
	out := make([]model.OutboundDispatchSnapshot, 0, len(materials))
	for _, m := range materials {
		out = append(out, model.OutboundDispatchSnapshot{
			Index:         m.Index,
			MaterialId:    m.MaterialId,
			Name:          m.Name,
			Model:         m.Model,
			Specification: m.Specification,
			Unit:          m.Unit,
			Quantity:      m.Quantity,
		})
	}
	return out
}

func toTypeDispatchSnapshots(items []model.OutboundDispatchSnapshot) []types.OutboundDispatchSnapshot {
	if len(items) == 0 {
		return nil
	}
	out := make([]types.OutboundDispatchSnapshot, 0, len(items))
	for _, item := range items {
		out = append(out, types.OutboundDispatchSnapshot{
			Index:         item.Index,
			MaterialId:    item.MaterialId,
			Name:          item.Name,
			Model:         item.Model,
			Specification: item.Specification,
			Unit:          item.Unit,
			Quantity:      item.Quantity,
		})
	}
	return out
}

// hasDispatchDiff 比较原开单快照与实际签收明细在物料种类或数量上是否发生变更。
func hasDispatchDiff(snapshots []model.OutboundDispatchSnapshot, actual []model.OutboundOrderMaterial) bool {
	if len(snapshots) != len(actual) {
		return true
	}
	planned := make(map[string]float64, len(snapshots))
	for _, s := range snapshots {
		planned[s.MaterialId] = s.Quantity
	}
	for _, a := range actual {
		qty, ok := planned[a.MaterialId]
		if !ok {
			return true
		}
		if math.Abs(qty-a.Quantity) > 1e-6 {
			return true
		}
	}
	return false
}

// upsertOutboundMaterialPrices 将大于 0 的出库单价写回客户历史价格表，复用已有价格时保留原 created_at。
func upsertOutboundMaterialPrices(ctx context.Context, svcCtx *svc.ServiceContext, customerId, customerName string, items []model.OutboundOrderMaterial) error {
	uid, uname := ctxActor(ctx)
	now := time.Now().Unix()
	for _, item := range items {
		if item.Price <= 0 {
			continue
		}
		update := bson.M{
			"$set": bson.M{
				"material":              item.MaterialId,
				"customer_id":           customerId,
				"customer_name":         customerName,
				"price":                 item.Price,
				"creator":               uid,
				"creator_name":          uname,
				"source_type":           financeCode.MaterialPriceSourceOutbound,
				"source_quote_id":       "",
				"source_delivery_id":    "",
				"source_valid":          true,
				"source_invalid_reason": "",
			},
			"$setOnInsert": bson.M{"created_at": now},
		}
		if _, err := svcCtx.MaterialPriceModel.UpdateOne(
			ctx,
			bson.M{"material": item.MaterialId, "customer_id": customerId, "price": item.Price},
			update,
			options.Update().SetUpsert(true),
		); err != nil {
			return err
		}
	}
	return nil
}

func resolveCustomerDefaultTaxModes(ctx context.Context, svcCtx *svc.ServiceContext, customerIDs []string) map[string]string {
	out := make(map[string]string, len(customerIDs))
	if svcCtx == nil || svcCtx.CustomerModel == nil || len(customerIDs) == 0 {
		return out
	}
	seen := make(map[string]struct{}, len(customerIDs))
	oids := make([]primitive.ObjectID, 0, len(customerIDs))
	for _, raw := range customerIDs {
		id := strings.TrimSpace(raw)
		if id == "" {
			continue
		}
		if _, dup := seen[id]; dup {
			continue
		}
		seen[id] = struct{}{}
		if oid, err := primitive.ObjectIDFromHex(id); err == nil && !oid.IsZero() {
			oids = append(oids, oid)
		}
	}
	if len(oids) == 0 {
		return out
	}
	cur, err := svcCtx.CustomerModel.Find(
		ctx,
		bson.M{"_id": bson.M{"$in": oids}},
		options.Find().SetProjection(bson.M{"_id": 1, "default_tax_mode": 1}),
	)
	if err != nil {
		return out
	}
	defer cur.Close(ctx)
	for cur.Next(ctx) {
		var row struct {
			Id             primitive.ObjectID `bson:"_id"`
			DefaultTaxMode string             `bson:"default_tax_mode"`
		}
		if cur.Decode(&row) == nil {
			out[row.Id.Hex()] = financeCode.EffectivePartnerDefaultTaxMode(row.DefaultTaxMode)
		}
	}
	return out
}

func toOutboundOrderItem(one model.OutboundOrder, partnerDefaultTaxMode string) types.OutboundOrderItem {
	financeStatus := financeCode.EffectiveOutboundFinanceStatus(one.FinanceStatus)
	taxMode := financeCode.EffectiveTaxMode(one.TaxMode)
	if financeStatus == financeCode.OutboundFinanceStatusPendingReview {
		// 尚未财务核价的草稿单实时跟随客户最新默认计税方式，避免上线前旧草稿遗留的 tax_included 干扰核价预选。
		taxMode = financeCode.ResolveDraftDocumentTaxMode(partnerDefaultTaxMode)
	}
	return types.OutboundOrderItem{
		Id:                one.Id.Hex(),
		Code:              one.Code,
		Status:            one.Status,
		Type:              one.Type,
		SupplierId:        one.SupplierId,
		SupplierName:      one.SupplierName,
		CustomerId:               one.CustomerId,
		CustomerName:             one.CustomerName,
		OperatingEntityId:        one.OperatingEntityId,
		OperatingEntityName:      one.OperatingEntityName,
		OperatingEntityShortName: one.OperatingEntityShortName,
		CarrierId:                one.CarrierId,
		CarrierName:       one.CarrierName,
		CarrierCost:       one.CarrierCost,
		OtherCost:         one.OtherCost,
		TotalAmount:       one.TotalAmount,
		TaxMode:               taxMode,
		PartnerDefaultTaxMode: financeCode.EffectivePartnerDefaultTaxMode(partnerDefaultTaxMode),
		TaxableAmount:         financeCode.MinorToMoney(one.TaxableAmountMinor),
		UnpricedLineCount: one.UnpricedLineCount,
		PriceStatus:       one.PriceStatus,
		ArStatus:          one.ArStatus,
		FinanceStatus:     financeStatus,
		RevisionNo:        one.RevisionNo,
		InventoryDeducted: one.InventoryDeducted,
		LockFlags:         one.LockFlags,
		LockedAt:          one.LockedAt,
		LockedBy:          one.LockedBy,
		LockRemark:        one.LockRemark,
		DeliveryChanged:   one.DeliveryChanged,
		DeliveryHasMark:   one.DeliveryHasMark,
		DeliveryRemark:    one.DeliveryRemark,
		DeliveredBy:       one.DeliveredBy,
		ApprovedAt:        one.ApprovedAt,
		ApprovedBy:        one.ApprovedBy,
		RejectReason:      one.RejectReason,
		CreatorName:       one.CreatorName,
		CreatedAt:         one.CreatedAt,
		Annex:             splitNonEmptyAnnex(one.Annex),
		Remark:            one.Remark,
		DepartureTime:     one.DepartureTime,
		ReceiptTime:       one.ReceiptTime,
		DispatchMaterials: toTypeDispatchSnapshots(one.DispatchMaterials),
		Materials:         make([]types.OutboundOrderMaterial, 0),
	}
}
