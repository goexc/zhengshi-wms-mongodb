package model

import "go.mongodb.org/mongo-driver/bson/primitive"

// OutboundDispatchSnapshot 记录仓库「极速开单」时的原始发货明细快照，供签收与财务核对现场差异。
type OutboundDispatchSnapshot struct {
	Index         int     `json:"index" bson:"index"`
	MaterialId    string  `json:"material_id" bson:"material_id"`
	Name          string  `json:"name" bson:"name"`
	Model         string  `json:"model" bson:"model"`
	Specification string  `json:"specification" bson:"specification"`
	Unit          string  `json:"unit" bson:"unit"`
	Quantity      float64 `json:"quantity" bson:"quantity"`
}

// 出库单
type OutboundOrder struct {
	Id primitive.ObjectID `json:"_id" bson:"_id,omitempty"`
	// 出库单状态（精简两态：已出库 -> 已签收）
	Status  string `json:"status" bson:"status"`     // 出库单状态
	IsPack  int    `json:"is_pack" bson:"is_pack"`   // 历史兼容字段
	IsWeigh int    `json:"is_weigh" bson:"is_weigh"` // 历史兼容字段
	// 出库单类型（聚焦客户出库：销售出库 / 样品出库 / 赠品出库）
	Type               string                     `json:"type" bson:"type"`                                   // 出库单类型展示文案
	TypeCode           string                     `json:"type_code" bson:"type_code"`                         // 出库单类型 code
	Code               string                     `json:"code" bson:"code"`                                   // 出库单号
	SupplierId         string                     `json:"supplier_id" bson:"supplier_id"`                     // 历史兼容字段
	SupplierName       string                     `json:"supplier_name" bson:"supplier_name"`                 // 历史兼容字段
	CustomerId               string                     `json:"customer_id" bson:"customer_id"`                                     // 客户id
	CustomerName             string                     `json:"customer_name" bson:"customer_name"`                                 // 客户名称
	OperatingEntityId        string                     `json:"operating_entity_id" bson:"operating_entity_id,omitempty"`           // 我方交易主体id
	OperatingEntityName      string                     `json:"operating_entity_name" bson:"operating_entity_name,omitempty"`       // 我方交易主体全称快照
	OperatingEntityShortName string                     `json:"operating_entity_short_name" bson:"operating_entity_short_name,omitempty"` // 我方交易主体简称快照
	CarrierId                string                     `json:"carrier_id" bson:"carrier_id,omitempty"`                             // 承运商id
	CarrierName        string                     `json:"carrier_name" bson:"carrier_name,omitempty"`         // 承运商名称
	CarrierCost        float64                    `json:"carrier_cost" bson:"carrier_cost"`                   // 运费
	OtherCost          float64                    `json:"other_cost" bson:"other_cost"`                       // 其他费用
	TotalAmount        float64                    `json:"total_amount" bson:"total_amount"`                   // 物料总金额
	TaxMode            string                     `json:"tax_mode" bson:"tax_mode,omitempty"`                 // 表头默认计税方式：tax_included / tax_excluded
	TaxableAmountMinor int64                      `json:"taxable_amount_minor" bson:"taxable_amount_minor"`   // 应开票池总额（整数分，含税行合计）
	UnpricedLineCount  int                        `json:"unpriced_line_count" bson:"unpriced_line_count"`     // 未定价物料行数
	InventoryDeducted  bool                       `json:"inventory_deducted" bson:"inventory_deducted"`       // 是否实际扣减过库存（新单均为false）
	LockFlags          []string                   `json:"lock_flags" bson:"lock_flags,omitempty"`             // 人工锁标记：reconciled/invoiced/paid
	LockedAt           int64                      `json:"locked_at" bson:"locked_at,omitempty"`               // 最近锁定时间
	LockedBy           string                     `json:"locked_by" bson:"locked_by,omitempty"`               // 最近锁定人
	LockRemark         string                     `json:"lock_remark" bson:"lock_remark,omitempty"`           // 锁定备注
	PriceStatus        string                     `json:"price_status" bson:"price_status"`                   // 定价状态：unpriced、partial_priced、fully_priced
	ArStatus           string                     `json:"ar_status" bson:"ar_status"`                         // 应收状态：pending、posted、adjusted、not_applicable
	FinanceStatus      string                     `json:"finance_status" bson:"finance_status,omitempty"`     // 财务核验状态：pending_review、approved（空值兼容老单视作approved）
	RevisionNo         int64                      `json:"revision_no" bson:"revision_no"`                     // 修订号与乐观锁
	DispatchMaterials  []OutboundDispatchSnapshot `json:"dispatch_materials" bson:"dispatch_materials,omitempty"` // 极速开单时的原始明细快照
	DeliveryChanged    bool                       `json:"delivery_changed" bson:"delivery_changed"`           // 签收实交明细相对开单快照是否有增删改量
	DeliveryHasMark    bool                       `json:"delivery_has_mark" bson:"delivery_has_mark"`         // 发货员勾选纸质单据有涂改需财务重点核对
	DeliveryRemark     string                     `json:"delivery_remark" bson:"delivery_remark,omitempty"`   // 现场签收备注
	DeliveredBy        string                     `json:"delivered_by" bson:"delivered_by,omitempty"`         // 签收提交人
	ApprovedAt         int64                      `json:"approved_at" bson:"approved_at,omitempty"`           // 财务核价审核通过时间
	ApprovedBy         string                     `json:"approved_by" bson:"approved_by,omitempty"`           // 财务核价审核人
	RejectReason       string                     `json:"reject_reason" bson:"reject_reason,omitempty"`       // 最近一次财务退回重签原因
	Remark             string                     `json:"remark" bson:"remark"`                               // 备注
	Annex              string                     `json:"annex" bson:"annex"`                                 // 附件（逗号分隔相对key）
	CreatorId          string                     `json:"creator_id" bson:"creator_id"`                       // 创建人id
	CreatorName        string                     `json:"creator_name" bson:"creator_name"`                   // 创建人名称
	ConfirmTime        int64                      `json:"confirm_time" bson:"confirm_time"`                   // 历史兼容时间
	PickingTime        int64                      `json:"picking_time" bson:"picking_time"`                   // 历史兼容时间
	PackingTime        int64                      `json:"packing_time" bson:"packing_time"`                   // 历史兼容时间
	WeighingTime       int64                      `json:"weighing_time" bson:"weighing_time"`                 // 历史兼容时间
	DepartureTime      int64                      `json:"departure_time" bson:"departure_time"`               // 出库时间
	ReceiptTime        int64                      `json:"receipt_time" bson:"receipt_time"`                   // 签收时间
	CreatedAt          int64                      `json:"created_at" bson:"created_at"`
	UpdatedAt          int64                      `json:"updated_at" bson:"updated_at"`
}
