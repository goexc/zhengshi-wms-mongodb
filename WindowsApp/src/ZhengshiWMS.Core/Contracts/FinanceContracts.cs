using System.Text.Json.Serialization;

namespace ZhengshiWMS.Core.Contracts;

public sealed class CustomerDocumentHistory
{
    [JsonPropertyName("action")]
    public string Action { get; set; } = string.Empty;

    [JsonPropertyName("remark")]
    public string Remark { get; set; } = string.Empty;

    [JsonPropertyName("time")]
    public long Time { get; set; }

    [JsonPropertyName("operator")]
    public string Operator { get; set; } = string.Empty;

    [JsonPropertyName("operator_name")]
    public string OperatorName { get; set; } = string.Empty;
}

public sealed class CustomerDocumentPageQuery
{
    public int Page { get; set; } = 1;
    public int Size { get; set; } = 20;
    public string? CustomerId { get; set; }
    public string? OperatingEntityId { get; set; }
    public string? Keyword { get; set; }
    public string? Status { get; set; }
    public string? DateStart { get; set; }
    public string? DateEnd { get; set; }
    public string? DueStart { get; set; }
    public string? DueEnd { get; set; }
    public string? RedemptionStart { get; set; }
    public string? RedemptionEnd { get; set; }
    public string? TaxRate { get; set; }
    public string? DueState { get; set; }
}

public sealed class CustomerDocumentVoidRequest
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public long Version { get; set; }

    [JsonPropertyName("reason")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reason { get; set; }

    [JsonPropertyName("idempotency_key")]
    public string IdempotencyKey { get; set; } = string.Empty;
}

// ─── 客户承兑 ───

public sealed class CustomerAcceptanceItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("customer_id")]
    public string CustomerId { get; set; } = string.Empty;

    [JsonPropertyName("customer_name")]
    public string CustomerName { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_id")]
    public string OperatingEntityId { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_name")]
    public string OperatingEntityName { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_short_name")]
    public string OperatingEntityShortName { get; set; } = string.Empty;

    [JsonPropertyName("bill_number")]
    public string BillNumber { get; set; } = string.Empty;

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    [JsonPropertyName("received_date")]
    public long ReceivedDate { get; set; }

    [JsonPropertyName("issue_date")]
    public long IssueDate { get; set; }

    [JsonPropertyName("due_date")]
    public long DueDate { get; set; }

    [JsonPropertyName("redemption_date")]
    public long RedemptionDate { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("annex")]
    public List<string> Annex { get; set; } = [];

    [JsonPropertyName("redemption_annex")]
    public List<string> RedemptionAnnex { get; set; } = [];

    [JsonPropertyName("remark")]
    public string Remark { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public long Version { get; set; }

    [JsonPropertyName("transaction_id")]
    public string TransactionId { get; set; } = string.Empty;

    [JsonPropertyName("created_at")]
    public long CreatedAt { get; set; }

    [JsonPropertyName("updated_at")]
    public long UpdatedAt { get; set; }

    [JsonPropertyName("creator_name")]
    public string CreatorName { get; set; } = string.Empty;

    [JsonPropertyName("history")]
    public List<CustomerDocumentHistory> History { get; set; } = [];
}

public sealed class CustomerAcceptanceSaveRequest
{
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; set; }

    [JsonPropertyName("version")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Version { get; set; }

    [JsonPropertyName("idempotency_key")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? IdempotencyKey { get; set; }

    [JsonPropertyName("customer_id")]
    public string CustomerId { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OperatingEntityId { get; set; }

    [JsonPropertyName("bill_number")]
    public string BillNumber { get; set; } = string.Empty;

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    [JsonPropertyName("received_date")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReceivedDate { get; set; }

    [JsonPropertyName("issue_date")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? IssueDate { get; set; }

    [JsonPropertyName("due_date")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DueDate { get; set; }

    [JsonPropertyName("annex")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Annex { get; set; }

    [JsonPropertyName("remark")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Remark { get; set; }
}

public sealed class CustomerAcceptanceRedeemRequest
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public long Version { get; set; }

    [JsonPropertyName("redemption_date")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RedemptionDate { get; set; }

    [JsonPropertyName("redemption_annex")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? RedemptionAnnex { get; set; }

    [JsonPropertyName("remark")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Remark { get; set; }

    [JsonPropertyName("idempotency_key")]
    public string IdempotencyKey { get; set; } = string.Empty;

    [JsonPropertyName("transaction_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TransactionId { get; set; }
}

public sealed class CustomerAcceptanceSummary
{
    [JsonPropertyName("count")]
    public long Count { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    [JsonPropertyName("pending_amount")]
    public decimal PendingAmount { get; set; }

    [JsonPropertyName("redeemed_amount")]
    public decimal RedeemedAmount { get; set; }

    [JsonPropertyName("voided_amount")]
    public decimal VoidedAmount { get; set; }

    [JsonPropertyName("overdue_amount")]
    public decimal OverdueAmount { get; set; }
}

public sealed class CustomerAcceptancePageData
{
    [JsonPropertyName("total")]
    public long Total { get; set; }

    [JsonPropertyName("list")]
    public List<CustomerAcceptanceItem> List { get; set; } = [];

    [JsonPropertyName("summary")]
    public CustomerAcceptanceSummary Summary { get; set; } = new();
}

public sealed class CustomerAcceptancePaymentItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("customer_id")]
    public string CustomerId { get; set; } = string.Empty;

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    [JsonPropertyName("time")]
    public long Time { get; set; }

    [JsonPropertyName("remark")]
    public string Remark { get; set; } = string.Empty;

    [JsonPropertyName("annex")]
    public List<string> Annex { get; set; } = [];
}

// ─── 销售开票记录（销项发票） ───

public sealed class CustomerInvoiceItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("customer_id")]
    public string CustomerId { get; set; } = string.Empty;

    [JsonPropertyName("customer_name")]
    public string CustomerName { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_id")]
    public string OperatingEntityId { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_name")]
    public string OperatingEntityName { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_short_name")]
    public string OperatingEntityShortName { get; set; } = string.Empty;

    [JsonPropertyName("invoice_number")]
    public string InvoiceNumber { get; set; } = string.Empty;

    [JsonPropertyName("invoice_date")]
    public long InvoiceDate { get; set; }

    [JsonPropertyName("tax_rate")]
    public decimal TaxRate { get; set; }

    [JsonPropertyName("amount_excluding_tax")]
    public decimal AmountExcludingTax { get; set; }

    [JsonPropertyName("tax_amount")]
    public decimal TaxAmount { get; set; }

    [JsonPropertyName("total_amount")]
    public decimal TotalAmount { get; set; }

    [JsonPropertyName("annex")]
    public List<string> Annex { get; set; } = [];

    [JsonPropertyName("related_codes")]
    public List<string> RelatedCodes { get; set; } = [];

    [JsonPropertyName("remark")]
    public string Remark { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public long Version { get; set; }

    [JsonPropertyName("created_at")]
    public long CreatedAt { get; set; }

    [JsonPropertyName("updated_at")]
    public long UpdatedAt { get; set; }

    [JsonPropertyName("creator_name")]
    public string CreatorName { get; set; } = string.Empty;

    [JsonPropertyName("history")]
    public List<CustomerDocumentHistory> History { get; set; } = [];
}

public sealed class CustomerInvoiceSaveRequest
{
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; set; }

    [JsonPropertyName("version")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Version { get; set; }

    [JsonPropertyName("idempotency_key")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? IdempotencyKey { get; set; }

    [JsonPropertyName("customer_id")]
    public string CustomerId { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OperatingEntityId { get; set; }

    [JsonPropertyName("invoice_number")]
    public string InvoiceNumber { get; set; } = string.Empty;

    [JsonPropertyName("invoice_date")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InvoiceDate { get; set; }

    [JsonPropertyName("tax_rate")]
    public decimal TaxRate { get; set; }

    [JsonPropertyName("amount_excluding_tax")]
    public decimal AmountExcludingTax { get; set; }

    [JsonPropertyName("tax_amount")]
    public decimal TaxAmount { get; set; }

    [JsonPropertyName("total_amount")]
    public decimal TotalAmount { get; set; }

    [JsonPropertyName("annex")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Annex { get; set; }

    [JsonPropertyName("related_codes")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? RelatedCodes { get; set; }

    [JsonPropertyName("remark")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Remark { get; set; }
}

public sealed class CustomerInvoiceSummary
{
    [JsonPropertyName("count")]
    public long Count { get; set; }

    [JsonPropertyName("amount_excluding_tax")]
    public decimal AmountExcludingTax { get; set; }

    [JsonPropertyName("tax_amount")]
    public decimal TaxAmount { get; set; }

    [JsonPropertyName("total_amount")]
    public decimal TotalAmount { get; set; }

    [JsonPropertyName("voided_amount")]
    public decimal VoidedAmount { get; set; }
}

public sealed class CustomerInvoicePageData
{
    [JsonPropertyName("total")]
    public long Total { get; set; }

    [JsonPropertyName("list")]
    public List<CustomerInvoiceItem> List { get; set; } = [];

    [JsonPropertyName("summary")]
    public CustomerInvoiceSummary Summary { get; set; } = new();
}

// ─── 进项发票记录（供应商维度） ───

public sealed class SupplierInvoicePageQuery
{
    public int Page { get; set; } = 1;
    public int Size { get; set; } = 20;
    public string? SupplierId { get; set; }
    public string? OperatingEntityId { get; set; }
    public string? Keyword { get; set; }
    public string? Status { get; set; }
    public string? DateStart { get; set; }
    public string? DateEnd { get; set; }
    public string? TaxRate { get; set; }
}

public sealed class SupplierInvoiceItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("supplier_id")]
    public string SupplierId { get; set; } = string.Empty;

    [JsonPropertyName("supplier_name")]
    public string SupplierName { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_id")]
    public string OperatingEntityId { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_name")]
    public string OperatingEntityName { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_short_name")]
    public string OperatingEntityShortName { get; set; } = string.Empty;

    [JsonPropertyName("invoice_number")]
    public string InvoiceNumber { get; set; } = string.Empty;

    [JsonPropertyName("invoice_date")]
    public long InvoiceDate { get; set; }

    [JsonPropertyName("tax_rate")]
    public decimal TaxRate { get; set; }

    [JsonPropertyName("amount_excluding_tax")]
    public decimal AmountExcludingTax { get; set; }

    [JsonPropertyName("tax_amount")]
    public decimal TaxAmount { get; set; }

    [JsonPropertyName("total_amount")]
    public decimal TotalAmount { get; set; }

    [JsonPropertyName("annex")]
    public List<string> Annex { get; set; } = [];

    [JsonPropertyName("related_codes")]
    public List<string> RelatedCodes { get; set; } = [];

    [JsonPropertyName("remark")]
    public string Remark { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public long Version { get; set; }

    [JsonPropertyName("created_at")]
    public long CreatedAt { get; set; }

    [JsonPropertyName("updated_at")]
    public long UpdatedAt { get; set; }

    [JsonPropertyName("creator_name")]
    public string CreatorName { get; set; } = string.Empty;

    [JsonPropertyName("history")]
    public List<CustomerDocumentHistory> History { get; set; } = [];
}

public sealed class SupplierInvoiceSaveRequest
{
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; set; }

    [JsonPropertyName("version")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Version { get; set; }

    [JsonPropertyName("idempotency_key")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? IdempotencyKey { get; set; }

    [JsonPropertyName("supplier_id")]
    public string SupplierId { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OperatingEntityId { get; set; }

    [JsonPropertyName("invoice_number")]
    public string InvoiceNumber { get; set; } = string.Empty;

    [JsonPropertyName("invoice_date")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InvoiceDate { get; set; }

    [JsonPropertyName("tax_rate")]
    public decimal TaxRate { get; set; }

    [JsonPropertyName("amount_excluding_tax")]
    public decimal AmountExcludingTax { get; set; }

    [JsonPropertyName("tax_amount")]
    public decimal TaxAmount { get; set; }

    [JsonPropertyName("total_amount")]
    public decimal TotalAmount { get; set; }

    [JsonPropertyName("annex")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Annex { get; set; }

    [JsonPropertyName("related_codes")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? RelatedCodes { get; set; }

    [JsonPropertyName("remark")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Remark { get; set; }
}

public sealed class SupplierInvoicePageData
{
    [JsonPropertyName("total")]
    public long Total { get; set; }

    [JsonPropertyName("list")]
    public List<SupplierInvoiceItem> List { get; set; } = [];

    [JsonPropertyName("summary")]
    public CustomerInvoiceSummary Summary { get; set; } = new();
}

// ─── 发票期初差额与发票差额对账 ───

public sealed class InvoiceOpeningSaveRequest
{
    [JsonPropertyName("partner_type")]
    public string PartnerType { get; set; } = string.Empty;

    [JsonPropertyName("partner_id")]
    public string PartnerId { get; set; } = string.Empty;

    [JsonPropertyName("as_of_date")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AsOfDate { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    [JsonPropertyName("remark")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Remark { get; set; }

    [JsonPropertyName("version")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Version { get; set; }
}

public sealed class InvoiceOpeningItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("partner_type")]
    public string PartnerType { get; set; } = string.Empty;

    [JsonPropertyName("partner_id")]
    public string PartnerId { get; set; } = string.Empty;

    [JsonPropertyName("partner_name")]
    public string PartnerName { get; set; } = string.Empty;

    [JsonPropertyName("as_of_date")]
    public long AsOfDate { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    [JsonPropertyName("remark")]
    public string Remark { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public long Version { get; set; }

    [JsonPropertyName("updated_at")]
    public long UpdatedAt { get; set; }
}

public sealed class InvoiceReconciliationQuery
{
    public string Side { get; set; } = "customer";
    public string? PartnerId { get; set; }
    public string? OperatingEntityId { get; set; }
    public string? Keyword { get; set; }
    public string? DateStart { get; set; }
    public string? DateEnd { get; set; }
    public bool OnlyNonzero { get; set; }
}

public sealed class InvoiceReconciliationMonth
{
    [JsonPropertyName("month")]
    public string Month { get; set; } = string.Empty;

    [JsonPropertyName("business_amount")]
    public decimal BusinessAmount { get; set; }

    [JsonPropertyName("invoice_amount")]
    public decimal InvoiceAmount { get; set; }

    [JsonPropertyName("delta_amount")]
    public decimal DeltaAmount { get; set; }

    [JsonPropertyName("cumulative_gap")]
    public decimal CumulativeGap { get; set; }

    [JsonPropertyName("unpriced_count")]
    public int UnpricedCount { get; set; }
}

public sealed class InvoiceReconciliationPartner
{
    [JsonPropertyName("partner_id")]
    public string PartnerId { get; set; } = string.Empty;

    [JsonPropertyName("partner_name")]
    public string PartnerName { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_id")]
    public string OperatingEntityId { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_name")]
    public string OperatingEntityName { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_short_name")]
    public string OperatingEntityShortName { get; set; } = string.Empty;

    [JsonPropertyName("default_tax_mode")]
    public string DefaultTaxMode { get; set; } = string.Empty;

    [JsonPropertyName("reconciled_until_date")]
    public long ReconciledUntilDate { get; set; }

    [JsonPropertyName("opening_as_of_date")]
    public long OpeningAsOfDate { get; set; }

    [JsonPropertyName("opening_balance")]
    public decimal OpeningBalance { get; set; }

    [JsonPropertyName("opening_version")]
    public long OpeningVersion { get; set; }

    [JsonPropertyName("range_start_balance")]
    public decimal RangeStartBalance { get; set; }

    [JsonPropertyName("period_business_amount")]
    public decimal PeriodBusinessAmount { get; set; }

    [JsonPropertyName("period_invoice_amount")]
    public decimal PeriodInvoiceAmount { get; set; }

    [JsonPropertyName("closing_gap")]
    public decimal ClosingGap { get; set; }

    [JsonPropertyName("unpriced_count")]
    public int UnpricedCount { get; set; }

    [JsonPropertyName("monthly")]
    public List<InvoiceReconciliationMonth> Monthly { get; set; } = [];
}

public sealed class InvoiceReconciliationSummary
{
    [JsonPropertyName("partner_count")]
    public int PartnerCount { get; set; }

    [JsonPropertyName("total_opening_balance")]
    public decimal TotalOpeningBalance { get; set; }

    [JsonPropertyName("total_business_amount")]
    public decimal TotalBusinessAmount { get; set; }

    [JsonPropertyName("total_invoice_amount")]
    public decimal TotalInvoiceAmount { get; set; }

    [JsonPropertyName("total_closing_gap")]
    public decimal TotalClosingGap { get; set; }

    [JsonPropertyName("total_unpriced_count")]
    public int TotalUnpricedCount { get; set; }
}

public sealed class InvoiceReconciliationData
{
    [JsonPropertyName("side")]
    public string Side { get; set; } = string.Empty;

    [JsonPropertyName("summary")]
    public InvoiceReconciliationSummary Summary { get; set; } = new();

    [JsonPropertyName("list")]
    public List<InvoiceReconciliationPartner> List { get; set; } = [];
}
