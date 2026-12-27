package model

import (
	"go.mongodb.org/mongo-driver/bson/primitive"
)

// 供应商
type Supplier struct {
	Id                            primitive.ObjectID `json:"_id" bson:"_id,omitempty"`
	Type                          string             `json:"type" bson:"type"`                                                         //供应商类型：个人、企业、组织
	Name                          string             `json:"name" bson:"name"`                                                         //供应商名称
	Code                          string             `json:"code" bson:"code"`                                                         //供应商编号：分配给供应商的唯一标识符或编号，用于快速识别和检索客户信息
	Image                         string             `json:"image" bson:"image"`                                                       //供应商图片
	LegalRepresentative           string             `json:"legal_representative" bson:"legal_representative"`                         //法定代表人
	UnifiedSocialCreditIdentifier string             `json:"unified_social_credit_identifier" bson:"unified_social_credit_identifier"` //统一社会信用代码
	Address                       string             `json:"address" bson:"address"`                                                   //供应商地址
	Manager                       string             `json:"manager" bson:"manager"`                                                   //负责人
	Contact                       string             `json:"contact" bson:"contact"`                                                   //联系方式
	Email                         string             `json:"email" bson:"email"`                                                       //Email
	Level                         int                `json:"level" bson:"level"`                                                       //供应商等级
	//以下是一些常见的供应商状态示例：
	//10.审核中（Pending Approval）：表示供应商提交了注册或变更信息，但尚未通过审核，需要系统管理员或相关人员进行审核和确认。
	//20.审核不通过（Approval Rejected）：表示供应商的注册或变更信息未通过审核，可能存在问题或不符合要求，需要供应商进行修正或重新提交。
	//30.活动（Active）：表示供应商当前处于正常状态，可以与其进行业务交互和合作。
	//40.停用（Inactive）：表示供应商被停用或暂时无法使用，可能是由于某种原因导致无法继续合作或交互。
	//50.黑名单（Blacklisted）：表示供应商因违规行为或其他原因被列入黑名单，系统会限制与该供应商的交互或合作。
	//60.合同到期（Contract Expired）：表示供应商的合同已到期，需要进行续签或重新协商合同条款。
	//100.删除(Deleted)
	Status          string             `json:"status" bson:"status"`                                  //状态
	PayableBalance      float64            `json:"payable_balance" bson:"payable_balance"`                        //应付余额（正向欠供应商款项）
	PrepaidBalance      float64            `json:"prepaid_balance" bson:"prepaid_balance"`                        //预付/抵扣余额（负向净额绝对值）
	BalanceRevision     int64              `json:"balance_revision,omitempty" bson:"balance_revision"`            //余额修订号（并发乐观锁）
	DefaultTaxMode           string             `json:"default_tax_mode" bson:"default_tax_mode,omitempty"`                   //默认计税方式：tax_unset未设置 / tax_included默认含税 / tax_excluded默认未税 / tax_mixed混合按单确认
	OperatingEntityId        string             `json:"operating_entity_id" bson:"operating_entity_id,omitempty"`             //默认我方交易主体ID
	OperatingEntityName      string             `json:"operating_entity_name" bson:"operating_entity_name,omitempty"`         //默认我方交易主体全称快照
	OperatingEntityShortName string             `json:"operating_entity_short_name" bson:"operating_entity_short_name,omitempty"` //默认我方交易主体简称快照
	ReconciledUntilDate      int64              `json:"reconciled_until_date" bson:"reconciled_until_date,omitempty"`         //已对账截至日期（Unix秒，含当日冻结）
	Remark              string             `json:"remark,optional" bson:"remark"`                                 //备注
	Creator     primitive.ObjectID `json:"creator" bson:"creator"`                    //创建人
	CreatorName string             `json:"creator_name,optional" bson:"creator_name"` //创建人
	CreatedAt   int64              `json:"created_at,optional" bson:"created_at"`
	UpdatedAt   int64              `json:"updated_at,optional" bson:"updated_at"`
}
