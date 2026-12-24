package model

import (
	"go.mongodb.org/mongo-driver/bson/primitive"
)

// InboundReceipt 入库单（精简为单表闭环：已入库 + 财务核验维度，兼容历史老单字段）
type InboundReceipt struct {
	Id primitive.ObjectID `json:"_id" bson:"_id,omitempty"`
	// 新版核心业务状态为「已入库」；兼容历史老单：待审核/审核不通过/审核通过/未发货/部分入库/作废/入库完成
	Status     string `json:"status" bson:"status"`
	RevisionNo int64  `json:"revision_no" bson:"revision_no,omitempty"`
	// 入库单类型：采购入库 / 外协入库 / 退货入库（历史兼容：生产入库）
	Type               string            `json:"type" bson:"type"`
	TypeCode           string            `json:"type_code" bson:"type_code,omitempty"`
	Code               string            `json:"code" bson:"code"`
	SupplierId         string            `json:"supplier_id" bson:"supplier_id"`
	SupplierName       string            `json:"supplier_name" bson:"supplier_name"`
	CustomerId               string            `json:"customer_id" bson:"customer_id"`
	CustomerName             string            `json:"customer_name" bson:"customer_name"`
	OperatingEntityId        string            `json:"operating_entity_id" bson:"operating_entity_id,omitempty"`
	OperatingEntityName      string            `json:"operating_entity_name" bson:"operating_entity_name,omitempty"`
	OperatingEntityShortName string            `json:"operating_entity_short_name" bson:"operating_entity_short_name,omitempty"`
	CarrierId                string            `json:"carrier_id" bson:"carrier_id,omitempty"`
	CarrierName        string            `json:"carrier_name" bson:"carrier_name,omitempty"`
	CarrierCost        float64           `json:"carrier_cost" bson:"carrier_cost,omitempty"`
	OtherCost          float64           `json:"other_cost" bson:"other_cost,omitempty"`
	TotalAmount        float64           `json:"total_amount" bson:"total_amount"`                 // 物料总金额（退货入库为负值）
	TaxMode            string            `json:"tax_mode" bson:"tax_mode,omitempty"`               // 表头默认计税方式：tax_included / tax_excluded
	TaxableAmountMinor int64             `json:"taxable_amount_minor" bson:"taxable_amount_minor"` // 应进项/销项开票池总额（整数分）
	UnpricedLineCount  int               `json:"unpriced_line_count" bson:"unpriced_line_count"`   // 未定价物料行数
	PriceStatus        string            `json:"price_status" bson:"price_status,omitempty"`       // unpriced / partial_priced / fully_priced
	LedgerStatus       string            `json:"ledger_status" bson:"ledger_status,omitempty"`     // pending / posted / adjusted / not_applicable
	FinanceStatus      string            `json:"finance_status" bson:"finance_status,omitempty"`   // pending_review / approved（空值兼容历史老单视作 approved）
	ApprovedAt         int64             `json:"approved_at" bson:"approved_at,omitempty"`         // 财务核价审核时间
	ApprovedBy         string            `json:"approved_by" bson:"approved_by,omitempty"`         // 财务核价审核人
	RejectReason       string            `json:"reject_reason" bson:"reject_reason,omitempty"`     // 财务退回待修改原因
	LockFlags          []string          `json:"lock_flags" bson:"lock_flags,omitempty"`           // 人工锁标记：reconciled/invoiced/paid
	LockedAt           int64             `json:"locked_at" bson:"locked_at,omitempty"`
	LockedBy           string            `json:"locked_by" bson:"locked_by,omitempty"`
	LockRemark         string            `json:"lock_remark" bson:"lock_remark,omitempty"`
	ReceivingDate      int64             `json:"receiving_date" bson:"receiving_date"` // 入库日期（Unix秒）
	Materials          []InboundMaterial `json:"materials" bson:"materials,omitempty"`
	Remark             string            `json:"remark" bson:"remark"`
	Annex              []string          `json:"annex" bson:"annex"`
	CreatorId          string            `json:"creator_id" bson:"creator_id"`
	CreatorName        string            `json:"creator_name" bson:"creator_name"`
	EditorId           string            `json:"editor_id" bson:"editor_id"`
	EditorName         string            `json:"editor_name" bson:"editor_name"`
	CreatedAt          int64             `json:"created_at" bson:"created_at"`
	UpdatedAt          int64             `json:"updated_at" bson:"updated_at"`
}

type InboundMaterial struct {
	Id                  string  `json:"id" bson:"id"`
	Index               int     `json:"index" bson:"index"`
	Price               float64 `json:"price" bson:"price"`
	TaxMode             string  `json:"tax_mode" bson:"tax_mode,omitempty"`
	BillableAmountMinor int64   `json:"billable_amount_minor" bson:"billable_amount_minor"`
	Name                string  `json:"name" bson:"name"`
	Model               string  `json:"model" bson:"model"`
	Specification       string  `json:"specification" bson:"specification,omitempty"`
	EstimatedQuantity   float64 `json:"estimated_quantity" bson:"estimated_quantity"` // 新版与 ActualQuantity 同值，兼容历史字段
	ActualQuantity      float64 `json:"actual_quantity" bson:"actual_quantity"`       // 实收入库数量
	Unit                string  `json:"unit" bson:"unit"`
	Status              string  `json:"status" bson:"status"` // 新版统一为「已入库」，兼容历史状态

	// 以下为历史仓位兼容字段，新单不再强制采集或校验
	WarehouseId       string `json:"warehouse_id" bson:"warehouse_id,omitempty"`
	WarehouseName     string `json:"warehouse_name" bson:"warehouse_name,omitempty"`
	WarehouseZoneId   string `json:"warehouse_zone_id" bson:"warehouse_zone_id,omitempty"`
	WarehouseZoneName string `json:"warehouse_zone_name" bson:"warehouse_zone_name,omitempty"`
	WarehouseRackId   string `json:"warehouse_rack_id" bson:"warehouse_rack_id,omitempty"`
	WarehouseRackName string `json:"warehouse_rack_name" bson:"warehouse_rack_name,omitempty"`
	WarehouseBinId    string `json:"warehouse_bin_id" bson:"warehouse_bin_id,omitempty"`
	WarehouseBinName  string `json:"warehouse_bin_name" bson:"warehouse_bin_name,omitempty"`
}
