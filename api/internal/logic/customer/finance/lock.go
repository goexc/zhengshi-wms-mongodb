package finance

import (
	"api/internal/svc"
	"api/model"
	"api/pkg/code"
	"context"
	"errors"
	"fmt"
	"strings"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
)

// DocumentLockCheck 描述出库单或入库单三道轻锁校验所需的关键信息。
type DocumentLockCheck struct {
	DocType   string   // code.RevisionDocOutbound / code.RevisionDocInbound
	DocCode   string   // 业务单号
	PartnerId string   // 客户 ID 或供应商 ID
	PartnerIs string   // "customer" / "supplier"
	BizDate   int64    // 出库签收日期 / 入库实收日期（Unix 秒）
	LockFlags []string // 单据现有人工锁标记
}

// CheckDocumentLock 执行三道轻锁检查（任一命中即返回非空拦截原因）：
// 1. 单据级人工锁（已对账 / 已开票 / 已回款）
// 2. 自动引用锁（有效发票 related_codes 或有效回款流水 source_code）
// 3. 期间关账锁（业务日期 <= invoice_opening_balance.as_of_date 或伙伴 reconciled_until_date）
func CheckDocumentLock(ctx context.Context, s *svc.ServiceContext, in DocumentLockCheck) (string, error) {
	if len(in.LockFlags) > 0 {
		labels := make([]string, 0, len(in.LockFlags))
		for _, f := range in.LockFlags {
			labels = append(labels, code.LockFlagLabel(f))
		}
		return fmt.Sprintf("单据已锁定（%s），如需修改请先由授权人解锁", strings.Join(labels, "、")), nil
	}

	docCode := strings.TrimSpace(in.DocCode)
	if docCode != "" {
		// 自动引用锁：有效发票 related_codes
		if in.PartnerIs == "customer" && s.CustomerInvoiceModel != nil {
			n, err := s.CustomerInvoiceModel.CountDocuments(ctx, bson.M{
				"status":        "active",
				"related_codes": docCode,
			}, options.Count().SetLimit(1))
			if err != nil {
				return "", err
			}
			if n > 0 {
				return "单号已被有效销售发票引用，禁止修改或删除", nil
			}
		}
		if in.PartnerIs == "supplier" && s.SupplierInvoiceModel != nil {
			n, err := s.SupplierInvoiceModel.CountDocuments(ctx, bson.M{
				"status":        "active",
				"related_codes": docCode,
			}, options.Count().SetLimit(1))
			if err != nil {
				return "", err
			}
			if n > 0 {
				return "单号已被有效进项发票引用，禁止修改或删除", nil
			}
		}

		// 自动引用锁：有效回款/付款流水 source_code
		if in.PartnerIs == "customer" && s.CustomerTransactionModel != nil {
			n, err := s.CustomerTransactionModel.CountDocuments(ctx, bson.M{
				"transaction_type": code.TransactionTypePayment,
				"status":           bson.M{"$in": bson.A{"", code.TransactionStatusConfirmed}},
				"source_code":      docCode,
			}, options.Count().SetLimit(1))
			if err != nil {
				return "", err
			}
			if n > 0 {
				return "单号已关联有效客户回款流水，禁止修改或删除", nil
			}
		}
		if in.PartnerIs == "supplier" && s.SupplierTransactionModel != nil {
			n, err := s.SupplierTransactionModel.CountDocuments(ctx, bson.M{
				"transaction_type": code.PartnerTxTypePayment,
				"status":           code.PartnerTxStatusConfirmed,
				"source_code":      docCode,
			}, options.Count().SetLimit(1))
			if err != nil {
				return "", err
			}
			if n > 0 {
				return "单号已关联有效供应商付款流水，禁止修改或删除", nil
			}
		}
	}

	partnerID := strings.TrimSpace(in.PartnerId)
	if partnerID != "" && in.BizDate > 0 {
		// 期间关账锁 1：发票期初截点日期
		if s.InvoiceOpeningBalanceModel != nil {
			var opening model.InvoiceOpeningBalance
			err := s.InvoiceOpeningBalanceModel.FindOne(ctx, bson.M{
				"partner_type": in.PartnerIs,
				"partner_id":   partnerID,
			}).Decode(&opening)
			if err == nil && code.IsOnOrBeforeBeijingDay(in.BizDate, opening.AsOfDate) {
				return "单据日期早于或等于该往来单位的发票期初截点，禁止修改或删除", nil
			} else if err != nil && !errors.Is(err, mongo.ErrNoDocuments) {
				return "", err
			}
		}

		// 期间关账锁 2：伙伴已对账截至日期
		if oid, oidErr := primitive.ObjectIDFromHex(partnerID); oidErr == nil && !oid.IsZero() {
			if in.PartnerIs == "customer" && s.CustomerModel != nil {
				var c model.Customer
				err := s.CustomerModel.FindOne(ctx, bson.M{"_id": oid}).Decode(&c)
				if err == nil && code.IsOnOrBeforeBeijingDay(in.BizDate, c.ReconciledUntilDate) {
					return "单据日期早于或等于客户已对账截至日期，禁止修改或删除", nil
				} else if err != nil && !errors.Is(err, mongo.ErrNoDocuments) {
					return "", err
				}
			}
			if in.PartnerIs == "supplier" && s.SupplierModel != nil {
				var sup model.Supplier
				err := s.SupplierModel.FindOne(ctx, bson.M{"_id": oid}).Decode(&sup)
				if err == nil && code.IsOnOrBeforeBeijingDay(in.BizDate, sup.ReconciledUntilDate) {
					return "单据日期早于或等于供应商已对账截至日期，禁止修改或删除", nil
				} else if err != nil && !errors.Is(err, mongo.ErrNoDocuments) {
					return "", err
				}
			}
		}
	}

	return "", nil
}

// WriteRevisionLog 写入单据修正/核价/锁定审计日志。
func WriteRevisionLog(ctx context.Context, s *svc.ServiceContext, entry model.OrderRevisionLog) error {
	if s.OrderRevisionLogModel == nil {
		return nil
	}
	if entry.Id.IsZero() {
		entry.Id = primitive.NewObjectID()
	}
	_, err := s.OrderRevisionLogModel.InsertOne(ctx, &entry)
	return err
}
