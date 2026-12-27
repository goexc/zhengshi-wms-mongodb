package receipt

import (
	customerfinance "api/internal/logic/customer/finance"
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/attachmentx"
	"api/pkg/code"
	"context"
	"errors"
	"fmt"
	"math"
	"net/http"
	"regexp"
	"strconv"
	"strings"
	"time"

	"github.com/shopspring/decimal"
	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
	"go.mongodb.org/mongo-driver/mongo/readconcern"
	"go.mongodb.org/mongo-driver/mongo/writeconcern"
)

var (
	errInboundMutationRejected = errors.New("inbound mutation rejected")
	inboundBeijingZone         = time.FixedZone("CST", 8*3600)
	validCarrierStatuses       = map[string]struct{}{"活跃": {}, "审核通过": {}, "活动": {}}
)

func ctxActor(ctx context.Context) (string, string) {
	uid, _ := ctx.Value("uid").(string)
	name, _ := ctx.Value("name").(string)
	return strings.TrimSpace(uid), strings.TrimSpace(name)
}

func runInboundMutation(ctx context.Context, svcCtx *svc.ServiceContext, apply func(context.Context) (*types.BaseResponse, error)) (*types.BaseResponse, error) {
	session, err := svcCtx.DBClient.StartSession()
	if err != nil {
		logx.WithContext(ctx).Errorf("start inbound mutation: %v", err)
		return &types.BaseResponse{Code: http.StatusInternalServerError, Msg: "创建入库事务失败"}, nil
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
			return nil, errInboundMutationRejected
		}
		return nil, nil
	}, txnOpts)
	if errors.Is(err, errInboundMutationRejected) && response != nil {
		return response, nil
	}
	if err != nil {
		logx.WithContext(ctx).Errorf("commit inbound mutation: %v", err)
		return &types.BaseResponse{Code: http.StatusInternalServerError, Msg: "入库操作未确认完成，请刷新单据后重试"}, nil
	}
	return response, nil
}

func runInboundCreateMutation(ctx context.Context, svcCtx *svc.ServiceContext, apply func(context.Context) (*types.InboundReceiptCreateResponse, error)) (*types.InboundReceiptCreateResponse, error) {
	session, err := svcCtx.DBClient.StartSession()
	if err != nil {
		logx.WithContext(ctx).Errorf("start inbound create mutation: %v", err)
		return &types.InboundReceiptCreateResponse{Code: http.StatusInternalServerError, Msg: "创建入库事务失败"}, nil
	}
	defer session.EndSession(ctx)

	txnOpts := options.Transaction().
		SetReadConcern(readconcern.Snapshot()).
		SetWriteConcern(writeconcern.Majority())

	var response *types.InboundReceiptCreateResponse
	_, err = session.WithTransaction(ctx, func(sc mongo.SessionContext) (interface{}, error) {
		var applyErr error
		response, applyErr = apply(sc)
		if applyErr != nil {
			return nil, applyErr
		}
		if response == nil || response.Code != http.StatusOK {
			return nil, errInboundMutationRejected
		}
		return nil, nil
	}, txnOpts)
	if errors.Is(err, errInboundMutationRejected) && response != nil {
		return response, nil
	}
	if err != nil {
		logx.WithContext(ctx).Errorf("commit inbound create mutation: %v", err)
		return &types.InboundReceiptCreateResponse{Code: http.StatusInternalServerError, Msg: "入库操作未确认完成，请刷新单据后重试"}, nil
	}
	return response, nil
}

func inboundStateFilter(id primitive.ObjectID, status string, revisionNo int64) bson.M {
	filter := bson.M{
		"_id":    id,
		"status": status,
	}
	if revisionNo == 0 {
		filter["$or"] = bson.A{
			bson.M{"revision_no": 0},
			bson.M{"revision_no": bson.M{"$exists": false}},
		}
	} else {
		filter["revision_no"] = revisionNo
	}
	return filter
}

func inboundReceiptCodePrefixAt(receivingDate, fallbackNow int64) string {
	ts := receivingDate
	if ts <= 0 {
		ts = fallbackNow
	}
	return "I-" + time.Unix(ts, 0).In(inboundBeijingZone).Format("0601") + "-"
}

func parseInboundReceiptSeq(prefix, receiptCode string) (int, bool) {
	if !strings.HasPrefix(receiptCode, prefix) {
		return 0, false
	}
	suffix := strings.TrimPrefix(receiptCode, prefix)
	if suffix == "" {
		return 0, false
	}
	for i := 0; i < len(suffix); i++ {
		if suffix[i] < '0' || suffix[i] > '9' {
			return 0, false
		}
	}
	n, err := strconv.Atoi(suffix)
	if err != nil || n <= 0 {
		return 0, false
	}
	return n, true
}

func formatInboundReceiptCode(prefix string, seq int) string {
	return fmt.Sprintf("%s%03d", prefix, seq)
}

func nextInboundReceiptCodeFromExisting(prefix string, existingCodes []string) string {
	maxSeq := 0
	for _, receiptCode := range existingCodes {
		if n, ok := parseInboundReceiptSeq(prefix, receiptCode); ok && n > maxSeq {
			maxSeq = n
		}
	}
	return formatInboundReceiptCode(prefix, maxSeq+1)
}

// nextInboundReceiptCode 生成按月递增的入库单号（I-YYMM-001，如 I-2612-001），
// 按入库日期所在北京时间自然月顺排，天然与历史 I-YYYYMMDD-001 / 时间戳单号隔离。
func nextInboundReceiptCode(ctx context.Context, svcCtx *svc.ServiceContext, receivingDate int64) (string, error) {
	monthPrefix := inboundReceiptCodePrefixAt(receivingDate, time.Now().Unix())
	pattern := "^" + regexp.QuoteMeta(monthPrefix) + "[0-9]+$"
	cur, err := svcCtx.InboundReceiptModel.Find(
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
		if n, ok := parseInboundReceiptSeq(monthPrefix, row.Code); ok && n > maxSeq {
			maxSeq = n
		}
	}
	if err = cur.Err(); err != nil {
		return "", err
	}
	return formatInboundReceiptCode(monthPrefix, maxSeq+1), nil
}

func mergeAnnexSlice(existing, incoming []string) []string {
	seen := make(map[string]struct{}, len(existing)+len(incoming))
	out := make([]string, 0, len(existing)+len(incoming))
	add := func(raw string) {
		v := strings.TrimSpace(raw)
		if v == "" {
			return
		}
		if _, exists := seen[v]; exists {
			return
		}
		seen[v] = struct{}{}
		out = append(out, v)
	}
	for _, s := range existing {
		add(s)
	}
	for _, s := range incoming {
		add(s)
	}
	return out
}

func validateAnnexSlice(raw []string) ([]string, error) {
	if len(raw) == 0 {
		return []string{}, nil
	}
	cleaned, err := attachmentx.ValidateReferences(raw)
	if err != nil {
		return nil, err
	}
	return cleaned, nil
}

type resolvedPartner struct {
	SupplierId        string
	SupplierName      string
	CustomerId        string
	CustomerName      string
	DefaultTaxMode    string
	OperatingEntityId string
}

func resolveInboundPartner(ctx context.Context, svcCtx *svc.ServiceContext, receiptType, supplierIDRaw, customerIDRaw string) (resolvedPartner, int, string, error) {
	var out resolvedPartner
	switch code.InboundTypeCodeFromLabel(receiptType) {
	case code.InboundTypeCodePurchase, code.InboundTypeCodeOutsourcing:
		sid := strings.TrimSpace(supplierIDRaw)
		if sid == "" {
			return out, http.StatusBadRequest, "请选择供应商", nil
		}
		oid, err := primitive.ObjectIDFromHex(sid)
		if err != nil || oid.IsZero() {
			return out, http.StatusBadRequest, "供应商参数错误", nil
		}
		var supplier model.Supplier
		err = svcCtx.SupplierModel.FindOne(ctx, bson.M{"_id": oid, "status": bson.M{"$ne": "删除"}}).Decode(&supplier)
		if err != nil {
			if errors.Is(err, mongo.ErrNoDocuments) {
				return out, http.StatusBadRequest, "供应商不存在", nil
			}
			return out, http.StatusInternalServerError, "", err
		}
		out.SupplierId = supplier.Id.Hex()
		out.SupplierName = supplier.Name
		out.DefaultTaxMode = code.EffectivePartnerDefaultTaxMode(supplier.DefaultTaxMode)
		out.OperatingEntityId = strings.TrimSpace(supplier.OperatingEntityId)
		return out, http.StatusOK, "", nil
	case code.InboundTypeCodeReturn:
		cid := strings.TrimSpace(customerIDRaw)
		if cid == "" {
			return out, http.StatusBadRequest, "请选择客户", nil
		}
		oid, err := primitive.ObjectIDFromHex(cid)
		if err != nil || oid.IsZero() {
			return out, http.StatusBadRequest, "客户参数错误", nil
		}
		var customer model.Customer
		err = svcCtx.CustomerModel.FindOne(ctx, bson.M{
			"_id":        oid,
			"is_deleted": bson.M{"$ne": true},
			"status":     bson.M{"$ne": "删除"},
		}).Decode(&customer)
		if err != nil {
			if errors.Is(err, mongo.ErrNoDocuments) {
				return out, http.StatusBadRequest, "客户不存在", nil
			}
			return out, http.StatusInternalServerError, "", err
		}
		out.CustomerId = customer.Id.Hex()
		out.CustomerName = customer.Name
		out.DefaultTaxMode = code.EffectivePartnerDefaultTaxMode(customer.DefaultTaxMode)
		out.OperatingEntityId = strings.TrimSpace(customer.OperatingEntityId)
		return out, http.StatusOK, "", nil
	default:
		return out, http.StatusBadRequest, "入库类型仅支持采购入库、外协入库、退货入库", nil
	}
}

func resolveOptionalCarrier(ctx context.Context, svcCtx *svc.ServiceContext, carrierIDRaw string) (string, string, int, string, error) {
	cid := strings.TrimSpace(carrierIDRaw)
	if cid == "" {
		return "", "", http.StatusOK, "", nil
	}
	oid, err := primitive.ObjectIDFromHex(cid)
	if err != nil || oid.IsZero() {
		return "", "", http.StatusBadRequest, "承运商参数错误", nil
	}
	var carrier model.Carrier
	err = svcCtx.CarrierModel.FindOne(ctx, bson.M{"_id": oid, "status": bson.M{"$ne": "删除"}}).Decode(&carrier)
	if err != nil {
		if errors.Is(err, mongo.ErrNoDocuments) {
			return "", "", http.StatusBadRequest, "承运商不存在", nil
		}
		return "", "", http.StatusInternalServerError, "", err
	}
	if _, ok := validCarrierStatuses[carrier.Status]; !ok {
		return "", "", http.StatusBadRequest, fmt.Sprintf("[%s]的承运商不可用", carrier.Status), nil
	}
	return carrier.Id.Hex(), carrier.Name, http.StatusOK, "", nil
}

func fetchMaterialsMap(ctx context.Context, svcCtx *svc.ServiceContext, materialIDs []string) (map[string]model.Material, int, string, error) {
	seen := make(map[string]struct{}, len(materialIDs))
	oids := make([]primitive.ObjectID, 0, len(materialIDs))
	for _, raw := range materialIDs {
		mid := strings.TrimSpace(raw)
		oid, err := primitive.ObjectIDFromHex(mid)
		if err != nil || oid.IsZero() {
			return nil, http.StatusBadRequest, "物料参数错误", nil
		}
		if _, dup := seen[mid]; dup {
			return nil, http.StatusBadRequest, "同一入库单不能重复添加相同物料", nil
		}
		seen[mid] = struct{}{}
		oids = append(oids, oid)
	}
	cur, err := svcCtx.MaterialModel.Find(ctx, bson.M{"_id": bson.M{"$in": oids}})
	if err != nil {
		return nil, http.StatusInternalServerError, "", err
	}
	defer cur.Close(ctx)
	var rows []model.Material
	if err = cur.All(ctx, &rows); err != nil {
		return nil, http.StatusInternalServerError, "", err
	}
	if len(rows) != len(oids) {
		return nil, http.StatusBadRequest, "部分物料不存在", nil
	}
	m := make(map[string]model.Material, len(rows))
	for _, row := range rows {
		m[row.Id.Hex()] = row
	}
	return m, http.StatusOK, "", nil
}

type pricedBuildResult struct {
	Materials          []model.InboundMaterial
	TotalAmount        float64
	TaxableAmountMinor int64
	UnpricedLineCount  int
	PriceStatus        string
}

func buildPricedInboundMaterials(
	receiptType string,
	headerTaxMode string,
	reqLines []types.InboundPricedMaterial,
	matMap map[string]model.Material,
) (pricedBuildResult, string) {
	isReturn := code.IsCustomerReturnInboundType(receiptType)
	totalDec := decimal.Zero
	var taxableMinor int64
	unpricedCount := 0
	materials := make([]model.InboundMaterial, 0, len(reqLines))

	for idx, line := range reqLines {
		if line.Quantity <= 0 || math.IsNaN(line.Quantity) || math.IsInf(line.Quantity, 0) {
			return pricedBuildResult{}, "物料数量必须大于 0"
		}
		if line.Price < 0 || math.IsNaN(line.Price) || math.IsInf(line.Price, 0) {
			return pricedBuildResult{}, "物料单价不能小于 0"
		}
		mid := strings.TrimSpace(line.MaterialId)
		m := matMap[mid]
		lineTaxMode := headerTaxMode
		if strings.TrimSpace(line.TaxMode) != "" {
			norm, ok := code.ParseExplicitTaxMode(line.TaxMode)
			if !ok {
				return pricedBuildResult{}, "物料计税方式不合法"
			}
			lineTaxMode = norm
		}
		if line.Price <= 0 {
			unpricedCount++
		}
		lineAmt := decimal.NewFromFloat(line.Quantity).Mul(decimal.NewFromFloat(line.Price))
		billable := code.BillableLineAmountMinor(lineTaxMode, line.Quantity, line.Price)
		if isReturn {
			totalDec = totalDec.Sub(lineAmt)
			billable = -billable
		} else {
			totalDec = totalDec.Add(lineAmt)
		}
		taxableMinor += billable
		materials = append(materials, model.InboundMaterial{
			Id:                  mid,
			Index:               idx + 1,
			Price:               line.Price,
			TaxMode:             lineTaxMode,
			BillableAmountMinor: billable,
			Name:                m.Name,
			Model:               m.Model,
			Specification:       m.Specification,
			EstimatedQuantity:   line.Quantity,
			ActualQuantity:      line.Quantity,
			Unit:                m.Unit,
			Status:              code.InboundStatusReceived,
		})
	}

	return pricedBuildResult{
		Materials:          materials,
		TotalAmount:        totalDec.Round(4).InexactFloat64(),
		TaxableAmountMinor: taxableMinor,
		UnpricedLineCount:  unpricedCount,
		PriceStatus:        code.ComputeInboundPriceStatus(len(materials), unpricedCount),
	}, ""
}

func selectSupplierReceiptTransactions(ctx context.Context, svcCtx *svc.ServiceContext, receipt model.InboundReceipt) ([]model.PartnerTransaction, error) {
	if strings.TrimSpace(receipt.SupplierId) == "" || svcCtx.SupplierTransactionModel == nil {
		return nil, nil
	}
	cur, err := svcCtx.SupplierTransactionModel.Find(ctx, bson.M{
		"partner_id":  receipt.SupplierId,
		"source_type": code.PartnerSourceTypeInboundReceipt,
		"source_id":   receipt.Id.Hex(),
		"transaction_type": bson.M{
			"$in": bson.A{code.PartnerTxTypePurchaseAP, code.PartnerTxTypeAPAdjustment},
		},
	})
	if err != nil {
		return nil, err
	}
	defer cur.Close(ctx)
	var rows []model.PartnerTransaction
	if err = cur.All(ctx, &rows); err != nil {
		return nil, err
	}
	return rows, nil
}

func selectCustomerReturnTransactions(ctx context.Context, svcCtx *svc.ServiceContext, receipt model.InboundReceipt) ([]model.CustomerTransaction, error) {
	if strings.TrimSpace(receipt.CustomerId) == "" || svcCtx.CustomerTransactionModel == nil {
		return nil, nil
	}
	cur, err := svcCtx.CustomerTransactionModel.Find(ctx, bson.M{
		"customer_id": receipt.CustomerId,
		"source_type": code.SourceTypeInboundReturn,
		"source_id":   receipt.Id.Hex(),
		"transaction_type": bson.M{
			"$in": bson.A{code.TransactionTypeReturnCredit, code.TransactionTypeARAdjustment},
		},
	})
	if err != nil {
		return nil, err
	}
	defer cur.Close(ctx)
	var rows []model.CustomerTransaction
	if err = cur.All(ctx, &rows); err != nil {
		return nil, err
	}
	return rows, nil
}

// removeReceiptLedgerInSession 在事务内删除本入库单产生的应付/退货冲减流水并重建对应往来单位余额。
// 绝不会删除手工付款/回款、期初余额或手工调账流水。
func removeReceiptLedgerInSession(ctx context.Context, svcCtx *svc.ServiceContext, receipt model.InboundReceipt) error {
	if code.IsSupplierPayableInboundType(receipt.Type) && strings.TrimSpace(receipt.SupplierId) != "" {
		rows, err := selectSupplierReceiptTransactions(ctx, svcCtx, receipt)
		if err != nil {
			return err
		}
		if len(rows) == 0 {
			return nil
		}
		ids := make([]primitive.ObjectID, 0, len(rows))
		for _, r := range rows {
			ids = append(ids, r.Id)
		}
		if _, err = svcCtx.SupplierTransactionModel.DeleteMany(ctx, bson.M{"_id": bson.M{"$in": ids}}); err != nil {
			return err
		}
		oid, err := primitive.ObjectIDFromHex(receipt.SupplierId)
		if err != nil {
			return err
		}
		if _, _, err = customerfinance.RebuildPartnerBalanceInSession(ctx, customerfinance.SupplierLedgerSpec(svcCtx), oid); err != nil {
			return err
		}
		return nil
	}
	if code.IsCustomerReturnInboundType(receipt.Type) && strings.TrimSpace(receipt.CustomerId) != "" {
		rows, err := selectCustomerReturnTransactions(ctx, svcCtx, receipt)
		if err != nil {
			return err
		}
		if len(rows) == 0 {
			return nil
		}
		ids := make([]primitive.ObjectID, 0, len(rows))
		for _, r := range rows {
			ids = append(ids, r.Id)
		}
		if _, err = svcCtx.CustomerTransactionModel.DeleteMany(ctx, bson.M{"_id": bson.M{"$in": ids}}); err != nil {
			return err
		}
		oid, err := primitive.ObjectIDFromHex(receipt.CustomerId)
		if err != nil {
			return err
		}
		if err = customerfinance.RebuildCustomerBalance(ctx, svcCtx, oid); err != nil {
			return err
		}
		return nil
	}
	return nil
}

// syncInboundLedgerInSession 根据核价/调价/修正后的入库单金额，在同一事务内原子写入首笔或调差流水。
// 采购/外协入库 -> supplier_transaction（仅计实收物料总金额，不含第三方运费/杂费）；
// 退货入库 -> customer_transaction（return_credit / ar_adjustment）。
func syncInboundLedgerInSession(ctx context.Context, svcCtx *svc.ServiceContext, receipt model.InboundReceipt, nextRevision int64, reason string) (string, error) {
	now := time.Now().Unix()
	uid, uname := ctxActor(ctx)
	bizTime := receipt.ReceivingDate
	if bizTime <= 0 {
		bizTime = now
	}

	if code.IsSupplierPayableInboundType(receipt.Type) {
		if strings.TrimSpace(receipt.SupplierId) == "" {
			return code.InboundLedgerStatusNotApplicable, nil
		}
		existing, err := selectSupplierReceiptTransactions(ctx, svcCtx, receipt)
		if err != nil {
			return "", err
		}
		postedNet := decimal.Zero
		for _, r := range existing {
			postedNet = postedNet.Add(customerfinance.PartnerTransactionNet(r))
		}
		target := decimal.NewFromFloat(receipt.TotalAmount).Round(4)
		spec := customerfinance.SupplierLedgerSpec(svcCtx)

		if len(existing) == 0 {
			if receipt.PriceStatus != code.OutboundPriceStatusFullyPriced || !target.IsPositive() {
				return code.InboundLedgerStatusPending, nil
			}
			remark := fmt.Sprintf("%s单:%s", receipt.Type, receipt.Code)
			if _, err = customerfinance.PostPartnerTransactionInSession(ctx, spec, customerfinance.PartnerPostInput{
				PartnerId:       receipt.SupplierId,
				TransactionType: code.PartnerTxTypePurchaseAP,
				Direction:       code.PartnerDirectionPayableIncrease,
				IdempotencyKey:  code.IdempotencyKey(code.PartnerTxTypePurchaseAP, receipt.Id.Hex(), receipt.SupplierId),
				Amount:          target.InexactFloat64(),
				Time:            bizTime,
				SourceType:      code.PartnerSourceTypeInboundReceipt,
				SourceId:        receipt.Id.Hex(),
				SourceCode:      receipt.Code,
				Remark:          remark,
			}); err != nil {
				return "", err
			}
			return code.InboundLedgerStatusPosted, nil
		}

		delta := target.Sub(postedNet).Round(4)
		if delta.IsZero() {
			if strings.TrimSpace(receipt.LedgerStatus) != "" {
				return receipt.LedgerStatus, nil
			}
			return code.InboundLedgerStatusPosted, nil
		}
		dir := code.PartnerDirectionPayableIncrease
		if delta.IsNegative() {
			dir = code.PartnerDirectionPayableDecrease
		}
		remark := fmt.Sprintf("%s单[%s]核价调差", receipt.Type, receipt.Code)
		if strings.TrimSpace(reason) != "" {
			remark = fmt.Sprintf("%s：%s", remark, strings.TrimSpace(reason))
		}
		if _, err = customerfinance.PostPartnerTransactionInSession(ctx, spec, customerfinance.PartnerPostInput{
			PartnerId:       receipt.SupplierId,
			TransactionType: code.PartnerTxTypeAPAdjustment,
			Direction:       dir,
			IdempotencyKey:  code.IdempotencyKey(code.PartnerTxTypeAPAdjustment, receipt.Id.Hex(), receipt.SupplierId, fmt.Sprintf("r%d", nextRevision)),
			Amount:          delta.Abs().InexactFloat64(),
			Time:            now,
			SourceType:      code.PartnerSourceTypeInboundReceipt,
			SourceId:        receipt.Id.Hex(),
			SourceCode:      receipt.Code,
			Remark:          remark,
		}); err != nil {
			return "", err
		}
		return code.InboundLedgerStatusAdjusted, nil
	}

	if code.IsCustomerReturnInboundType(receipt.Type) {
		if strings.TrimSpace(receipt.CustomerId) == "" {
			return code.InboundLedgerStatusNotApplicable, nil
		}
		existing, err := selectCustomerReturnTransactions(ctx, svcCtx, receipt)
		if err != nil {
			return "", err
		}
		postedCredit := decimal.Zero
		for _, r := range existing {
			net, netErr := customerfinance.TransactionNet(r)
			if netErr != nil {
				return "", netErr
			}
			// 退货冲减使净应收减少，故冲减额为 -net
			postedCredit = postedCredit.Sub(net)
		}
		targetCredit := decimal.NewFromFloat(receipt.TotalAmount).Abs().Round(4)

		if len(existing) == 0 {
			if receipt.PriceStatus != code.OutboundPriceStatusFullyPriced || !targetCredit.IsPositive() {
				return code.InboundLedgerStatusPending, nil
			}
			if _, err = customerfinance.PostTransaction(ctx, svcCtx, customerfinance.PostTransactionRequest{
				TransactionType: code.TransactionTypeReturnCredit,
				Status:          code.TransactionStatusConfirmed,
				Code:            code.NextCustomerTransactionCode(),
				OrderCode:       receipt.Code,
				SourceType:      code.SourceTypeInboundReturn,
				SourceId:        receipt.Id.Hex(),
				SourceCode:      receipt.Code,
				IdempotencyKey:  code.IdempotencyKey(code.TransactionTypeReturnCredit, receipt.Id.Hex(), receipt.CustomerId),
				CustomerId:      receipt.CustomerId,
				CustomerName:    receipt.CustomerName,
				Amount:          targetCredit.InexactFloat64(),
				Remark:          fmt.Sprintf("退货入库单:%s", receipt.Code),
				Time:            bizTime,
				Creator:         uid,
				CreatorName:     uname,
				CreatedAt:       now,
			}); err != nil {
				return "", err
			}
			return code.InboundLedgerStatusPosted, nil
		}

		delta := targetCredit.Sub(postedCredit).Round(4)
		if delta.IsZero() {
			if strings.TrimSpace(receipt.LedgerStatus) != "" {
				return receipt.LedgerStatus, nil
			}
			return code.InboundLedgerStatusPosted, nil
		}
		// 退货冲减额增加 -> 客户应收减少；退货冲减额减少 -> 客户应收增加
		dir := code.TransactionDirectionDecrease
		if delta.IsNegative() {
			dir = code.TransactionDirectionIncrease
		}
		remark := fmt.Sprintf("退货入库单[%s]核价调差", receipt.Code)
		if strings.TrimSpace(reason) != "" {
			remark = fmt.Sprintf("%s：%s", remark, strings.TrimSpace(reason))
		}
		if _, err = customerfinance.PostTransaction(ctx, svcCtx, customerfinance.PostTransactionRequest{
			TransactionType: code.TransactionTypeARAdjustment,
			Direction:       dir,
			Status:          code.TransactionStatusConfirmed,
			Code:            code.NextCustomerTransactionCode(),
			OrderCode:       receipt.Code,
			SourceType:      code.SourceTypeInboundReturn,
			SourceId:        receipt.Id.Hex(),
			SourceCode:      receipt.Code,
			IdempotencyKey:  code.IdempotencyKey(code.TransactionTypeARAdjustment, receipt.Id.Hex(), receipt.CustomerId, fmt.Sprintf("r%d", nextRevision)),
			CustomerId:      receipt.CustomerId,
			CustomerName:    receipt.CustomerName,
			Amount:          delta.Abs().InexactFloat64(),
			Remark:          remark,
			Time:            now,
			Creator:         uid,
			CreatorName:     uname,
			CreatedAt:       now,
		}); err != nil {
			return "", err
		}
		return code.InboundLedgerStatusAdjusted, nil
	}

	return code.InboundLedgerStatusNotApplicable, nil
}
