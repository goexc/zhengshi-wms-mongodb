package model

import "go.mongodb.org/mongo-driver/bson/primitive"

// PartnerTransaction 是供应商/承运商应付账款的财务流水（对应 supplier_transaction / carrier_transaction）。
// 余额由 confirmed 流水汇总得到，伙伴文档上的 payable_balance 与 prepaid_balance 为查询缓存。
type PartnerTransaction struct {
	Id              primitive.ObjectID `json:"_id" bson:"_id,omitempty"`
	PartnerType     string             `json:"partner_type" bson:"partner_type"`         // supplier / carrier
	PartnerId       string             `json:"partner_id" bson:"partner_id"`             // 供应商或承运商 ID
	PartnerName     string             `json:"partner_name" bson:"partner_name"`         // 伙伴名称快照
	Type            string             `json:"type" bson:"type"`                         // 交易类型展示文案
	TransactionType string             `json:"transaction_type" bson:"transaction_type"` // opening_ap / purchase_ap / freight_ap / payment / return_debit / manual_adjustment
	Direction       string             `json:"direction" bson:"direction"`               // payable_increase / payable_decrease
	Status          string             `json:"status" bson:"status"`                     // confirmed / reversed / voided
	Code            string             `json:"code" bson:"code"`                         // 流水编号
	SourceType      string             `json:"source_type" bson:"source_type"`           // manual / inbound_receipt / outbound_order
	SourceId        string             `json:"source_id" bson:"source_id"`               // 来源单据 ID
	SourceCode      string             `json:"source_code" bson:"source_code"`           // 来源单据编号
	IdempotencyKey  string             `json:"idempotency_key" bson:"idempotency_key"`   // 幂等键
	RequestHash     string             `json:"-" bson:"request_hash,omitempty"`          // 请求内容指纹
	Amount          float64            `json:"amount" bson:"amount"`                     // 交易金额（恒为正）
	Annex           string             `json:"annex" bson:"annex"`                       // 附件路径（逗号分隔）
	Remark          string             `json:"remark" bson:"remark"`                     // 备注
	Time            int64              `json:"time" bson:"time"`                         // 业务时间（Unix 秒）
	Creator         string             `json:"creator" bson:"creator"`                   // 创建人 ID
	CreatorName     string             `json:"creator_name" bson:"creator_name"`         // 创建人姓名
	CreatedAt       int64              `json:"created_at" bson:"created_at"`
	UpdatedAt       int64              `json:"updated_at" bson:"updated_at"`
}
