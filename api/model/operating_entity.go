package model

import "go.mongodb.org/mongo-driver/bson/primitive"

// OperatingEntity 企业经营主体（我方多法人/多开票/多业务主体档案）
type OperatingEntity struct {
	Id                            primitive.ObjectID `json:"_id" bson:"_id,omitempty"`
	Code                          string             `json:"code" bson:"code"`                                                         // 主体编码（非空唯一）
	Name                          string             `json:"name" bson:"name"`                                                         // 经营主体全称（送货单/对账单/开票抬头）
	ShortName                     string             `json:"short_name" bson:"short_name"`                                             // 主体简称（列表/下拉展示，为空时回退全称）
	TaxpayerType                  string             `json:"taxpayer_type" bson:"taxpayer_type"`                                       // general_taxpayer / small_scale / individual / other
	UnifiedSocialCreditIdentifier string             `json:"unified_social_credit_identifier" bson:"unified_social_credit_identifier"` // 统一社会信用代码/税号
	LegalRepresentative           string             `json:"legal_representative" bson:"legal_representative"`                         // 法定代表人
	Address                       string             `json:"address" bson:"address"`                                                   // 地址
	Contact                       string             `json:"contact" bson:"contact"`                                                   // 联系电话
	BankName                      string             `json:"bank_name" bson:"bank_name"`                                               // 开户行
	BankAccount                   string             `json:"bank_account" bson:"bank_account"`                                         // 银行账号
	IsDefault                     bool               `json:"is_default" bson:"is_default"`                                             // 是否默认主体（全库至多 1 条启用记录为 true）
	Status                        string             `json:"status" bson:"status"`                                                     // active / disabled
	SortId                        int64              `json:"sort_id" bson:"sort_id"`                                                   // 排序号（越小越靠前）
	Remark                        string             `json:"remark" bson:"remark"`                                                     // 备注
	IsDeleted                     bool               `json:"is_deleted" bson:"is_deleted"`                                             // 软删除标记
	NameFingerprint               string             `json:"name_fingerprint" bson:"name_fingerprint"`                                 // 名称归一化指纹
	Creator                       string             `json:"creator" bson:"creator"`                                                   // 创建人ID
	CreatorName                   string             `json:"creator_name" bson:"creator_name"`                                         // 创建人姓名
	Editor                        string             `json:"editor" bson:"editor"`                                                     // 修改人ID
	EditorName                    string             `json:"editor_name" bson:"editor_name"`                                           // 修改人姓名
	CreatedAt                     int64              `json:"created_at" bson:"created_at"`
	UpdatedAt                     int64              `json:"updated_at" bson:"updated_at"`
}
