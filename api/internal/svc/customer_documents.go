package svc

import (
	"context"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
)

// EnsureCustomerDocumentIndexes also serves isolated integration fixtures.
func EnsureCustomerDocumentIndexes(ctx context.Context, s *ServiceContext) error {
	for _, entry := range []struct {
		collection *mongo.Collection
		date       string
	}{
		{s.CustomerAcceptanceModel, "received_date"}, {s.CustomerInvoiceModel, "invoice_date"},
	} {
		indexes := []mongo.IndexModel{
			{Keys: bson.D{{Key: "number_key", Value: 1}}, Options: options.Index().SetUnique(true).SetName("uniq_document_number")},
			{Keys: bson.D{{Key: "idempotency_key", Value: 1}}, Options: options.Index().SetUnique(true).SetName("uniq_document_request")},
			{Keys: bson.D{{Key: "customer_id", Value: 1}, {Key: "status", Value: 1}, {Key: entry.date, Value: -1}, {Key: "_id", Value: -1}}, Options: options.Index().SetName("idx_document_customer_status_date")},
			{Keys: bson.D{{Key: entry.date, Value: -1}, {Key: "_id", Value: -1}}, Options: options.Index().SetName("idx_document_date")},
			{Keys: bson.D{{Key: "operating_entity_id", Value: 1}, {Key: entry.date, Value: -1}}, Options: options.Index().SetName("idx_document_operating_entity_date")},
		}
		if _, err := entry.collection.Indexes().CreateMany(ctx, indexes); err != nil {
			return err
		}
	}
	_, err := s.CustomerAcceptanceModel.Indexes().CreateMany(ctx, []mongo.IndexModel{
		{Keys: bson.D{{Key: "transaction_id", Value: 1}}, Options: options.Index().SetUnique(true).SetName("uniq_acceptance_payment").SetPartialFilterExpression(bson.M{"transaction_id": bson.M{"$type": "string", "$gt": ""}})},
		{Keys: bson.D{{Key: "status", Value: 1}, {Key: "due_date", Value: 1}}, Options: options.Index().SetName("idx_acceptance_due")},
	})
	if err != nil {
		return err
	}
	if s.SupplierInvoiceModel != nil {
		_, err = s.SupplierInvoiceModel.Indexes().CreateMany(ctx, []mongo.IndexModel{
			{Keys: bson.D{{Key: "number_key", Value: 1}}, Options: options.Index().SetUnique(true).SetName("uniq_document_number")},
			{Keys: bson.D{{Key: "idempotency_key", Value: 1}}, Options: options.Index().SetUnique(true).SetName("uniq_document_request")},
			{Keys: bson.D{{Key: "supplier_id", Value: 1}, {Key: "status", Value: 1}, {Key: "invoice_date", Value: -1}, {Key: "_id", Value: -1}}, Options: options.Index().SetName("idx_document_supplier_status_date")},
			{Keys: bson.D{{Key: "invoice_date", Value: -1}, {Key: "_id", Value: -1}}, Options: options.Index().SetName("idx_document_date")},
			{Keys: bson.D{{Key: "related_codes", Value: 1}, {Key: "status", Value: 1}}, Options: options.Index().SetName("idx_supplier_invoice_related_codes")},
			{Keys: bson.D{{Key: "operating_entity_id", Value: 1}, {Key: "invoice_date", Value: -1}}, Options: options.Index().SetName("idx_supplier_invoice_operating_entity_date")},
		})
		if err != nil {
			return err
		}
	}
	if s.CustomerInvoiceModel != nil {
		_, err = s.CustomerInvoiceModel.Indexes().CreateOne(ctx, mongo.IndexModel{
			Keys:    bson.D{{Key: "related_codes", Value: 1}, {Key: "status", Value: 1}},
			Options: options.Index().SetName("idx_customer_invoice_related_codes"),
		})
		if err != nil {
			return err
		}
	}
	if s.InvoiceOpeningBalanceModel != nil {
		_, err = s.InvoiceOpeningBalanceModel.Indexes().CreateOne(ctx, mongo.IndexModel{
			Keys:    bson.D{{Key: "partner_type", Value: 1}, {Key: "partner_id", Value: 1}},
			Options: options.Index().SetUnique(true).SetName("uniq_opening_partner"),
		})
		if err != nil {
			return err
		}
	}
	if s.OrderRevisionLogModel != nil {
		_, err = s.OrderRevisionLogModel.Indexes().CreateMany(ctx, []mongo.IndexModel{
			{Keys: bson.D{{Key: "doc_type", Value: 1}, {Key: "doc_id", Value: 1}, {Key: "created_at", Value: -1}}, Options: options.Index().SetName("idx_revision_doc")},
			{Keys: bson.D{{Key: "doc_code", Value: 1}, {Key: "created_at", Value: -1}}, Options: options.Index().SetName("idx_revision_code")},
		})
		if err != nil {
			return err
		}
	}
	return nil
}
