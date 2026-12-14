package svc

import (
	"context"
	"fmt"
	"time"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
)

// EnsureCoreOperationalIndexes 为核心仓储、主数据与 ACL 集合补齐查询与关联索引。
// 所有索引均为非唯一性能索引，兼容历史存量数据，避免高频分页/统计/删除引用校验触发全表扫描。
func EnsureCoreOperationalIndexes(ctx context.Context, svcCtx *ServiceContext) error {
	if svcCtx == nil {
		return nil
	}
	createOpt := options.CreateIndexes().SetMaxTime(60 * time.Second)

	specs := []struct {
		name       string
		collection *mongo.Collection
		indexes    []mongo.IndexModel
	}{
		{
			name:       "inventory",
			collection: svcCtx.InventoryModel,
			indexes: []mongo.IndexModel{
				{
					Keys:    bson.D{{Key: "material_id", Value: 1}, {Key: "available_quantity", Value: 1}, {Key: "entry_time", Value: 1}},
					Options: options.Index().SetName("idx_inventory_material_available_entry").SetBackground(true),
				},
				{
					Keys:    bson.D{{Key: "receipt_code", Value: 1}},
					Options: options.Index().SetName("idx_inventory_receipt_code").SetBackground(true),
				},
				{
					Keys: bson.D{
						{Key: "warehouse_id", Value: 1},
						{Key: "warehouse_zone_id", Value: 1},
						{Key: "warehouse_rack_id", Value: 1},
						{Key: "warehouse_bin_id", Value: 1},
					},
					Options: options.Index().SetName("idx_inventory_location").SetBackground(true),
				},
				{
					Keys:    bson.D{{Key: "entry_time", Value: -1}, {Key: "_id", Value: -1}},
					Options: options.Index().SetName("idx_inventory_entry_time_id").SetBackground(true),
				},
				{
					Keys:    bson.D{{Key: "created_at", Value: -1}, {Key: "_id", Value: -1}},
					Options: options.Index().SetName("idx_inventory_created_at_id").SetBackground(true),
				},
			},
		},
		{
			name:       "outbound_order",
			collection: svcCtx.OutboundOrderModel,
			indexes: []mongo.IndexModel{
				{
					Keys:    bson.D{{Key: "customer_id", Value: 1}, {Key: "status", Value: 1}, {Key: "receipt_time", Value: -1}},
					Options: options.Index().SetName("idx_outbound_order_customer_status_receipt").SetBackground(true),
				},
				{
					Keys:    bson.D{{Key: "customer_id", Value: 1}, {Key: "receipt_time", Value: -1}},
					Options: options.Index().SetName("idx_outbound_order_customer_receipt").SetBackground(true),
				},
				{
					Keys:    bson.D{{Key: "status", Value: 1}, {Key: "created_at", Value: -1}},
					Options: options.Index().SetName("idx_outbound_order_status_created").SetBackground(true),
				},
				{
					Keys:    bson.D{{Key: "supplier_id", Value: 1}, {Key: "status", Value: 1}},
					Options: options.Index().SetName("idx_outbound_order_supplier_status").SetBackground(true),
				},
			},
		},
		{
			name:       "outbound_material",
			collection: svcCtx.OutboundMaterialModel,
			indexes: []mongo.IndexModel{
				{
					Keys:    bson.D{{Key: "order_code", Value: 1}, {Key: "index", Value: 1}},
					Options: options.Index().SetName("idx_outbound_material_order_index").SetBackground(true),
				},
			},
		},
		{
			name:       "inbound_receipt",
			collection: svcCtx.InboundReceiptModel,
			indexes: []mongo.IndexModel{
				{
					Keys:    bson.D{{Key: "status", Value: 1}, {Key: "created_at", Value: -1}},
					Options: options.Index().SetName("idx_inbound_receipt_status_created").SetBackground(true),
				},
				{
					Keys:    bson.D{{Key: "customer_id", Value: 1}, {Key: "status", Value: 1}},
					Options: options.Index().SetName("idx_inbound_receipt_customer_status").SetBackground(true),
				},
				{
					Keys:    bson.D{{Key: "supplier_id", Value: 1}, {Key: "status", Value: 1}},
					Options: options.Index().SetName("idx_inbound_receipt_supplier_status").SetBackground(true),
				},
				{
					Keys:    bson.D{{Key: "materials.id", Value: 1}},
					Options: options.Index().SetName("idx_inbound_receipt_materials_id").SetBackground(true),
				},
			},
		},
		{
			name:       "inbound_receipt_receive",
			collection: svcCtx.InboundReceiptReceiveModel,
			indexes: []mongo.IndexModel{
				{
					Keys:    bson.D{{Key: "inbound_receipt_id", Value: 1}, {Key: "created_at", Value: -1}},
					Options: options.Index().SetName("idx_inbound_receive_receipt_id").SetBackground(true),
				},
				{
					Keys:    bson.D{{Key: "materials.id", Value: 1}},
					Options: options.Index().SetName("idx_inbound_receive_materials_id").SetBackground(true),
				},
				{
					Keys:    bson.D{{Key: "carrier_id", Value: 1}},
					Options: options.Index().SetName("idx_inbound_receive_carrier_id").SetBackground(true),
				},
			},
		},
		{
			name:       "material",
			collection: svcCtx.MaterialModel,
			indexes: []mongo.IndexModel{
				{
					Keys:    bson.D{{Key: "category_id", Value: 1}},
					Options: options.Index().SetName("idx_material_category_id").SetBackground(true),
				},
				{
					Keys:    bson.D{{Key: "model", Value: 1}},
					Options: options.Index().SetName("idx_material_model").SetBackground(true),
				},
				{
					Keys:    bson.D{{Key: "created_at", Value: -1}},
					Options: options.Index().SetName("idx_material_created_at").SetBackground(true),
				},
			},
		},
		{
			name:       "material_category",
			collection: svcCtx.MaterialCategoryModel,
			indexes: []mongo.IndexModel{
				{
					Keys:    bson.D{{Key: "parent_id", Value: 1}},
					Options: options.Index().SetName("idx_material_category_parent_id").SetBackground(true),
				},
				{
					Keys:    bson.D{{Key: "name", Value: 1}},
					Options: options.Index().SetName("idx_material_category_name").SetBackground(true),
				},
			},
		},
		{
			name:       "customer_material_delivery",
			collection: svcCtx.CustomerMaterialDeliveryModel,
			indexes: []mongo.IndexModel{
				{
					Keys:    bson.D{{Key: "material_id", Value: 1}},
					Options: options.Index().SetName("idx_customer_material_delivery_material").SetBackground(true),
				},
			},
		},
		{
			name:       "image",
			collection: svcCtx.ImageModel,
			indexes: []mongo.IndexModel{
				{
					Keys:    bson.D{{Key: "object_key", Value: 1}},
					Options: options.Index().SetName("idx_image_object_key").SetBackground(true),
				},
				{
					Keys:    bson.D{{Key: "created_at", Value: -1}},
					Options: options.Index().SetName("idx_image_created_at").SetBackground(true),
				},
			},
		},
		{
			name:       "customer",
			collection: svcCtx.CustomerModel,
			indexes: []mongo.IndexModel{
				{
					Keys:    bson.D{{Key: "is_deleted", Value: 1}, {Key: "status", Value: 1}, {Key: "created_at", Value: -1}},
					Options: options.Index().SetName("idx_customer_active_created").SetBackground(true),
				},
			},
		},
		{
			name:       "supplier",
			collection: svcCtx.SupplierModel,
			indexes: []mongo.IndexModel{
				{
					Keys:    bson.D{{Key: "status", Value: 1}, {Key: "created_at", Value: -1}},
					Options: options.Index().SetName("idx_supplier_status_created").SetBackground(true),
				},
			},
		},
		{
			name:       "carrier",
			collection: svcCtx.CarrierModel,
			indexes: []mongo.IndexModel{
				{
					Keys:    bson.D{{Key: "status", Value: 1}, {Key: "created_at", Value: -1}},
					Options: options.Index().SetName("idx_carrier_status_created").SetBackground(true),
				},
			},
		},
		{
			name:       "supplier_transaction",
			collection: svcCtx.SupplierTransactionModel,
			indexes: []mongo.IndexModel{
				{
					Keys:    bson.D{{Key: "partner_id", Value: 1}, {Key: "status", Value: 1}, {Key: "time", Value: -1}},
					Options: options.Index().SetName("idx_supplier_transaction_partner_status_time").SetBackground(true),
				},
				{
					Keys:    bson.D{{Key: "partner_id", Value: 1}, {Key: "time", Value: -1}},
					Options: options.Index().SetName("idx_supplier_transaction_partner_time").SetBackground(true),
				},
				{
					Keys: bson.M{"idempotency_key": 1},
					Options: options.Index().
						SetUnique(true).
						SetName("uniq_supplier_transaction_idempotency").
						SetPartialFilterExpression(bson.M{"idempotency_key": bson.M{"$exists": true}}),
				},
			},
		},
		{
			name:       "carrier_transaction",
			collection: svcCtx.CarrierTransactionModel,
			indexes: []mongo.IndexModel{
				{
					Keys:    bson.D{{Key: "partner_id", Value: 1}, {Key: "status", Value: 1}, {Key: "time", Value: -1}},
					Options: options.Index().SetName("idx_carrier_transaction_partner_status_time").SetBackground(true),
				},
				{
					Keys:    bson.D{{Key: "partner_id", Value: 1}, {Key: "time", Value: -1}},
					Options: options.Index().SetName("idx_carrier_transaction_partner_time").SetBackground(true),
				},
				{
					Keys: bson.M{"idempotency_key": 1},
					Options: options.Index().
						SetUnique(true).
						SetName("uniq_carrier_transaction_idempotency").
						SetPartialFilterExpression(bson.M{"idempotency_key": bson.M{"$exists": true}}),
				},
			},
		},
		{
			name:       "customer_transaction",
			collection: svcCtx.CustomerTransactionModel,
			indexes: []mongo.IndexModel{
				{
					Keys:    bson.D{{Key: "customer_id", Value: 1}, {Key: "time", Value: -1}},
					Options: options.Index().SetName("idx_customer_transaction_customer_time").SetBackground(true),
				},
			},
		},
		{
			name:       "plan",
			collection: svcCtx.PlanModel,
			indexes: []mongo.IndexModel{
				{
					Keys:    bson.D{{Key: "customer_id", Value: 1}, {Key: "status", Value: 1}},
					Options: options.Index().SetName("idx_plan_customer_status").SetBackground(true),
				},
				{
					Keys:    bson.D{{Key: "material_id", Value: 1}, {Key: "status", Value: 1}},
					Options: options.Index().SetName("idx_plan_material_status").SetBackground(true),
				},
				{
					Keys:    bson.D{{Key: "status", Value: 1}, {Key: "created_at", Value: -1}},
					Options: options.Index().SetName("idx_plan_status_created").SetBackground(true),
				},
				{
					Keys:    bson.D{{Key: "status", Value: 1}, {Key: "deadline", Value: 1}},
					Options: options.Index().SetName("idx_plan_status_deadline").SetBackground(true),
				},
				{
					Keys:    bson.D{{Key: "supplier_id", Value: 1}, {Key: "status", Value: 1}},
					Options: options.Index().SetName("idx_plan_supplier_status").SetBackground(true),
				},
			},
		},
		{
			name:       "warehouse",
			collection: svcCtx.WarehouseModel,
			indexes: []mongo.IndexModel{
				{
					Keys:    bson.D{{Key: "status", Value: 1}, {Key: "created_at", Value: -1}},
					Options: options.Index().SetName("idx_warehouse_status_created").SetBackground(true),
				},
			},
		},
		{
			name:       "warehouse_zone",
			collection: svcCtx.WarehouseZoneModel,
			indexes: []mongo.IndexModel{
				{
					Keys:    bson.D{{Key: "warehouse_id", Value: 1}, {Key: "status", Value: 1}, {Key: "created_at", Value: -1}},
					Options: options.Index().SetName("idx_warehouse_zone_wh_status_created").SetBackground(true),
				},
			},
		},
		{
			name:       "warehouse_rack",
			collection: svcCtx.WarehouseRackModel,
			indexes: []mongo.IndexModel{
				{
					Keys:    bson.D{{Key: "warehouse_id", Value: 1}, {Key: "warehouse_zone_id", Value: 1}, {Key: "status", Value: 1}, {Key: "created_at", Value: -1}},
					Options: options.Index().SetName("idx_warehouse_rack_zone_status_created").SetBackground(true),
				},
			},
		},
		{
			name:       "warehouse_bin",
			collection: svcCtx.WarehouseBinModel,
			indexes: []mongo.IndexModel{
				{
					Keys:    bson.D{{Key: "warehouse_id", Value: 1}, {Key: "warehouse_zone_id", Value: 1}, {Key: "warehouse_rack_id", Value: 1}, {Key: "status", Value: 1}, {Key: "created_at", Value: -1}},
					Options: options.Index().SetName("idx_warehouse_bin_rack_status_created").SetBackground(true),
				},
			},
		},
		{
			name:       "user",
			collection: svcCtx.UserModel,
			indexes: []mongo.IndexModel{
				{
					Keys:    bson.D{{Key: "mobile", Value: 1}},
					Options: options.Index().SetName("idx_user_mobile").SetBackground(true),
				},
				{
					Keys:    bson.D{{Key: "status", Value: 1}, {Key: "created_at", Value: -1}},
					Options: options.Index().SetName("idx_user_status_created").SetBackground(true),
				},
			},
		},
		{
			name:       "role_menu",
			collection: svcCtx.RoleMenuModel,
			indexes: []mongo.IndexModel{
				{
					Keys:    bson.D{{Key: "role_id", Value: 1}},
					Options: options.Index().SetName("idx_role_menu_role_id").SetBackground(true),
				},
				{
					Keys:    bson.D{{Key: "menu_id", Value: 1}},
					Options: options.Index().SetName("idx_role_menu_menu_id").SetBackground(true),
				},
			},
		},
	}

	for _, spec := range specs {
		if spec.collection == nil || len(spec.indexes) == 0 {
			continue
		}
		if _, err := spec.collection.Indexes().CreateMany(ctx, spec.indexes, createOpt); err != nil {
			return fmt.Errorf("创建集合 %s 索引失败: %w", spec.name, err)
		}
	}
	return nil
}
