package finance

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	financeCode "api/pkg/code"
	"context"
	"crypto/sha256"
	"encoding/hex"
	"errors"
	"fmt"
	"math"
	"net/http"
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

type PartnerLedgerSpec struct {
	Kind       string
	Label      string
	PartnerCol *mongo.Collection
	TxCol      *mongo.Collection
}

type PartnerPostInput struct {
	PartnerId       string
	TransactionType string
	Direction       string
	IdempotencyKey  string
	Amount          float64
	Time            int64
	SourceType      string
	SourceId        string
	SourceCode      string
	Annex           []string
	Remark          string
}

type PartnerPostInSessionResult struct {
	Transaction model.PartnerTransaction
	Inserted    bool
	Payable     float64
	Prepaid     float64
}

type partnerDocSnapshot struct {
	Id              primitive.ObjectID `bson:"_id"`
	Name            string             `bson:"name"`
	Status          string             `bson:"status"`
	PayableBalance  float64            `bson:"payable_balance"`
	PrepaidBalance  float64            `bson:"prepaid_balance"`
	BalanceRevision int64              `bson:"balance_revision"`
}

func SupplierLedgerSpec(s *svc.ServiceContext) PartnerLedgerSpec {
	return PartnerLedgerSpec{
		Kind:       financeCode.PartnerKindSupplier,
		Label:      "供应商",
		PartnerCol: s.SupplierModel,
		TxCol:      s.SupplierTransactionModel,
	}
}

func BuildPartnerRequestHash(kind string, in PartnerPostInput, direction string) string {
	annex := normalizeAnnexList(in.Annex)
	raw := strings.Join([]string{
		strings.TrimSpace(kind),
		strings.TrimSpace(in.PartnerId),
		strings.TrimSpace(in.TransactionType),
		strings.TrimSpace(direction),
		decimal.NewFromFloat(in.Amount).Round(4).StringFixed(4),
		fmt.Sprintf("%d", in.Time),
		strings.TrimSpace(in.SourceCode),
		strings.TrimSpace(in.Remark),
		strings.Join(annex, ","),
	}, "|")
	sum := sha256.Sum256([]byte(raw))
	return hex.EncodeToString(sum[:])
}

func normalizeAnnexList(items []string) []string {
	out := make([]string, 0, len(items))
	for _, item := range items {
		if trimmed := strings.TrimSpace(item); trimmed != "" {
			out = append(out, trimmed)
		}
	}
	return out
}

// PartnerTransactionNet 计算单条往来流水对应付净额的带符号贡献。
func PartnerTransactionNet(row model.PartnerTransaction) decimal.Decimal {
	status := strings.TrimSpace(row.Status)
	if status != "" && status != financeCode.PartnerTxStatusConfirmed {
		return decimal.Zero
	}
	amt := decimal.NewFromFloat(row.Amount)
	switch strings.TrimSpace(row.Direction) {
	case financeCode.PartnerDirectionPayableIncrease:
		return amt
	case financeCode.PartnerDirectionPayableDecrease:
		return amt.Neg()
	default:
		return decimal.Zero
	}
}

// ComputePartnerBalances 根据有效财务流水精确汇总应付余额与预付/抵扣余额。
func ComputePartnerBalances(rows []model.PartnerTransaction) (payable float64, prepaid float64) {
	net := decimal.Zero
	for _, row := range rows {
		net = net.Add(PartnerTransactionNet(row))
	}
	net = net.Round(4)
	if net.IsPositive() {
		return net.InexactFloat64(), 0
	}
	if net.IsNegative() {
		return 0, net.Abs().InexactFloat64()
	}
	return 0, 0
}

// RebuildPartnerBalanceInSession 在调用方事务上下文内重新汇总伙伴有效流水并带乐观锁写回余额缓存。
func RebuildPartnerBalanceInSession(ctx context.Context, spec PartnerLedgerSpec, partnerOID primitive.ObjectID) (payable float64, prepaid float64, err error) {
	var partner partnerDocSnapshot
	if findErr := spec.PartnerCol.FindOne(ctx, bson.M{"_id": partnerOID, "status": bson.M{"$ne": "删除"}}).Decode(&partner); findErr != nil {
		if errors.Is(findErr, mongo.ErrNoDocuments) {
			return 0, 0, &BusinessError{Message: spec.Label + "不存在"}
		}
		return 0, 0, findErr
	}

	txCur, curErr := spec.TxCol.Find(ctx, bson.M{"partner_id": partnerOID.Hex()})
	if curErr != nil {
		return 0, 0, curErr
	}
	defer txCur.Close(ctx)

	var allRows []model.PartnerTransaction
	if decErr := txCur.All(ctx, &allRows); decErr != nil {
		return 0, 0, decErr
	}
	payable, prepaid = ComputePartnerBalances(allRows)

	now := time.Now().Unix()
	revFilter := bson.M{"_id": partnerOID}
	if partner.BalanceRevision == 0 {
		revFilter["$or"] = bson.A{
			bson.M{"balance_revision": bson.M{"$exists": false}},
			bson.M{"balance_revision": int64(0)},
		}
	} else {
		revFilter["balance_revision"] = partner.BalanceRevision
	}
	updRes, updErr := spec.PartnerCol.UpdateOne(ctx, revFilter, bson.M{
		"$set": bson.M{
			"payable_balance": payable,
			"prepaid_balance": prepaid,
			"updated_at":      now,
		},
		"$inc": bson.M{"balance_revision": int64(1)},
	})
	if updErr != nil {
		return 0, 0, updErr
	}
	if updRes.MatchedCount != 1 {
		return 0, 0, &BusinessError{Message: spec.Label + "余额发生并发变更，请刷新后重试"}
	}
	return payable, prepaid, nil
}

// PostPartnerTransactionInSession 在调用方已开启的 MongoDB 事务会话内写入一条往来流水并重建伙伴余额。
// 供入库核价/调价/修正等业务单据在单事务内原子记账，也被手工记账入口复用。
func PostPartnerTransactionInSession(ctx context.Context, spec PartnerLedgerSpec, in PartnerPostInput) (*PartnerPostInSessionResult, error) {
	if math.IsNaN(in.Amount) || math.IsInf(in.Amount, 0) || in.Amount <= 0 {
		return nil, &BusinessError{Message: "交易金额必须大于 0"}
	}
	partnerOID, err := primitive.ObjectIDFromHex(strings.TrimSpace(in.PartnerId))
	if err != nil {
		return nil, &BusinessError{Message: spec.Label + "不存在"}
	}
	direction, ok := financeCode.ResolvePartnerTransactionDirection(in.TransactionType, in.Direction)
	if !ok {
		return nil, &BusinessError{Message: "请选择有效的交易类型和余额方向"}
	}

	var partner partnerDocSnapshot
	if findErr := spec.PartnerCol.FindOne(ctx, bson.M{"_id": partnerOID, "status": bson.M{"$ne": "删除"}}).Decode(&partner); findErr != nil {
		if errors.Is(findErr, mongo.ErrNoDocuments) {
			return nil, &BusinessError{Message: spec.Label + "不存在"}
		}
		return nil, findErr
	}

	reqHash := BuildPartnerRequestHash(spec.Kind, in, direction)
	idemKey := strings.TrimSpace(in.IdempotencyKey)
	if idemKey == "" {
		idemKey = fmt.Sprintf("partner:%s:%s:%s", spec.Kind, partnerOID.Hex(), primitive.NewObjectID().Hex())
	}

	// 幂等检查：先查后写避免事务内触发唯一索引错误中止整个事务
	var existing model.PartnerTransaction
	if findErr := spec.TxCol.FindOne(ctx, bson.M{"idempotency_key": idemKey}).Decode(&existing); findErr == nil {
		if existing.RequestHash != "" && existing.RequestHash != reqHash {
			return nil, &BusinessError{Message: "该幂等键已被不同内容的流水占用，请刷新后重新录入"}
		}
		return &PartnerPostInSessionResult{
			Transaction: existing,
			Inserted:    false,
			Payable:     partner.PayableBalance,
			Prepaid:     partner.PrepaidBalance,
		}, nil
	} else if !errors.Is(findErr, mongo.ErrNoDocuments) {
		return nil, findErr
	}

	uid, _ := ctx.Value("uid").(string)
	uname, _ := ctx.Value("name").(string)
	annex := strings.Join(normalizeAnnexList(in.Annex), ",")
	amountRounded := decimal.NewFromFloat(in.Amount).Round(4).InexactFloat64()
	sourceType := strings.TrimSpace(in.SourceType)
	if sourceType == "" {
		sourceType = financeCode.PartnerSourceTypeManual
	}
	now := time.Now().Unix()
	bizTime := in.Time
	if bizTime <= 0 {
		bizTime = now
	}

	doc := model.PartnerTransaction{
		Id:              primitive.NewObjectID(),
		PartnerType:     spec.Kind,
		PartnerId:       partnerOID.Hex(),
		PartnerName:     partner.Name,
		Type:            financeCode.PartnerTransactionLabel(in.TransactionType),
		TransactionType: strings.TrimSpace(in.TransactionType),
		Direction:       direction,
		Status:          financeCode.PartnerTxStatusConfirmed,
		Code:            financeCode.NextPartnerTransactionCode(spec.Kind),
		SourceType:      sourceType,
		SourceId:        strings.TrimSpace(in.SourceId),
		SourceCode:      strings.TrimSpace(in.SourceCode),
		IdempotencyKey:  idemKey,
		RequestHash:     reqHash,
		Amount:          amountRounded,
		Annex:           annex,
		Remark:          strings.TrimSpace(in.Remark),
		Time:            bizTime,
		Creator:         uid,
		CreatorName:     uname,
		CreatedAt:       now,
		UpdatedAt:       now,
	}
	if _, insErr := spec.TxCol.InsertOne(ctx, &doc); insErr != nil {
		return nil, insErr
	}

	payable, prepaid, rebErr := RebuildPartnerBalanceInSession(ctx, spec, partnerOID)
	if rebErr != nil {
		return nil, rebErr
	}

	return &PartnerPostInSessionResult{
		Transaction: doc,
		Inserted:    true,
		Payable:     payable,
		Prepaid:     prepaid,
	}, nil
}

func PaginatePartnerTransactions(ctx context.Context, spec PartnerLedgerSpec, partnerIdHex string, page, size int64) (*types.PartnerTransactionsResponse, error) {
	resp := &types.PartnerTransactionsResponse{Code: http.StatusBadRequest}
	partnerOID, err := primitive.ObjectIDFromHex(strings.TrimSpace(partnerIdHex))
	if err != nil {
		resp.Msg = spec.Label + "不存在"
		return resp, nil
	}

	var partner partnerDocSnapshot
	err = spec.PartnerCol.FindOne(ctx, bson.M{"_id": partnerOID, "status": bson.M{"$ne": "删除"}}).Decode(&partner)
	if err != nil {
		if errors.Is(err, mongo.ErrNoDocuments) {
			resp.Code = http.StatusNotFound
			resp.Msg = spec.Label + "不存在"
			return resp, nil
		}
		logx.WithContext(ctx).Errorf("查询%s失败: %v", spec.Label, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	filter := bson.M{"partner_id": partnerOID.Hex()}
	total, err := spec.TxCol.CountDocuments(ctx, filter)
	if err != nil {
		logx.WithContext(ctx).Errorf("统计%s流水总数失败: %v", spec.Label, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	opt := options.Find().
		SetSort(bson.D{{Key: "time", Value: -1}, {Key: "_id", Value: -1}}).
		SetSkip((page - 1) * size).
		SetLimit(size)
	cur, err := spec.TxCol.Find(ctx, filter, opt)
	if err != nil {
		logx.WithContext(ctx).Errorf("查询%s流水失败: %v", spec.Label, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	defer cur.Close(ctx)

	var docs []model.PartnerTransaction
	if err = cur.All(ctx, &docs); err != nil {
		logx.WithContext(ctx).Errorf("解析%s流水失败: %v", spec.Label, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	list := make([]types.PartnerTransaction, 0, len(docs))
	for _, doc := range docs {
		list = append(list, types.PartnerTransaction{
			Id:              doc.Id.Hex(),
			Code:            doc.Code,
			PartnerId:       doc.PartnerId,
			PartnerName:     doc.PartnerName,
			Type:            doc.Type,
			TransactionType: doc.TransactionType,
			Direction:       doc.Direction,
			Status:          doc.Status,
			SourceType:      doc.SourceType,
			SourceId:        doc.SourceId,
			SourceCode:      doc.SourceCode,
			Time:            doc.Time,
			Amount:          doc.Amount,
			Remark:          doc.Remark,
			Annex:           doc.Annex,
			CreatorName:     doc.CreatorName,
			CreatedAt:       doc.CreatedAt,
		})
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	resp.Data = types.PartnerTransactionPaginate{
		Total:          total,
		PayableBalance: partner.PayableBalance,
		PrepaidBalance: partner.PrepaidBalance,
		List:           list,
	}
	return resp, nil
}

type partnerBizRollback struct {
	resp *types.BaseResponse
}

func (e *partnerBizRollback) Error() string {
	if e == nil || e.resp == nil {
		return "partner finance rollback"
	}
	return e.resp.Msg
}

func PostPartnerTransaction(ctx context.Context, svcCtx *svc.ServiceContext, spec PartnerLedgerSpec, in PartnerPostInput) (*types.BaseResponse, error) {
	resp := &types.BaseResponse{Code: http.StatusBadRequest}
	if math.IsNaN(in.Amount) || math.IsInf(in.Amount, 0) || in.Amount <= 0 {
		resp.Msg = "交易金额必须大于 0"
		return resp, nil
	}
	if _, err := primitive.ObjectIDFromHex(strings.TrimSpace(in.PartnerId)); err != nil {
		resp.Msg = spec.Label + "不存在"
		return resp, nil
	}
	if _, ok := financeCode.ResolvePartnerTransactionDirection(in.TransactionType, in.Direction); !ok {
		resp.Msg = "请选择有效的交易类型和余额方向"
		return resp, nil
	}

	session, err := svcCtx.DBClient.StartSession()
	if err != nil {
		logx.WithContext(ctx).Errorf("创建%s财务事务会话失败: %v", spec.Label, err)
		return &types.BaseResponse{Code: http.StatusInternalServerError, Msg: "服务器内部错误"}, nil
	}
	defer session.EndSession(ctx)

	txnOpts := options.Transaction().
		SetReadConcern(readconcern.Snapshot()).
		SetWriteConcern(writeconcern.Majority())

	out, err := session.WithTransaction(ctx, func(sc mongo.SessionContext) (interface{}, error) {
		inCopy := in
		if strings.TrimSpace(inCopy.SourceType) == "" {
			inCopy.SourceType = financeCode.PartnerSourceTypeManual
		}
		_, postErr := PostPartnerTransactionInSession(sc, spec, inCopy)
		if postErr != nil {
			if msg, isBiz := IsBusinessError(postErr); isBiz {
				code := http.StatusBadRequest
				if strings.Contains(msg, "不存在") {
					code = http.StatusNotFound
				} else if strings.Contains(msg, "冲突") || strings.Contains(msg, "占用") || strings.Contains(msg, "并发") {
					code = http.StatusConflict
				}
				return nil, &partnerBizRollback{resp: &types.BaseResponse{Code: code, Msg: msg}}
			}
			return nil, postErr
		}
		return &types.BaseResponse{Code: http.StatusOK, Msg: "记账成功"}, nil
	}, txnOpts)

	if err != nil {
		var rb *partnerBizRollback
		if errors.As(err, &rb) && rb.resp != nil {
			return rb.resp, nil
		}
		logx.WithContext(ctx).Errorf("提交%s财务流水失败: %v", spec.Label, err)
		return &types.BaseResponse{Code: http.StatusInternalServerError, Msg: "操作未确认完成，请刷新后重试"}, nil
	}
	if res, ok := out.(*types.BaseResponse); ok && res != nil {
		return res, nil
	}
	return &types.BaseResponse{Code: http.StatusOK, Msg: "记账成功"}, nil
}
