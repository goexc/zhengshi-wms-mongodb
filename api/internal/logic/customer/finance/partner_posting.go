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
	SourceCode      string
	Annex           []string
	Remark          string
}

type partnerDocSnapshot struct {
	Id              primitive.ObjectID `bson:"_id"`
	Name            string             `bson:"name"`
	Status          string             `bson:"status"`
	PayableBalance  float64            `bson:"payable_balance"`
	PrepaidBalance  float64            `bson:"prepaid_balance"`
	BalanceRevision int64              `bson:"balance_revision"`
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

// ComputePartnerBalances 根据有效财务流水精确汇总应付余额与预付/抵扣余额。
func ComputePartnerBalances(rows []model.PartnerTransaction) (payable float64, prepaid float64) {
	net := decimal.Zero
	for _, row := range rows {
		status := strings.TrimSpace(row.Status)
		if status != "" && status != financeCode.PartnerTxStatusConfirmed {
			continue
		}
		amt := decimal.NewFromFloat(row.Amount)
		switch strings.TrimSpace(row.Direction) {
		case financeCode.PartnerDirectionPayableIncrease:
			net = net.Add(amt)
		case financeCode.PartnerDirectionPayableDecrease:
			net = net.Sub(amt)
		}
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
	partnerOID, err := primitive.ObjectIDFromHex(strings.TrimSpace(in.PartnerId))
	if err != nil {
		resp.Msg = spec.Label + "不存在"
		return resp, nil
	}
	direction, ok := financeCode.ResolvePartnerTransactionDirection(in.TransactionType, in.Direction)
	if !ok {
		resp.Msg = "请选择有效的交易类型和余额方向"
		return resp, nil
	}

	uid, _ := ctx.Value("uid").(string)
	uname, _ := ctx.Value("name").(string)
	reqHash := BuildPartnerRequestHash(spec.Kind, in, direction)
	idemKey := strings.TrimSpace(in.IdempotencyKey)
	if idemKey == "" {
		idemKey = fmt.Sprintf("partner:%s:%s:%s", spec.Kind, partnerOID.Hex(), primitive.NewObjectID().Hex())
	}
	annex := strings.Join(normalizeAnnexList(in.Annex), ",")
	amountRounded := decimal.NewFromFloat(in.Amount).Round(4).InexactFloat64()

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
		var partner partnerDocSnapshot
		if findErr := spec.PartnerCol.FindOne(sc, bson.M{"_id": partnerOID, "status": bson.M{"$ne": "删除"}}).Decode(&partner); findErr != nil {
			if errors.Is(findErr, mongo.ErrNoDocuments) {
				return nil, &partnerBizRollback{resp: &types.BaseResponse{Code: http.StatusNotFound, Msg: spec.Label + "不存在"}}
			}
			return nil, findErr
		}

		// 幂等检查：先查后写避免事务内触发唯一索引错误中止整个事务
		var existing model.PartnerTransaction
		if findErr := spec.TxCol.FindOne(sc, bson.M{"idempotency_key": idemKey}).Decode(&existing); findErr == nil {
			if existing.RequestHash != "" && existing.RequestHash != reqHash {
				return nil, &partnerBizRollback{resp: &types.BaseResponse{
					Code: http.StatusConflict,
					Msg:  "该幂等键已被不同内容的流水占用，请刷新后重新录入",
				}}
			}
			return &types.BaseResponse{Code: http.StatusOK, Msg: "记账成功"}, nil
		} else if !errors.Is(findErr, mongo.ErrNoDocuments) {
			return nil, findErr
		}

		now := time.Now().Unix()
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
			SourceType:      "manual",
			SourceId:        "",
			SourceCode:      strings.TrimSpace(in.SourceCode),
			IdempotencyKey:  idemKey,
			RequestHash:     reqHash,
			Amount:          amountRounded,
			Annex:           annex,
			Remark:          strings.TrimSpace(in.Remark),
			Time:            in.Time,
			Creator:         uid,
			CreatorName:     uname,
			CreatedAt:       now,
			UpdatedAt:       now,
		}
		if _, insErr := spec.TxCol.InsertOne(sc, &doc); insErr != nil {
			return nil, insErr
		}

		// 事务内全量精确汇总该伙伴有效流水，零浮点尾差漂移
		txCur, curErr := spec.TxCol.Find(sc, bson.M{"partner_id": partnerOID.Hex()})
		if curErr != nil {
			return nil, curErr
		}
		defer txCur.Close(sc)

		var allRows []model.PartnerTransaction
		if decErr := txCur.All(sc, &allRows); decErr != nil {
			return nil, decErr
		}
		payable, prepaid := ComputePartnerBalances(allRows)

		revFilter := bson.M{"_id": partnerOID}
		if partner.BalanceRevision == 0 {
			revFilter["$or"] = bson.A{
				bson.M{"balance_revision": bson.M{"$exists": false}},
				bson.M{"balance_revision": int64(0)},
			}
		} else {
			revFilter["balance_revision"] = partner.BalanceRevision
		}
		updRes, updErr := spec.PartnerCol.UpdateOne(sc, revFilter, bson.M{
			"$set": bson.M{
				"payable_balance": payable,
				"prepaid_balance": prepaid,
				"updated_at":      now,
			},
			"$inc": bson.M{"balance_revision": int64(1)},
		})
		if updErr != nil {
			return nil, updErr
		}
		if updRes.MatchedCount != 1 {
			return nil, &partnerBizRollback{resp: &types.BaseResponse{
				Code: http.StatusConflict,
				Msg:  spec.Label + "余额发生并发变更，请刷新后重试",
			}}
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
