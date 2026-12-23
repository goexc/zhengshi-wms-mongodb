package api

import (
	"bytes"
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"mime/multipart"
	"net/http"
	"net/url"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"sync/atomic"
	"time"
)

type Client struct {
	baseURL        string
	mu             sync.RWMutex
	token          string
	http           *http.Client
	logger         Logger
	onUnauthorized func()
	operationMu    sync.RWMutex
	onOperation    OperationObserver
	requestSeq     atomic.Uint64
}

type Logger interface {
	Printf(format string, args ...any)
}

// OperationEvent describes one non-query request made by the authenticated
// client. It intentionally contains no token, request body or response body.
type OperationEvent struct {
	ID          string
	Method      string
	Path        string
	KeyField    string
	BusinessKey string
	StartedAt   time.Time
	FinishedAt  time.Time
	Outcome     string
	Message     string
}

type OperationObserver func(OperationEvent)

const (
	OperationPending   = "pending"
	OperationSucceeded = "success"
	OperationFailed    = "failed"
	OperationUnknown   = "unknown"
)

type envelope struct {
	Code int             `json:"code"`
	Msg  string          `json:"msg"`
	Data json.RawMessage `json:"data"`
}

type LoginData struct {
	Name           string `json:"name"`
	Mobile         string `json:"mobile"`
	DepartmentName string `json:"department_name"`
	Token          string `json:"token"`
	Exp            int64  `json:"exp"`
}

type Profile struct {
	Name           string `json:"name"`
	Sex            string `json:"sex"`
	DepartmentID   string `json:"department_id"`
	DepartmentName string `json:"department_name"`
	Mobile         string `json:"mobile"`
	Email          string `json:"email"`
	Status         string `json:"status"`
	Avatar         string `json:"avatar"`
	Remark         string `json:"remark"`
	CreatedAt      int64  `json:"created_at"`
	UpdatedAt      int64  `json:"updated_at"`
}

type Menu struct {
	ID       string `json:"id"`
	Name     string `json:"name"`
	Path     string `json:"path"`
	Type     int64  `json:"type"`
	Children []Menu `json:"children"`
}

type Perms struct {
	Menus   []Menu   `json:"menus"`
	Buttons []Button `json:"buttons"`
}

type Button struct {
	Name  string `json:"name"`
	Perms string `json:"perms"`
}

type Material struct {
	ID               string  `json:"id"`
	Image            string  `json:"image"`
	CategoryID       string  `json:"category_id"`
	CategoryName     string  `json:"category_name"`
	Name             string  `json:"name"`
	Model            string  `json:"model"`
	Material         string  `json:"material"`
	Specification    string  `json:"specification"`
	SurfaceTreatment string  `json:"surface_treatment"`
	StrengthGrade    string  `json:"strength_grade"`
	Quantity         float64 `json:"quantity"`
	Unit             string  `json:"unit"`
	Remark           string  `json:"remark"`
	Creator          string  `json:"creator"`
	CreatorName      string  `json:"creator_name"`
	CreatedAt        int64   `json:"created_at"`
	UpdatedAt        int64   `json:"updated_at"`
}

type MaterialPage struct {
	Total int64      `json:"total"`
	List  []Material `json:"list"`
}

type MaterialFilters struct {
	Name             string
	CategoryID       string
	Material         string
	Specification    string
	Model            string
	SurfaceTreatment string
	StrengthGrade    string
}

type InboundMaterial struct {
	Index             int     `json:"index"`
	ID                string  `json:"id"`
	Name              string  `json:"name"`
	Model             string  `json:"model"`
	Specification     string  `json:"specification"`
	Unit              string  `json:"unit"`
	Price             float64 `json:"price"`
	TaxMode           string  `json:"tax_mode"`
	BillableAmount    float64 `json:"billable_amount"`
	Quantity          float64 `json:"quantity"`
	EstimatedQuantity float64 `json:"estimated_quantity"`
	ActualQuantity    float64 `json:"actual_quantity"`
	Status            string  `json:"status"`
}

type InboundReceipt struct {
	ID                string            `json:"id"`
	Code              string            `json:"code"`
	Status            string            `json:"status"`
	Type              string            `json:"type"`
	TypeCode          string            `json:"type_code"`
	SupplierID        string            `json:"supplier_id"`
	SupplierName      string            `json:"supplier_name"`
	CustomerID        string            `json:"customer_id"`
	CustomerName      string            `json:"customer_name"`
	CarrierID         string            `json:"carrier_id"`
	CarrierName       string            `json:"carrier_name"`
	CarrierCost       float64           `json:"carrier_cost"`
	OtherCost         float64           `json:"other_cost"`
	ReceivingDate     int64             `json:"receiving_date"`
	TotalAmount       float64           `json:"total_amount"`
	TaxMode           string            `json:"tax_mode"`
	TaxableAmount     float64           `json:"taxable_amount"`
	UnpricedLineCount int               `json:"unpriced_line_count"`
	PriceStatus       string            `json:"price_status"`
	LedgerStatus      string            `json:"ledger_status"`
	FinanceStatus     string            `json:"finance_status"`
	ApprovedAt        int64             `json:"approved_at"`
	ApprovedBy        string            `json:"approved_by"`
	RejectReason      string            `json:"reject_reason"`
	RevisionNo        int64             `json:"revision_no"`
	LockFlags         []string          `json:"lock_flags"`
	HasLegacyRecords  bool              `json:"has_legacy_records"`
	CreatorName       string            `json:"creator_name"`
	CreatedAt         int64             `json:"created_at"`
	Materials         []InboundMaterial `json:"materials"`
	Annex             []string          `json:"annex"`
	Remark            string            `json:"remark"`
}

type InboundPage struct {
	Total int64            `json:"total"`
	List  []InboundReceipt `json:"list"`
}

type InboundFilters struct {
	Code           string
	Status         string
	FinanceStatus  string
	PendingFinance int
	PriceStatus    string
	Type           string
	Model          string
	SupplierID     string
	CustomerID     string
	StartTime      int64
	EndTime        int64
	IncludeAutoIn  bool
}

type InboundSimpleMaterial struct {
	MaterialID string  `json:"material_id"`
	Quantity   float64 `json:"quantity"`
}

type InboundPricedMaterial struct {
	MaterialID string  `json:"material_id"`
	Quantity   float64 `json:"quantity"`
	Price      float64 `json:"price"`
	TaxMode    string  `json:"tax_mode,omitempty"`
}

type InboundReceiptAddRequest struct {
	Code          string                  `json:"code,omitempty"`
	Type          string                  `json:"type"`
	SupplierID    string                  `json:"supplier_id,omitempty"`
	CustomerID    string                  `json:"customer_id,omitempty"`
	ReceivingDate int64                   `json:"receiving_date,omitempty"`
	Materials     []InboundSimpleMaterial `json:"materials"`
	Annex         []string                `json:"annex,omitempty"`
	Remark        string                  `json:"remark,omitempty"`
}

type InboundReceiptCreateData struct {
	ID   string `json:"id"`
	Code string `json:"code"`
}

type InboundReceiptUpdateRequest struct {
	ID            string                  `json:"id"`
	RevisionNo    int64                   `json:"revision_no,omitempty"`
	Type          string                  `json:"type"`
	SupplierID    string                  `json:"supplier_id,omitempty"`
	CustomerID    string                  `json:"customer_id,omitempty"`
	ReceivingDate int64                   `json:"receiving_date,omitempty"`
	Materials     []InboundSimpleMaterial `json:"materials"`
	Annex         []string                `json:"annex,omitempty"`
	Remark        string                  `json:"remark,omitempty"`
}

type InboundFastRequest struct {
	Code          string                  `json:"code,omitempty"`
	Type          string                  `json:"type"`
	SupplierID    string                  `json:"supplier_id,omitempty"`
	CustomerID    string                  `json:"customer_id,omitempty"`
	ReceivingDate int64                   `json:"receiving_date"`
	TaxMode       string                  `json:"tax_mode,omitempty"`
	CarrierID     string                  `json:"carrier_id,omitempty"`
	CarrierCost   float64                 `json:"carrier_cost,omitempty"`
	OtherCost     float64                 `json:"other_cost,omitempty"`
	Annex         []string                `json:"annex,omitempty"`
	Remark        string                  `json:"remark,omitempty"`
	Materials     []InboundPricedMaterial `json:"materials"`
}

type InboundFinanceApproveRequest struct {
	ID            string                  `json:"id"`
	RevisionNo    int64                   `json:"revision_no,omitempty"`
	Type          string                  `json:"type,omitempty"`
	SupplierID    string                  `json:"supplier_id,omitempty"`
	CustomerID    string                  `json:"customer_id,omitempty"`
	TaxMode       string                  `json:"tax_mode,omitempty"`
	ReceivingDate int64                   `json:"receiving_date,omitempty"`
	CarrierID     string                  `json:"carrier_id,omitempty"`
	CarrierCost   float64                 `json:"carrier_cost,omitempty"`
	OtherCost     float64                 `json:"other_cost,omitempty"`
	Annex         []string                `json:"annex,omitempty"`
	Remark        string                  `json:"remark,omitempty"`
	Materials     []InboundPricedMaterial `json:"materials"`
}

type InboundFinanceRejectRequest struct {
	ID         string `json:"id"`
	RevisionNo int64  `json:"revision_no,omitempty"`
	Reason     string `json:"reason"`
}

type InboundReviseMaterial struct {
	Index   int     `json:"index"`
	ID      string  `json:"id"`
	Price   float64 `json:"price"`
	TaxMode string  `json:"tax_mode,omitempty"`
}

type InboundReviseRequest struct {
	ID         string                  `json:"id"`
	RevisionNo int64                   `json:"revision_no,omitempty"`
	TaxMode    string                  `json:"tax_mode,omitempty"`
	Reason     string                  `json:"reason,omitempty"`
	Materials  []InboundReviseMaterial `json:"materials"`
}

type InboundCorrectRequest struct {
	ID            string                  `json:"id"`
	RevisionNo    int64                   `json:"revision_no,omitempty"`
	Type          string                  `json:"type,omitempty"`
	SupplierID    string                  `json:"supplier_id,omitempty"`
	CustomerID    string                  `json:"customer_id,omitempty"`
	ReceivingDate int64                   `json:"receiving_date,omitempty"`
	TaxMode       string                  `json:"tax_mode,omitempty"`
	CarrierID     string                  `json:"carrier_id,omitempty"`
	CarrierCost   float64                 `json:"carrier_cost,omitempty"`
	OtherCost     float64                 `json:"other_cost,omitempty"`
	Annex         []string                `json:"annex,omitempty"`
	Remark        string                  `json:"remark,omitempty"`
	Reason        string                  `json:"reason"`
	Materials     []InboundPricedMaterial `json:"materials"`
}

type DocumentLockRequest struct {
	IDs    []string `json:"ids"`
	Action string   `json:"action"`
	Flags  []string `json:"flags,omitempty"`
	Remark string   `json:"remark,omitempty"`
}

type InboundRemovePreview struct {
	ID                 string  `json:"id"`
	Code               string  `json:"code"`
	Type               string  `json:"type"`
	Status             string  `json:"status"`
	FinanceStatus      string  `json:"finance_status"`
	PartnerType        string  `json:"partner_type"`
	PartnerName        string  `json:"partner_name"`
	Allowed            bool    `json:"allowed"`
	BlockReason        string  `json:"block_reason"`
	PreviewToken       string  `json:"preview_token"`
	TransactionCount   int64   `json:"transaction_count"`
	LedgerImpact       float64 `json:"ledger_impact"`
	BalanceBefore      float64 `json:"balance_before"`
	CreditBefore       float64 `json:"credit_before"`
	BalanceAfter       float64 `json:"balance_after"`
	CreditAfter        float64 `json:"credit_after"`
	LegacyReceiveCount int64   `json:"legacy_receive_count"`
}

type InboundLatestPricesRequest struct {
	Type        string   `json:"type"`
	SupplierID  string   `json:"supplier_id,omitempty"`
	CustomerID  string   `json:"customer_id,omitempty"`
	MaterialIDs []string `json:"material_ids"`
}

type InboundLatestPriceItem struct {
	MaterialID  string  `json:"material_id"`
	Price       float64 `json:"price"`
	TaxMode     string  `json:"tax_mode"`
	Source      string  `json:"source"`
	LastDate    int64   `json:"last_date"`
	AvgQuantity float64 `json:"avg_quantity"`
	Count       int64   `json:"count"`
}

type InboundRecordMaterial struct {
	ID                string  `json:"id"`
	Index             int     `json:"index"`
	Name              string  `json:"name"`
	Model             string  `json:"model"`
	Unit              string  `json:"unit"`
	ActualQuantity    float64 `json:"actual_quantity"`
	Status            string  `json:"status"`
	WarehouseName     string  `json:"warehouse_name"`
	WarehouseZoneName string  `json:"warehouse_zone_name"`
	WarehouseRackName string  `json:"warehouse_rack_name"`
	WarehouseBinName  string  `json:"warehouse_bin_name"`
}

type InboundRecord struct {
	ID               string                  `json:"id"`
	InboundReceiptID string                  `json:"inbound_receipt_id"`
	Code             string                  `json:"code"`
	CarrierName      string                  `json:"carrier_name"`
	CarrierCost      float64                 `json:"carrier_cost"`
	OtherCost        float64                 `json:"other_cost"`
	TotalAmount      float64                 `json:"total_amount"`
	ReceivingDate    int64                   `json:"receiving_date"`
	Materials        []InboundRecordMaterial `json:"materials"`
	Annex            []string                `json:"annex"`
	Remark           string                  `json:"remark"`
	CreatorName      string                  `json:"creator_name"`
	CreatedAt        int64                   `json:"created_at"`
}

type MaterialCategory struct {
	ID          string             `json:"id"`
	ParentID    string             `json:"parent_id"`
	SortID      int                `json:"sort_id"`
	Name        string             `json:"name"`
	Image       string             `json:"image"`
	Status      string             `json:"status"`
	Remark      string             `json:"remark"`
	CreatorName string             `json:"creator_name"`
	CreatedAt   int64              `json:"created_at"`
	UpdatedAt   int64              `json:"updated_at"`
	Children    []MaterialCategory `json:"children"`
}

type Supplier struct {
	ID                            string `json:"id"`
	Type                          string `json:"type"`
	Name                          string `json:"name"`
	Code                          string `json:"code"`
	Image                         string `json:"image"`
	LegalRepresentative           string `json:"legal_representative"`
	UnifiedSocialCreditIdentifier string `json:"unified_social_credit_identifier"`
	Address                       string `json:"address"`
	Contact                       string `json:"contact"`
	Manager                       string `json:"manager"`
	Level                         int    `json:"level"`
	Email                         string `json:"email"`
	Remark                        string  `json:"remark"`
	Status                        string  `json:"status"`
	PayableBalance                float64 `json:"payable_balance"`
	PrepaidBalance                float64 `json:"prepaid_balance"`
	CreateBy                      string  `json:"create_by"`
	CreatedAt                     int64   `json:"created_at"`
	UpdatedAt                     int64   `json:"updated_at"`
}

type SupplierPage struct {
	Total int64      `json:"total"`
	List  []Supplier `json:"list"`
}

type Customer struct {
	ID                            string  `json:"id"`
	Type                          string  `json:"type"`
	Name                          string  `json:"name"`
	Code                          string  `json:"code"`
	Image                         string  `json:"image"`
	LegalRepresentative           string  `json:"legal_representative"`
	UnifiedSocialCreditIdentifier string  `json:"unified_social_credit_identifier"`
	Address                       string  `json:"address"`
	Contact                       string  `json:"contact"`
	Manager                       string  `json:"manager"`
	Email                         string  `json:"email"`
	Remark                        string  `json:"remark"`
	Status                        string  `json:"status"`
	ReceivableBalance             float64 `json:"receivable_balance"`
	CreditBalance                 float64 `json:"credit_balance"`
	CreateBy                      string  `json:"create_by"`
	CreatedAt                     int64   `json:"created_at"`
	UpdatedAt                     int64   `json:"updated_at"`
}

type CustomerPage struct {
	Total int64      `json:"total"`
	List  []Customer `json:"list"`
}

type Carrier struct {
	ID                            string `json:"id"`
	Type                          string `json:"type"`
	Name                          string `json:"name"`
	Code                          string `json:"code"`
	Image                         string `json:"image"`
	LegalRepresentative           string `json:"legal_representative"`
	UnifiedSocialCreditIdentifier string `json:"unified_social_credit_identifier"`
	Address                       string `json:"address"`
	Contact                       string `json:"contact"`
	Manager                       string `json:"manager"`
	Email                         string `json:"email"`
	Remark                        string  `json:"remark"`
	Status                        string  `json:"status"`
	PayableBalance                float64 `json:"payable_balance"`
	PrepaidBalance                float64 `json:"prepaid_balance"`
	CreateBy                      string  `json:"create_by"`
	CreatedAt                     int64   `json:"created_at"`
	UpdatedAt                     int64   `json:"updated_at"`
}

type CarrierPage struct {
	Total int64     `json:"total"`
	List  []Carrier `json:"list"`
}

type PartnerFilters struct {
	Name    string
	Code    string
	Manager string
	Contact string
	Email   string
	Level   int
}

type OutboundFilters struct {
	Code           string
	Status         string
	Type           string
	PriceStatus    string
	FinanceStatus  string
	PendingFinance int
	Model          string
	CustomerID     string
	StartTime      int64
	EndTime        int64
}

type OutboundDispatchSnapshot struct {
	Index         int     `json:"index"`
	MaterialID    string  `json:"material_id"`
	Name          string  `json:"name"`
	Model         string  `json:"model"`
	Specification string  `json:"specification"`
	Unit          string  `json:"unit"`
	Quantity      float64 `json:"quantity"`
}

type OutboundOrder struct {
	ID                string                     `json:"id"`
	Code              string                     `json:"code"`
	Status            string                     `json:"status"`
	Type              string                     `json:"type"`
	SupplierID        string                     `json:"supplier_id"`
	SupplierName      string                     `json:"supplier_name"`
	CustomerID        string                     `json:"customer_id"`
	CustomerName      string                     `json:"customer_name"`
	CarrierID         string                     `json:"carrier_id"`
	CarrierName       string                     `json:"carrier_name"`
	CarrierCost       float64                    `json:"carrier_cost"`
	OtherCost         float64                    `json:"other_cost"`
	DepartureTime     int64                      `json:"departure_time"`
	ReceiptTime       int64                      `json:"receipt_time"`
	TotalAmount       float64                    `json:"total_amount"`
	TaxMode           string                     `json:"tax_mode"`
	TaxableAmount     float64                    `json:"taxable_amount"`
	UnpricedLineCount int                        `json:"unpriced_line_count"`
	PriceStatus       string                     `json:"price_status"`
	ArStatus          string                     `json:"ar_status"`
	FinanceStatus     string                     `json:"finance_status"`
	RevisionNo        int64                      `json:"revision_no"`
	InventoryDeducted bool                       `json:"inventory_deducted"`
	DeliveryChanged   bool                       `json:"delivery_changed"`
	DeliveryHasMark   bool                       `json:"delivery_has_mark"`
	DeliveryRemark    string                     `json:"delivery_remark"`
	DeliveredBy       string                     `json:"delivered_by"`
	ApprovedAt        int64                      `json:"approved_at"`
	ApprovedBy        string                     `json:"approved_by"`
	RejectReason      string                     `json:"reject_reason"`
	CreatorName       string                     `json:"creator_name"`
	CreatedAt         int64                      `json:"created_at"`
	Annex             []string                   `json:"annex"`
	Remark            string                     `json:"remark"`
	DispatchMaterials []OutboundDispatchSnapshot `json:"dispatch_materials"`
	Materials         []OutboundMaterial         `json:"materials"`
}

type OutboundPage struct {
	Total int64           `json:"total"`
	List  []OutboundOrder `json:"list"`
}

type OutboundMaterial struct {
	ID             string  `json:"id"`
	OrderCode      string  `json:"order_code"`
	MaterialID     string  `json:"material_id"`
	Index          int     `json:"index"`
	Name           string  `json:"name"`
	Model          string  `json:"model"`
	Specification  string  `json:"specification"`
	Price          float64 `json:"price"`
	TaxMode        string  `json:"tax_mode"`
	BillableAmount float64 `json:"billable_amount"`
	Quantity       float64 `json:"quantity"`
	Weight         float64 `json:"weight"`
	Unit           string  `json:"unit"`
}

type OutboundMaterialRequest struct {
	Index      int     `json:"index"`
	MaterialID string  `json:"material_id"`
	Price      float64 `json:"price"`
	Quantity   float64 `json:"quantity"`
}

type OutboundDispatchMaterial struct {
	MaterialID string  `json:"material_id"`
	Quantity   float64 `json:"quantity"`
}

type OutboundDispatchRequest struct {
	Code          string                     `json:"code,omitempty"`
	Type          string                     `json:"type"`
	CustomerID    string                     `json:"customer_id"`
	DepartureTime int64                      `json:"departure_time,omitempty"`
	Remark        string                     `json:"remark,omitempty"`
	Materials     []OutboundDispatchMaterial `json:"materials"`
}

type OutboundDispatchUpdateRequest struct {
	Code          string                     `json:"code"`
	RevisionNo    int64                      `json:"revision_no"`
	Type          string                     `json:"type"`
	CustomerID    string                     `json:"customer_id"`
	DepartureTime int64                      `json:"departure_time,omitempty"`
	Remark        string                     `json:"remark,omitempty"`
	Materials     []OutboundDispatchMaterial `json:"materials"`
}

type OutboundDispatchData struct {
	ID   string `json:"id"`
	Code string `json:"code"`
}

type OutboundCustomerMaterialItem struct {
	MaterialID       string `json:"material_id"`
	Name             string `json:"name"`
	Model            string `json:"model"`
	Specification    string `json:"specification"`
	Unit             string `json:"unit"`
	Material         string `json:"material"`
	SurfaceTreatment string `json:"surface_treatment"`
	StrengthGrade    string `json:"strength_grade"`
	LastDeliveryTime int64  `json:"last_delivery_time"`
	DeliveryCount    int64  `json:"delivery_count"`
}

type OutboundSummaryRecord struct {
	Code          string  `json:"code"`
	DepartureDate int64   `json:"departure_date"`
	ReceiptDate   int64   `json:"receipt_date"`
	ID            string  `json:"id"`
	OrderCode     string  `json:"order_code"`
	MaterialID    string  `json:"material_id"`
	Index         int     `json:"index"`
	Name          string  `json:"name"`
	Model         string  `json:"model"`
	Specification string  `json:"specification"`
	Price         float64 `json:"price"`
	Quantity      float64 `json:"quantity"`
	Weight        float64 `json:"weight"`
	Unit          string  `json:"unit"`
}

type OutboundReceiptRequest struct {
	Code            string                     `json:"code"`
	RevisionNo      int64                      `json:"revision_no,omitempty"`
	ReceiptTime     int64                      `json:"receipt_time"`
	Annex           []string                   `json:"annex,omitempty"`
	Materials       []OutboundDispatchMaterial `json:"materials,omitempty"`
	DeliveryHasMark bool                       `json:"delivery_has_mark,omitempty"`
	DeliveryRemark  string                     `json:"delivery_remark,omitempty"`
}

type OutboundCorrectMaterial struct {
	MaterialID string  `json:"material_id"`
	Price      float64 `json:"price"`
	Quantity   float64 `json:"quantity"`
	TaxMode    string  `json:"tax_mode,omitempty"`
}

type OutboundFinanceApproveRequest struct {
	Code        string                    `json:"code"`
	RevisionNo  int64                     `json:"revision_no"`
	Type        string                    `json:"type,omitempty"`
	TaxMode     string                    `json:"tax_mode,omitempty"`
	ReceiptTime int64                     `json:"receipt_time,omitempty"`
	CarrierCost float64                   `json:"carrier_cost,omitempty"`
	OtherCost   float64                   `json:"other_cost,omitempty"`
	Annex       []string                  `json:"annex,omitempty"`
	Remark      string                    `json:"remark,omitempty"`
	Materials   []OutboundCorrectMaterial `json:"materials"`
}

type OutboundFinanceRejectRequest struct {
	Code       string `json:"code"`
	RevisionNo int64  `json:"revision_no"`
	Reason     string `json:"reason"`
}

type MaterialLatestPricesRequest struct {
	CustomerID  string   `json:"customer_id"`
	MaterialIDs []string `json:"material_ids"`
}

type MaterialLatestPriceItem struct {
	MaterialID    string  `json:"material_id"`
	Price         float64 `json:"price"`
	Since         int64   `json:"since"`
	SourceType    string  `json:"source_type"`
	SourceQuoteID string  `json:"source_quote_id"`
	HasPrice      bool    `json:"has_price"`
	AvgQuantity   float64 `json:"avg_quantity"`
	DeliveryCount int64   `json:"delivery_count"`
}

type MaterialPrice struct {
	Price               float64 `json:"price"`
	Since               int64   `json:"since"`
	CustomerID          string  `json:"customer_id"`
	CustomerName        string  `json:"customer_name"`
	SourceType          string  `json:"source_type"`
	SourceQuoteID       string  `json:"source_quote_id"`
	SourceDeliveryID    string  `json:"source_delivery_id"`
	SourceValid         bool    `json:"source_valid"`
	SourceInvalidReason string  `json:"source_invalid_reason"`
}

type CustomerTransaction struct {
	ID              string  `json:"id"`
	Type            string  `json:"type"`
	TransactionType string  `json:"transaction_type"`
	Direction       string  `json:"direction"`
	Status          string  `json:"status"`
	SourceType      string  `json:"source_type"`
	SourceID        string  `json:"source_id"`
	SourceCode      string  `json:"source_code"`
	Time            int64   `json:"time"`
	Amount          float64 `json:"amount"`
	Remark          string  `json:"remark"`
	Annex           string  `json:"annex"`
}

type CustomerTransactionPage struct {
	Total int64                 `json:"total"`
	List  []CustomerTransaction `json:"list"`
}

type OutboundMaterialPrice struct {
	MaterialID string  `json:"material_id"`
	Price      float64 `json:"price"`
}

type OutboundReviseRequest struct {
	Code           string                  `json:"code"`
	CustomerID     string                  `json:"customer_id"`
	MaterialsPrice []OutboundMaterialPrice `json:"materials_price"`
}

type ImageURL struct {
	URL string `json:"url"`
}

type BusinessError struct {
	Code int
	Msg  string
}

func (e *BusinessError) Error() string { return e.Msg }

type TransportError struct {
	Err error
}

func (e *TransportError) Error() string {
	if e.Timeout() {
		return "请求线上服务超时"
	}
	return "无法连接线上服务"
}

func (e *TransportError) Unwrap() error { return e.Err }

func (e *TransportError) Timeout() bool {
	type timeoutError interface{ Timeout() bool }
	var target timeoutError
	return errors.As(e.Err, &target) && target.Timeout()
}

func newHTTPTransport() *http.Transport {
	if base, ok := http.DefaultTransport.(*http.Transport); ok && base != nil {
		cloned := base.Clone()
		cloned.MaxIdleConns = 64
		cloned.MaxIdleConnsPerHost = 16
		cloned.MaxConnsPerHost = 32
		cloned.IdleConnTimeout = 90 * time.Second
		return cloned
	}
	return &http.Transport{
		MaxIdleConns:        64,
		MaxIdleConnsPerHost: 16,
		MaxConnsPerHost:     32,
		IdleConnTimeout:     90 * time.Second,
	}
}

func NewClient(baseURL string) *Client {
	return &Client{
		baseURL: strings.TrimRight(strings.TrimSpace(baseURL), "/"),
		// Each operation applies its own deadline. Keeping the transport-level
		// timeout unset lets caller cancellation and longer file transfers work
		// without weakening the shorter deadline used by normal API requests.
		http: &http.Client{
			Transport: newHTTPTransport(),
		},
	}
}

const (
	readRequestTimeout   = 25 * time.Second
	writeRequestTimeout  = 35 * time.Second
	imageUploadTimeout   = 90 * time.Second
	imageDownloadTimeout = 60 * time.Second
	fileDownloadTimeout  = 90 * time.Second
)

func operationTimeout(method, path string) time.Duration {
	if method == http.MethodPost && path == "/images" {
		return imageUploadTimeout
	}
	if method == http.MethodGet || method == http.MethodHead {
		return readRequestTimeout
	}
	return writeRequestTimeout
}

func withOperationTimeout(ctx context.Context, timeout time.Duration) (context.Context, context.CancelFunc) {
	if ctx == nil {
		ctx = context.Background()
	}
	return context.WithTimeout(ctx, timeout)
}

func (c *Client) SetToken(token string) {
	c.mu.Lock()
	c.token = token
	c.mu.Unlock()
}

func (c *Client) SetLogger(logger Logger) {
	c.mu.Lock()
	c.logger = logger
	c.mu.Unlock()
}

func (c *Client) SetUnauthorizedHandler(handler func()) {
	c.mu.Lock()
	c.onUnauthorized = handler
	c.mu.Unlock()
}

func (c *Client) snapshotState() (string, Logger, func()) {
	c.mu.RLock()
	token, logger, onUnauthorized := c.token, c.logger, c.onUnauthorized
	c.mu.RUnlock()
	return token, logger, onUnauthorized
}
func (c *Client) SetOperationObserver(observer OperationObserver) {
	c.operationMu.Lock()
	c.onOperation = observer
	c.operationMu.Unlock()
}

func (c *Client) Login(ctx context.Context, mobile, password string) (LoginData, error) {
	var result LoginData
	err := c.do(ctx, http.MethodPost, "/auth/login", nil, map[string]string{
		"mobile": mobile, "password": password, "device_type": "windows",
	}, &result)
	if err == nil && result.Token == "" {
		err = errors.New("登录成功响应中没有 Token")
	}
	return result, err
}

func (c *Client) Profile(ctx context.Context) (Profile, error) {
	var result Profile
	return result, c.do(ctx, http.MethodGet, "/account/profile", nil, nil, &result)
}

func (c *Client) ChangeAvatar(ctx context.Context, avatarURL string) error {
	return c.do(ctx, http.MethodPatch, "/account/avatar", nil, map[string]string{
		"avatar": strings.TrimSpace(avatarURL),
	}, nil)
}

func (c *Client) Permissions(ctx context.Context) (Perms, error) {
	var result Perms
	return result, c.do(ctx, http.MethodGet, "/account/menu", nil, nil, &result)
}

func (c *Client) Materials(ctx context.Context, page, size int, filters MaterialFilters) (MaterialPage, error) {
	var result MaterialPage
	query := url.Values{"page": {fmt.Sprint(page)}, "size": {fmt.Sprint(size)}}
	setTrimmedQuery(query, "name", filters.Name)
	setTrimmedQuery(query, "category_id", filters.CategoryID)
	setTrimmedQuery(query, "material", filters.Material)
	setTrimmedQuery(query, "specification", filters.Specification)
	setTrimmedQuery(query, "model", filters.Model)
	setTrimmedQuery(query, "surface_treatment", filters.SurfaceTreatment)
	setTrimmedQuery(query, "strength_grade", filters.StrengthGrade)
	return result, c.do(ctx, http.MethodGet, "/material", query, nil, &result)
}

func (c *Client) InboundReceipts(ctx context.Context, page, size int, filters InboundFilters) (InboundPage, error) {
	var result InboundPage
	query := url.Values{"page": {fmt.Sprint(page)}, "size": {fmt.Sprint(size)}}
	setTrimmedQuery(query, "code", filters.Code)
	setTrimmedQuery(query, "status", filters.Status)
	setTrimmedQuery(query, "finance_status", filters.FinanceStatus)
	if filters.PendingFinance > 0 {
		query.Set("pending_finance", fmt.Sprint(filters.PendingFinance))
	}
	setTrimmedQuery(query, "price_status", filters.PriceStatus)
	setTrimmedQuery(query, "type", filters.Type)
	setTrimmedQuery(query, "model", filters.Model)
	setTrimmedQuery(query, "supplier_id", filters.SupplierID)
	setTrimmedQuery(query, "customer_id", filters.CustomerID)
	if filters.StartTime > 0 {
		query.Set("start_time", fmt.Sprint(filters.StartTime))
	}
	if filters.EndTime > 0 {
		query.Set("end_time", fmt.Sprint(filters.EndTime))
	}
	if filters.IncludeAutoIn {
		query.Set("include_auto_in", "true")
	}
	return result, c.do(ctx, http.MethodGet, "/inbound/receipt", query, nil, &result)
}

func (c *Client) InboundRecords(ctx context.Context, receiptID string) ([]InboundRecord, error) {
	var result []InboundRecord
	query := url.Values{"inbound_receipt_id": {receiptID}}
	return result, c.do(ctx, http.MethodGet, "/inbound/receipt/receive", query, nil, &result)
}

func (c *Client) CreateInboundReceipt(ctx context.Context, request InboundReceiptAddRequest) (InboundReceiptCreateData, error) {
	var result InboundReceiptCreateData
	return result, c.do(ctx, http.MethodPost, "/inbound/receipt", nil, request, &result)
}

func (c *Client) UpdateInboundReceipt(ctx context.Context, request InboundReceiptUpdateRequest) error {
	return c.do(ctx, http.MethodPut, "/inbound/receipt", nil, request, nil)
}

func (c *Client) CreateFastInbound(ctx context.Context, request InboundFastRequest) (InboundReceiptCreateData, error) {
	var result InboundReceiptCreateData
	return result, c.do(ctx, http.MethodPost, "/inbound/receipt/fast", nil, request, &result)
}

func (c *Client) FinanceApproveInbound(ctx context.Context, request InboundFinanceApproveRequest) error {
	return c.do(ctx, http.MethodPost, "/inbound/receipt/finance-approve", nil, request, nil)
}

func (c *Client) FinanceRejectInbound(ctx context.Context, request InboundFinanceRejectRequest) error {
	return c.do(ctx, http.MethodPost, "/inbound/receipt/finance-reject", nil, request, nil)
}

func (c *Client) ReviseInbound(ctx context.Context, request InboundReviseRequest) error {
	return c.do(ctx, http.MethodPatch, "/inbound/receipt/revise", nil, request, nil)
}

func (c *Client) CorrectInbound(ctx context.Context, request InboundCorrectRequest) error {
	return c.do(ctx, http.MethodPatch, "/inbound/receipt/correct", nil, request, nil)
}

func (c *Client) LockInbound(ctx context.Context, request DocumentLockRequest) error {
	return c.do(ctx, http.MethodPatch, "/inbound/receipt/lock", nil, request, nil)
}

func (c *Client) PreviewDeleteInbound(ctx context.Context, receiptID string) (InboundRemovePreview, error) {
	var result InboundRemovePreview
	query := url.Values{"id": {strings.TrimSpace(receiptID)}}
	return result, c.do(ctx, http.MethodGet, "/inbound/receipt/remove-preview", query, nil, &result)
}

func (c *Client) DeleteInboundReceipt(ctx context.Context, receiptID string) error {
	return c.DeleteInboundReceiptWithToken(ctx, receiptID, "")
}

func (c *Client) DeleteInboundReceiptWithToken(ctx context.Context, receiptID, previewToken string) error {
	query := url.Values{"id": {strings.TrimSpace(receiptID)}}
	setTrimmedQuery(query, "preview_token", previewToken)
	return c.do(ctx, http.MethodDelete, "/inbound/receipt", query, nil, nil)
}

func (c *Client) InboundLatestPrices(ctx context.Context, request InboundLatestPricesRequest) ([]InboundLatestPriceItem, error) {
	var result []InboundLatestPriceItem
	return result, c.do(ctx, http.MethodPost, "/inbound/receipt/latest-prices", nil, request, &result)
}

func (c *Client) FindInboundReceipt(ctx context.Context, receiptID, code string) (InboundReceipt, bool, error) {
	receiptID = strings.TrimSpace(receiptID)
	code = strings.TrimSpace(code)
	result, err := c.InboundReceipts(ctx, 1, 100, InboundFilters{Code: code})
	if err != nil {
		return InboundReceipt{}, false, err
	}
	for _, receipt := range result.List {
		idMatches := receiptID == "" || strings.TrimSpace(receipt.ID) == receiptID
		codeMatches := code == "" || strings.EqualFold(strings.TrimSpace(receipt.Code), code)
		if idMatches && codeMatches {
			return receipt, true, nil
		}
	}
	return InboundReceipt{}, false, nil
}

func (c *Client) MaterialCategories(ctx context.Context) ([]MaterialCategory, error) {
	var result []MaterialCategory
	return result, c.do(ctx, http.MethodGet, "/material/category", nil, nil, &result)
}

func (c *Client) Suppliers(ctx context.Context) ([]Supplier, error) {
	var result SupplierPage
	err := c.do(ctx, http.MethodGet, "/supplier/list", nil, nil, &result)
	return result.List, err
}

func (c *Client) Customers(ctx context.Context) ([]Customer, error) {
	var result CustomerPage
	err := c.do(ctx, http.MethodGet, "/customer/list", nil, nil, &result)
	return result.List, err
}

func (c *Client) Carriers(ctx context.Context) ([]Carrier, error) {
	const (
		pageSize = 100
		maxPages = 20
	)
	var all []Carrier
	for page := 1; page <= maxPages; page++ {
		var result CarrierPage
		query := url.Values{"page": {fmt.Sprint(page)}, "size": {fmt.Sprint(pageSize)}}
		if err := c.do(ctx, http.MethodGet, "/carrier", query, nil, &result); err != nil {
			return nil, err
		}
		all = append(all, result.List...)
		if len(result.List) == 0 || int64(len(all)) >= result.Total || len(result.List) < pageSize {
			break
		}
	}
	return all, nil
}

func (c *Client) SupplierDirectory(ctx context.Context, page, size int, filters PartnerFilters) (SupplierPage, error) {
	var result SupplierPage
	query := partnerQuery(page, size, filters, true)
	return result, c.do(ctx, http.MethodGet, "/supplier", query, nil, &result)
}

func (c *Client) CustomerDirectory(ctx context.Context, page, size int, filters PartnerFilters) (CustomerPage, error) {
	var result CustomerPage
	query := partnerQuery(page, size, filters, false)
	return result, c.do(ctx, http.MethodGet, "/customer", query, nil, &result)
}

func (c *Client) CarrierDirectory(ctx context.Context, page, size int, filters PartnerFilters) (CarrierPage, error) {
	var result CarrierPage
	query := partnerQuery(page, size, filters, false)
	return result, c.do(ctx, http.MethodGet, "/carrier", query, nil, &result)
}

func partnerQuery(page, size int, filters PartnerFilters, includeLevel bool) url.Values {
	query := url.Values{"page": {fmt.Sprint(page)}, "size": {fmt.Sprint(size)}}
	setTrimmedQuery(query, "name", filters.Name)
	setTrimmedQuery(query, "code", filters.Code)
	setTrimmedQuery(query, "manager", filters.Manager)
	setTrimmedQuery(query, "contact", filters.Contact)
	setTrimmedQuery(query, "email", filters.Email)
	if includeLevel && filters.Level > 0 {
		query.Set("level", fmt.Sprint(filters.Level))
	}
	return query
}

func (c *Client) OutboundOrders(ctx context.Context, page, size int, filters OutboundFilters) (OutboundPage, error) {
	var result OutboundPage
	query := url.Values{
		"page": {fmt.Sprint(page)},
		"size": {fmt.Sprint(size)},
	}
	setTrimmedQuery(query, "code", filters.Code)
	setTrimmedQuery(query, "status", filters.Status)
	setTrimmedQuery(query, "type", filters.Type)
	setTrimmedQuery(query, "price_status", filters.PriceStatus)
	setTrimmedQuery(query, "finance_status", filters.FinanceStatus)
	if filters.PendingFinance > 0 {
		query.Set("pending_finance", fmt.Sprint(filters.PendingFinance))
	}
	setTrimmedQuery(query, "model", filters.Model)
	setTrimmedQuery(query, "customer_id", filters.CustomerID)
	if filters.StartTime > 0 {
		query.Set("start_time", fmt.Sprint(filters.StartTime))
	}
	if filters.EndTime > 0 {
		query.Set("end_time", fmt.Sprint(filters.EndTime))
	}
	return result, c.do(ctx, http.MethodGet, "/outbound/page", query, nil, &result)
}

func (c *Client) OutboundMaterials(ctx context.Context, orderCode string) ([]OutboundMaterial, error) {
	var result []OutboundMaterial
	query := url.Values{"order_code": {strings.TrimSpace(orderCode)}}
	return result, c.do(ctx, http.MethodGet, "/outbound/materials", query, nil, &result)
}

func (c *Client) OutboundCustomerMaterials(ctx context.Context, customerID, keyword string, limit int) ([]OutboundCustomerMaterialItem, error) {
	var result []OutboundCustomerMaterialItem
	query := url.Values{"customer_id": {strings.TrimSpace(customerID)}}
	setTrimmedQuery(query, "keyword", keyword)
	if limit > 0 {
		query.Set("limit", fmt.Sprint(limit))
	}
	return result, c.do(ctx, http.MethodGet, "/outbound/customer-materials", query, nil, &result)
}

func (c *Client) DispatchOutbound(ctx context.Context, request OutboundDispatchRequest) (OutboundDispatchData, error) {
	var result OutboundDispatchData
	return result, c.do(ctx, http.MethodPost, "/outbound/dispatch", nil, request, &result)
}

func (c *Client) UpdateDispatchOutbound(ctx context.Context, request OutboundDispatchUpdateRequest) error {
	return c.do(ctx, http.MethodPatch, "/outbound/dispatch", nil, request, nil)
}

type OutboundRemovePreview struct {
	ID                  string  `json:"id"`
	Code                string  `json:"code"`
	CustomerName        string  `json:"customer_name"`
	Status              string  `json:"status"`
	Allowed             bool    `json:"allowed"`
	BlockReason         string  `json:"block_reason"`
	PreviewToken        string  `json:"preview_token"`
	TransactionCount    int64   `json:"transaction_count"`
	ReceivableReduction float64 `json:"receivable_reduction"`
	ReceivableBefore    float64 `json:"receivable_before"`
	CreditBefore        float64 `json:"credit_before"`
	ReceivableAfter     float64 `json:"receivable_after"`
	CreditAfter         float64 `json:"credit_after"`
}

func (c *Client) PreviewDeleteOutbound(ctx context.Context, orderID string) (OutboundRemovePreview, error) {
	var result OutboundRemovePreview
	query := url.Values{"id": {strings.TrimSpace(orderID)}}
	return result, c.do(ctx, http.MethodGet, "/outbound/remove-preview", query, nil, &result)
}

func (c *Client) DeleteOutbound(ctx context.Context, orderID string) error {
	return c.DeleteOutboundWithToken(ctx, orderID, "")
}

func (c *Client) DeleteOutboundWithToken(ctx context.Context, orderID, previewToken string) error {
	query := url.Values{"id": {strings.TrimSpace(orderID)}}
	setTrimmedQuery(query, "preview_token", previewToken)
	return c.do(ctx, http.MethodDelete, "/outbound", query, nil, nil)
}

func (c *Client) MaterialPrices(ctx context.Context, materialID, customerID string) ([]MaterialPrice, error) {
	var result []MaterialPrice
	query := url.Values{"material_id": {strings.TrimSpace(materialID)}}
	setTrimmedQuery(query, "customer_id", customerID)
	return result, c.do(ctx, http.MethodGet, "/material/price", query, nil, &result)
}

func (c *Client) CustomerTransactions(ctx context.Context, customerID string, page, size int) (CustomerTransactionPage, error) {
	var result CustomerTransactionPage
	query := url.Values{
		"customer_id": {strings.TrimSpace(customerID)},
		"page":        {fmt.Sprint(page)},
		"size":        {fmt.Sprint(size)},
	}
	return result, c.do(ctx, http.MethodGet, "/customer/transaction", query, nil, &result)
}

func (c *Client) OutboundSummary(ctx context.Context, customerID string, startDate, endDate int64) ([]OutboundSummaryRecord, error) {
	var result []OutboundSummaryRecord
	query := url.Values{
		"customer_id": {strings.TrimSpace(customerID)},
		"start_date":  {fmt.Sprint(startDate)},
		"end_date":    {fmt.Sprint(endDate)},
	}
	return result, c.do(ctx, http.MethodGet, "/outbound/summary", query, nil, &result)
}

func (c *Client) FindOutboundByCode(ctx context.Context, code string) (OutboundOrder, error) {
	result, found, err := c.FindOutbound(ctx, "", code)
	if err != nil {
		return OutboundOrder{}, err
	}
	if !found {
		return OutboundOrder{}, fmt.Errorf("未查询到出库单 %s", strings.TrimSpace(code))
	}
	return result, nil
}

func (c *Client) FindOutbound(ctx context.Context, orderID, code string) (OutboundOrder, bool, error) {
	orderID = strings.TrimSpace(orderID)
	code = strings.TrimSpace(code)
	result, err := c.OutboundOrders(ctx, 1, 50, OutboundFilters{Code: code})
	if err != nil {
		return OutboundOrder{}, false, err
	}
	for _, order := range result.List {
		codeMatches := code == "" || strings.EqualFold(strings.TrimSpace(order.Code), code)
		idMatches := orderID == "" || strings.TrimSpace(order.ID) == orderID
		if codeMatches && idMatches {
			return order, true, nil
		}
	}
	return OutboundOrder{}, false, nil
}

func (c *Client) ReceiptOutbound(ctx context.Context, request OutboundReceiptRequest) error {
	return c.do(ctx, http.MethodPatch, "/outbound/receipt", nil, request, nil)
}

func (c *Client) FinanceApproveOutbound(ctx context.Context, request OutboundFinanceApproveRequest) error {
	return c.do(ctx, http.MethodPost, "/outbound/finance-approve", nil, request, nil)
}

func (c *Client) FinanceRejectOutbound(ctx context.Context, request OutboundFinanceRejectRequest) error {
	return c.do(ctx, http.MethodPost, "/outbound/finance-reject", nil, request, nil)
}

func (c *Client) ReviseOutbound(ctx context.Context, request OutboundReviseRequest) error {
	return c.do(ctx, http.MethodPatch, "/outbound/revise", nil, request, nil)
}

func (c *Client) LatestMaterialPrices(ctx context.Context, customerID string, materialIDs []string) ([]MaterialLatestPriceItem, error) {
	var result []MaterialLatestPriceItem
	req := MaterialLatestPricesRequest{CustomerID: strings.TrimSpace(customerID), MaterialIDs: materialIDs}
	return result, c.do(ctx, http.MethodPost, "/material/price/latest", nil, req, &result)
}

func (c *Client) UploadImage(ctx context.Context, filePath string) (string, error) {
	return c.UploadScopedImage(ctx, filePath, "")
}

func (c *Client) UploadScopedImage(ctx context.Context, filePath, scope string) (string, error) {
	file, err := os.Open(filePath)
	if err != nil {
		return "", err
	}
	defer file.Close()

	var body bytes.Buffer
	writer := multipart.NewWriter(&body)
	if strings.TrimSpace(scope) != "" {
		if err = writer.WriteField("scope", strings.TrimSpace(scope)); err != nil {
			return "", err
		}
	}
	part, err := writer.CreateFormFile("files", filepath.Base(filePath))
	if err != nil {
		return "", err
	}
	if _, err = io.Copy(part, file); err != nil {
		return "", err
	}
	if err = writer.Close(); err != nil {
		return "", err
	}

	var result ImageURL
	err = c.doWithContentType(ctx, http.MethodPost, "/images", writer.FormDataContentType(), &body, &result)
	return result.URL, err
}

const maxImageDownloadBytes = 25 << 20

func ResolveImageURL(baseURL, reference string) (string, error) {
	reference = strings.TrimSpace(reference)
	if reference == "" {
		return "", errors.New("图片地址为空")
	}
	ref, err := url.Parse(reference)
	if err != nil {
		return "", fmt.Errorf("图片地址无效: %w", err)
	}
	if ref.IsAbs() {
		if ref.Scheme != "http" && ref.Scheme != "https" {
			return "", fmt.Errorf("不支持的图片地址协议: %s", ref.Scheme)
		}
		return ref.String(), nil
	}

	base, err := url.Parse(strings.TrimRight(strings.TrimSpace(baseURL), "/") + "/")
	if err != nil || (base.Scheme != "http" && base.Scheme != "https") || base.Host == "" {
		return "", errors.New("图片服务地址无效")
	}
	ref.Path = strings.TrimLeft(ref.Path, "/")
	return base.ResolveReference(ref).String(), nil
}

func (c *Client) DownloadImage(ctx context.Context, imageURL string) ([]byte, error) {
	parsed, err := url.Parse(strings.TrimSpace(imageURL))
	if err != nil || !parsed.IsAbs() || (parsed.Scheme != "http" && parsed.Scheme != "https") {
		return nil, errors.New("图片下载地址无效")
	}
	requestContext, cancel := withOperationTimeout(ctx, imageDownloadTimeout)
	defer cancel()
	req, err := http.NewRequestWithContext(requestContext, http.MethodGet, parsed.String(), nil)
	if err != nil {
		return nil, err
	}
	req.Header.Set("Accept", "image/*")
	resp, err := c.http.Do(req)
	if err != nil {
		return nil, fmt.Errorf("下载图片失败: %w", err)
	}
	defer resp.Body.Close()
	if resp.StatusCode < http.StatusOK || resp.StatusCode >= http.StatusMultipleChoices {
		return nil, fmt.Errorf("下载图片失败: HTTP %d", resp.StatusCode)
	}
	data, err := io.ReadAll(io.LimitReader(resp.Body, maxImageDownloadBytes+1))
	if err != nil {
		return nil, fmt.Errorf("读取图片失败: %w", err)
	}
	if len(data) > maxImageDownloadBytes {
		return nil, errors.New("图片文件超过 25 MB，无法预览")
	}
	if len(data) == 0 {
		return nil, errors.New("图片文件为空")
	}
	return data, nil
}

func (c *Client) Logout(ctx context.Context) error {
	return c.do(ctx, http.MethodPost, "/auth/logout", nil, nil, nil)
}

func setTrimmedQuery(query url.Values, key, value string) {
	if value = strings.TrimSpace(value); value != "" {
		query.Set(key, value)
	}
}

func (c *Client) do(ctx context.Context, method, path string, query url.Values, body any, out any) error {
	var reader io.Reader
	var bodyData []byte
	if body != nil {
		data, err := json.Marshal(body)
		if err != nil {
			return err
		}
		bodyData = data
		reader = bytes.NewReader(data)
	}
	target := c.baseURL + path
	if len(query) > 0 {
		target += "?" + query.Encode()
	}
	contentType := ""
	if body != nil {
		contentType = "application/json"
	}
	keyField, businessKey := operationBusinessKey(query, bodyData)
	return c.request(ctx, method, path, target, contentType, reader, out, keyField, businessKey)
}

func (c *Client) doWithContentType(ctx context.Context, method, path, contentType string, body io.Reader, out any) error {
	return c.request(ctx, method, path, c.baseURL+path, contentType, body, out, "", "")
}

func (c *Client) request(ctx context.Context, method, path, target, contentType string, body io.Reader, out any, keyField, businessKey string) (requestErr error) {
	requestContext, cancel := withOperationTimeout(ctx, operationTimeout(method, path))
	defer cancel()
	started := time.Now()
	requestID := fmt.Sprintf("%d-%d", started.UnixNano(), c.requestSeq.Add(1))
	observe := method != http.MethodGet && method != http.MethodHead && path != "/auth/login" && path != "/auth/logout"
	if observe {
		c.notifyOperation(OperationEvent{
			ID: requestID, Method: method, Path: path,
			KeyField: keyField, BusinessKey: businessKey,
			StartedAt: started, Outcome: OperationPending, Message: "请求正在提交",
		})
		defer func() {
			outcome := OperationSucceeded
			message := "服务端已返回成功"
			if requestErr != nil {
				outcome = OperationFailed
				message = requestErr.Error()
				var transportErr *TransportError
				var businessErr *BusinessError
				serverFailure := errors.As(requestErr, &businessErr) && businessErr.Code >= http.StatusInternalServerError
				if errors.As(requestErr, &transportErr) || serverFailure || strings.Contains(requestErr.Error(), "无法识别的响应") {
					outcome = OperationUnknown
					message = "请求结果无法确认，请在线回读业务状态"
				}
			}
			c.notifyOperation(OperationEvent{
				ID: requestID, Method: method, Path: path,
				KeyField: keyField, BusinessKey: businessKey,
				StartedAt: started, FinishedAt: time.Now(), Outcome: outcome, Message: message,
			})
		}()
	}
	req, err := http.NewRequestWithContext(requestContext, method, target, body)
	if err != nil {
		return err
	}
	req.Header.Set("Accept", "application/json")
	if contentType != "" {
		req.Header.Set("Content-Type", contentType)
	}
	token, logger, onUnauthorized := c.snapshotState()
	if token != "" {
		// Existing Web client sends the raw JWT value, without a Bearer prefix.
		req.Header.Set("Authorization", token)
	}
	resp, err := c.http.Do(req)
	if err != nil {
		if logger != nil {
			logger.Printf("request_id=%s method=%s path=%s duration=%s result=network_error", requestID, method, path, time.Since(started))
		}
		return &TransportError{Err: err}
	}
	defer resp.Body.Close()
	data, err := io.ReadAll(io.LimitReader(resp.Body, 4<<20))
	if err != nil {
		return &TransportError{Err: err}
	}
	// 后端 JWT 过期可能返回 HTTP 401（空体或 JSON），需在解析信封前优先触发自动登出
	if resp.StatusCode == http.StatusUnauthorized {
		msg := "登录已过期，请重新登录"
		var env envelope
		if json.Unmarshal(data, &env) == nil && strings.TrimSpace(env.Msg) != "" {
			msg = env.Msg
		}
		if logger != nil {
			logger.Printf("request_id=%s method=%s path=%s http=%d code=%d duration=%s", requestID, method, path, resp.StatusCode, http.StatusUnauthorized, time.Since(started))
		}
		if onUnauthorized != nil {
			onUnauthorized()
		}
		return &BusinessError{Code: http.StatusUnauthorized, Msg: msg}
	}
	var env envelope
	if err := json.Unmarshal(data, &env); err != nil {
		return fmt.Errorf("服务返回了无法识别的响应（HTTP %d）", resp.StatusCode)
	}
	if logger != nil {
		logger.Printf("request_id=%s method=%s path=%s http=%d code=%d duration=%s", requestID, method, path, resp.StatusCode, env.Code, time.Since(started))
	}
	if env.Code != http.StatusOK {
		if env.Msg == "" {
			env.Msg = http.StatusText(env.Code)
		}
		if env.Code == http.StatusUnauthorized && onUnauthorized != nil {
			onUnauthorized()
		}
		return &BusinessError{Code: env.Code, Msg: env.Msg}
	}
	if out != nil && len(env.Data) > 0 && string(env.Data) != "null" {
		if err := json.Unmarshal(env.Data, out); err != nil {
			return fmt.Errorf("响应数据解析失败：%w", err)
		}
	}
	return nil
}

func operationBusinessKey(query url.Values, body []byte) (string, string) {
	for _, key := range []string{"code", "order_code", "receipt_code", "id", "name"} {
		if value := strings.TrimSpace(query.Get(key)); value != "" {
			return key, value
		}
	}
	if len(body) == 0 {
		return "", ""
	}
	var values map[string]any
	if json.Unmarshal(body, &values) != nil {
		return "", ""
	}
	for _, key := range []string{"code", "order_code", "receipt_code", "id", "name"} {
		if value, ok := values[key].(string); ok && strings.TrimSpace(value) != "" {
			return key, strings.TrimSpace(value)
		}
	}
	return "", ""
}

func (c *Client) notifyOperation(event OperationEvent) {
	c.operationMu.RLock()
	observer := c.onOperation
	c.operationMu.RUnlock()
	if observer != nil {
		observer(event)
	}
}
