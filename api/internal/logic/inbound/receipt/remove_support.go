package receipt

import (
	customerfinance "api/internal/logic/customer/finance"
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
	"context"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"sort"
	"strings"

	"github.com/shopspring/decimal"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
)

type inboundRemovalPlan struct {
	Receipt            model.InboundReceipt
	Preview            types.InboundRemovePreview
	SupplierTxIDs      []primitive.ObjectID
	CustomerTxIDs      []primitive.ObjectID
	LegacyReceiveCount int64
}

func buildInboundRemovalPlan(ctx context.Context, svcCtx *svc.ServiceContext, receiptIDHex string) (*inboundRemovalPlan, int, string, error) {
	oid, err := primitive.ObjectIDFromHex(strings.TrimSpace(receiptIDHex))
	if err != nil || oid.IsZero() {
		return nil, 400, "入库单ID格式错误", nil
	}
	var receipt model.InboundReceipt
	if err = svcCtx.InboundReceiptModel.FindOne(ctx, bson.M{"_id": oid}).Decode(&receipt); err != nil {
		if errors.Is(err, mongo.ErrNoDocuments) {
			return nil, 404, "入库单不存在", nil
		}
		return nil, 500, "", err
	}

	partnerType, partnerName, partnerID := "", "", ""
	if code.IsSupplierPayableInboundType(receipt.Type) {
		partnerType = "supplier"
		partnerName = receipt.SupplierName
		partnerID = receipt.SupplierId
	} else if code.IsCustomerReturnInboundType(receipt.Type) {
		partnerType = "customer"
		partnerName = receipt.CustomerName
		partnerID = receipt.CustomerId
	}

	plan := &inboundRemovalPlan{
		Receipt: receipt,
		Preview: types.InboundRemovePreview{
			Id:            receipt.Id.Hex(),
			Code:          receipt.Code,
			Type:          receipt.Type,
			Status:        receipt.Status,
			FinanceStatus: code.EffectiveInboundFinanceStatus(receipt.FinanceStatus),
			PartnerType:   partnerType,
			PartnerName:   partnerName,
			Allowed:       true,
		},
	}

	if code.IsAutoInboundCode(receipt.Code) {
		plan.Preview.Allowed = false
		plan.Preview.BlockReason = "历史自动补库单（AUTO_IN）禁止直接删除"
		return plan, 200, "", nil
	}

	if svcCtx.InboundReceiptReceiveModel != nil {
		cnt, cntErr := svcCtx.InboundReceiptReceiveModel.CountDocuments(ctx, bson.M{"inbound_receipt_id": oid.Hex()})
		if cntErr != nil {
			return nil, 500, "", cntErr
		}
		plan.LegacyReceiveCount = cnt
		plan.Preview.LegacyReceiveCount = cnt
		if cnt > 0 {
			plan.Preview.Allowed = false
			plan.Preview.BlockReason = "该历史入库单关联旧分批收货记录，禁止直接删除"
			return plan, 200, "", nil
		}
	}

	if lockReason, lockErr := customerfinance.CheckDocumentLock(ctx, svcCtx, customerfinance.DocumentLockCheck{
		DocType:   code.RevisionDocInbound,
		DocCode:   receipt.Code,
		PartnerId: partnerID,
		PartnerIs: partnerType,
		BizDate:   receipt.ReceivingDate,
		LockFlags: receipt.LockFlags,
	}); lockErr != nil {
		return nil, 500, "", lockErr
	} else if lockReason != "" {
		plan.Preview.Allowed = false
		plan.Preview.BlockReason = lockReason
		return plan, 200, "", nil
	}

	txTokenParts := make([]string, 0)
	if partnerType == "supplier" && partnerID != "" && svcCtx.SupplierTransactionModel != nil {
		pOID, pErr := primitive.ObjectIDFromHex(partnerID)
		if pErr == nil {
			cur, fErr := svcCtx.SupplierTransactionModel.Find(ctx, bson.M{"partner_id": partnerID})
			if fErr != nil {
				return nil, 500, "", fErr
			}
			var allRows []model.PartnerTransaction
			if decErr := cur.All(ctx, &allRows); decErr != nil {
				_ = cur.Close(ctx)
				return nil, 500, "", decErr
			}
			_ = cur.Close(ctx)

			beforePayable, beforePrepaid := customerfinance.ComputePartnerBalances(allRows)
			remaining := make([]model.PartnerTransaction, 0, len(allRows))
			removedNet := decimal.Zero
			for _, r := range allRows {
				if r.SourceType == code.PartnerSourceTypeInboundReceipt &&
					r.SourceId == receipt.Id.Hex() &&
					(r.TransactionType == code.PartnerTxTypePurchaseAP || r.TransactionType == code.PartnerTxTypeAPAdjustment) {
					plan.SupplierTxIDs = append(plan.SupplierTxIDs, r.Id)
					removedNet = removedNet.Add(customerfinance.PartnerTransactionNet(r))
					txTokenParts = append(txTokenParts, fmt.Sprintf("%s:%s:%.4f", r.Id.Hex(), r.Direction, r.Amount))
					continue
				}
				remaining = append(remaining, r)
			}
			afterPayable, afterPrepaid := customerfinance.ComputePartnerBalances(remaining)
			plan.Preview.TransactionCount = int64(len(plan.SupplierTxIDs))
			plan.Preview.LedgerImpact = removedNet.Round(4).InexactFloat64()
			plan.Preview.BalanceBefore = beforePayable
			plan.Preview.CreditBefore = beforePrepaid
			plan.Preview.BalanceAfter = afterPayable
			plan.Preview.CreditAfter = afterPrepaid

			// 将伙伴当前 revision 纳入摘要，防止并发流水变更
			var sup struct {
				BalanceRevision int64 `bson:"balance_revision"`
			}
			_ = svcCtx.SupplierModel.FindOne(ctx, bson.M{"_id": pOID}).Decode(&sup)
			txTokenParts = append(txTokenParts, fmt.Sprintf("suprev:%d:%d", sup.BalanceRevision, len(allRows)))
		}
	} else if partnerType == "customer" && partnerID != "" && svcCtx.CustomerTransactionModel != nil {
		cOID, cErr := primitive.ObjectIDFromHex(partnerID)
		if cErr == nil {
			cur, fErr := svcCtx.CustomerTransactionModel.Find(ctx, bson.M{"customer_id": partnerID})
			if fErr != nil {
				return nil, 500, "", fErr
			}
			var allRows []model.CustomerTransaction
			if decErr := cur.All(ctx, &allRows); decErr != nil {
				_ = cur.Close(ctx)
				return nil, 500, "", decErr
			}
			_ = cur.Close(ctx)

			beforeSnaps, bErr := customerfinance.CustomerBalanceSnapshots(allRows)
			if bErr != nil {
				if msg, ok := customerfinance.IsBusinessError(bErr); ok {
					plan.Preview.Allowed = false
					plan.Preview.BlockReason = msg
					return plan, 200, "", nil
				}
				return nil, 500, "", bErr
			}
			beforeRecv, beforeCred := customerfinance.SplitCustomerNetBalance(beforeSnaps[partnerID])

			remaining := make([]model.CustomerTransaction, 0, len(allRows))
			removedNet := decimal.Zero
			for _, r := range allRows {
				txType := customerfinance.TransactionType(r)
				if r.SourceType == code.SourceTypeInboundReturn &&
					r.SourceId == receipt.Id.Hex() &&
					(txType == code.TransactionTypeReturnCredit || txType == code.TransactionTypeARAdjustment) {
					plan.CustomerTxIDs = append(plan.CustomerTxIDs, r.Id)
					net, nErr := customerfinance.TransactionNet(r)
					if nErr == nil {
						removedNet = removedNet.Add(net)
					}
					txTokenParts = append(txTokenParts, fmt.Sprintf("%s:%s:%.4f", r.Id.Hex(), r.Direction, r.Amount))
					continue
				}
				remaining = append(remaining, r)
			}
			afterSnaps, aErr := customerfinance.CustomerBalanceSnapshots(remaining)
			if aErr != nil {
				return nil, 500, "", aErr
			}
			afterRecv, afterCred := customerfinance.SplitCustomerNetBalance(afterSnaps[partnerID])
			plan.Preview.TransactionCount = int64(len(plan.CustomerTxIDs))
			plan.Preview.LedgerImpact = removedNet.Abs().Round(4).InexactFloat64()
			plan.Preview.BalanceBefore = beforeRecv.InexactFloat64()
			plan.Preview.CreditBefore = beforeCred.InexactFloat64()
			plan.Preview.BalanceAfter = afterRecv.InexactFloat64()
			plan.Preview.CreditAfter = afterCred.InexactFloat64()

			var cust struct {
				BalanceRevision int64 `bson:"balance_revision"`
			}
			_ = svcCtx.CustomerModel.FindOne(ctx, bson.M{"_id": cOID}).Decode(&cust)
			txTokenParts = append(txTokenParts, fmt.Sprintf("custrev:%d:%d", cust.BalanceRevision, len(allRows)))
		}
	}

	sort.Strings(txTokenParts)
	tokenPayload, _ := json.Marshal(struct {
		ID            string   `json:"id"`
		Code          string   `json:"code"`
		Status        string   `json:"status"`
		FinanceStatus string   `json:"finance_status"`
		RevisionNo    int64    `json:"revision_no"`
		TotalAmount   float64  `json:"total_amount"`
		TxParts       []string `json:"tx_parts"`
	}{
		ID:            receipt.Id.Hex(),
		Code:          receipt.Code,
		Status:        receipt.Status,
		FinanceStatus: code.EffectiveInboundFinanceStatus(receipt.FinanceStatus),
		RevisionNo:    receipt.RevisionNo,
		TotalAmount:   receipt.TotalAmount,
		TxParts:       txTokenParts,
	})
	sum := sha256.Sum256(tokenPayload)
	plan.Preview.PreviewToken = hex.EncodeToString(sum[:])

	return plan, 200, "", nil
}
