package model

import (
	"go.mongodb.org/mongo-driver/bson/primitive"
)

// 客户
type Customer struct {
	Id                            primitive.ObjectID `json:"_id" bson:"_id,omitempty"`
	Name                          string             `json:"name" bson:"name"`                                                         //客户名称
	Type                          string             `json:"type" bson:"type"`                                                         //客户类型：个人、企业、组织
	Code                          string             `json:"code" bson:"code"`                                                         //客户编号：分配给客户的唯一标识符或编号，用于快速识别和检索客户信息
	Image                         string             `json:"image" bson:"image"`                                                       //客户图片
	LegalRepresentative           string             `json:"legal_representative" bson:"legal_representative"`                         //法定代表人
	UnifiedSocialCreditIdentifier string             `json:"unified_social_credit_identifier" bson:"unified_social_credit_identifier"` //统一社会信用代码
	Address                       string             `json:"address" bson:"address"`                                                   //客户地址
	Contact                       string             `json:"contact" bson:"contact"`                                                   //联系方式
	Manager                       string             `json:"manager" bson:"manager"`                                                   //负责人
	Email                         string             `json:"email" bson:"email"`                                                       //Email
	Level                         int                `json:"level" bson:"level"`                                                       //客户等级
	Remark                        string             `json:"remark,optional" bson:"remark"`                                            //备注
	//以下是一些常见的客户状态示例：
	//潜在（Potential）：表示潜在的客户，即尚未正式成为系统中的活跃客户，但有潜在的合作机会。
	//活动（Active）：表示客户是当前活跃的，可以进行订单处理和交互。
	//停用（Inactive）：表示客户暂时停止使用或被禁止使用。这可能是由于付款问题、违反合同条款、暂停业务等原因导致的。
	//冻结（Frozen）：表示客户的帐户被临时冻结，通常是由于安全问题、付款问题或其他问题导致的。
	//黑名单（Blacklisted）：表示客户因违规行为或其他原因被列入黑名单，系统会限制与该客户的交互或合作。
	//合同到期（Contract Expired）：表示客户的合同已到期，需要进行续签或重新协商合同条款。
	//删除(Deleted)
	Status            string             `json:"status" bson:"status"`                         //状态
	StatusCode        string             `json:"status_code" bson:"status_code"`               //状态 code，索引和业务判断使用 ASCII 值
	IsDeleted         bool               `json:"is_deleted" bson:"is_deleted"`                 //软删除标记，避免索引依赖中文状态
	NameFingerprint   string             `json:"name_fingerprint" bson:"name_fingerprint"`     //客户名称归一化哈希，用于唯一索引
	ReceivableBalance   float64            `json:"receivable_balance" bson:"receivable_balance"`       //应收账款缓存，来源于客户流水净额的正数部分
	CreditBalance       float64            `json:"credit_balance" bson:"credit_balance"`               //客户贷项缓存，来源于客户流水净额的负数部分
	DefaultTaxMode           string             `json:"default_tax_mode" bson:"default_tax_mode,omitempty"`                   //默认计税方式：tax_unset未设置 / tax_included默认含税 / tax_excluded默认未税 / tax_mixed混合按单确认
	OperatingEntityId        string             `json:"operating_entity_id" bson:"operating_entity_id,omitempty"`             //默认我方交易主体ID
	OperatingEntityName      string             `json:"operating_entity_name" bson:"operating_entity_name,omitempty"`         //默认我方交易主体全称快照
	OperatingEntityShortName string             `json:"operating_entity_short_name" bson:"operating_entity_short_name,omitempty"` //默认我方交易主体简称快照
	ReconciledUntilDate      int64              `json:"reconciled_until_date" bson:"reconciled_until_date,omitempty"`         //已对账截至日期（Unix秒，含当日冻结）
	Creator             primitive.ObjectID `json:"creator" bson:"creator"`                             //创建人
	CreatorName       string             `json:"creator_name,optional" bson:"creator_name"`    //创建人
	CreatedAt         int64              `json:"created_at,optional" bson:"created_at"`
	UpdatedAt         int64              `json:"updated_at,optional" bson:"updated_at"`
}
