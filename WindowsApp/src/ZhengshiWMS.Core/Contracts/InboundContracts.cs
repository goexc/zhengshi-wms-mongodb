using System.Text.Json.Serialization;

namespace ZhengshiWMS.Core.Contracts;

public sealed class InboundSimpleMaterial
{
    [JsonPropertyName("material_id")]
    public string MaterialId { get; set; } = string.Empty;

    [JsonPropertyName("quantity")]
    public decimal Quantity { get; set; }
}

public sealed class InboundPricedMaterial
{
    [JsonPropertyName("material_id")]
    public string MaterialId { get; set; } = string.Empty;

    [JsonPropertyName("quantity")]
    public decimal Quantity { get; set; }

    [JsonPropertyName("price")]
    public decimal Price { get; set; }

    [JsonPropertyName("tax_mode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TaxMode { get; set; }
}

public sealed class InboundReceiptAddRequest
{
    [JsonPropertyName("code")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Code { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("supplier_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SupplierId { get; set; }

    [JsonPropertyName("customer_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CustomerId { get; set; }

    [JsonPropertyName("operating_entity_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OperatingEntityId { get; set; }

    [JsonPropertyName("receiving_date")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReceivingDate { get; set; }

    [JsonPropertyName("materials")]
    public List<InboundSimpleMaterial> Materials { get; set; } = [];

    [JsonPropertyName("annex")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Annex { get; set; }

    [JsonPropertyName("remark")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Remark { get; set; }
}

public sealed class InboundReceiptCreateData
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;
}

public sealed class InboundReceiptUpdateRequest
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("revision_no")]
    public long RevisionNo { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("supplier_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SupplierId { get; set; }

    [JsonPropertyName("customer_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CustomerId { get; set; }

    [JsonPropertyName("operating_entity_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OperatingEntityId { get; set; }

    [JsonPropertyName("receiving_date")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReceivingDate { get; set; }

    [JsonPropertyName("materials")]
    public List<InboundSimpleMaterial> Materials { get; set; } = [];

    [JsonPropertyName("annex")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Annex { get; set; }

    [JsonPropertyName("remark")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Remark { get; set; }
}

public sealed class InboundFastRequest
{
    [JsonPropertyName("code")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Code { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("supplier_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SupplierId { get; set; }

    [JsonPropertyName("customer_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CustomerId { get; set; }

    [JsonPropertyName("operating_entity_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OperatingEntityId { get; set; }

    [JsonPropertyName("receiving_date")]
    public string ReceivingDate { get; set; } = string.Empty;

    [JsonPropertyName("tax_mode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TaxMode { get; set; }

    [JsonPropertyName("carrier_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CarrierId { get; set; }

    [JsonPropertyName("carrier_cost")]
    public decimal CarrierCost { get; set; }

    [JsonPropertyName("other_cost")]
    public decimal OtherCost { get; set; }

    [JsonPropertyName("annex")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Annex { get; set; }

    [JsonPropertyName("remark")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Remark { get; set; }

    [JsonPropertyName("materials")]
    public List<InboundPricedMaterial> Materials { get; set; } = [];
}

public sealed class InboundFinanceApproveRequest
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("revision_no")]
    public long RevisionNo { get; set; }

    [JsonPropertyName("type")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Type { get; set; }

    [JsonPropertyName("supplier_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SupplierId { get; set; }

    [JsonPropertyName("customer_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CustomerId { get; set; }

    [JsonPropertyName("operating_entity_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OperatingEntityId { get; set; }

    [JsonPropertyName("tax_mode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TaxMode { get; set; }

    [JsonPropertyName("receiving_date")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReceivingDate { get; set; }

    [JsonPropertyName("carrier_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CarrierId { get; set; }

    [JsonPropertyName("carrier_cost")]
    public decimal CarrierCost { get; set; }

    [JsonPropertyName("other_cost")]
    public decimal OtherCost { get; set; }

    [JsonPropertyName("annex")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Annex { get; set; }

    [JsonPropertyName("remark")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Remark { get; set; }

    [JsonPropertyName("materials")]
    public List<InboundPricedMaterial> Materials { get; set; } = [];
}

public sealed class InboundFinanceRejectRequest
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("revision_no")]
    public long RevisionNo { get; set; }

    [JsonPropertyName("reason")]
    public string Reason { get; set; } = string.Empty;
}

public sealed class InboundReceiptsQuery
{
    public int Page { get; set; } = 1;
    public int Size { get; set; } = 20;
    public string? Code { get; set; }
    public string? Status { get; set; }
    public string? FinanceStatus { get; set; }
    public int? PendingFinance { get; set; }
    public string? PriceStatus { get; set; }
    public string? Type { get; set; }
    public string? Model { get; set; }
    public string? SupplierId { get; set; }
    public string? CustomerId { get; set; }
    public string? OperatingEntityId { get; set; }
    public string? StartTime { get; set; }
    public string? EndTime { get; set; }
}

public sealed class InboundReceiptItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("type_code")]
    public string TypeCode { get; set; } = string.Empty;

    [JsonPropertyName("supplier_id")]
    public string SupplierId { get; set; } = string.Empty;

    [JsonPropertyName("supplier_name")]
    public string SupplierName { get; set; } = string.Empty;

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

    [JsonPropertyName("carrier_id")]
    public string CarrierId { get; set; } = string.Empty;

    [JsonPropertyName("carrier_name")]
    public string CarrierName { get; set; } = string.Empty;

    [JsonPropertyName("carrier_cost")]
    public decimal CarrierCost { get; set; }

    [JsonPropertyName("other_cost")]
    public decimal OtherCost { get; set; }

    [JsonPropertyName("receiving_date")]
    public long ReceivingDate { get; set; }

    [JsonPropertyName("total_amount")]
    public decimal TotalAmount { get; set; }

    [JsonPropertyName("tax_mode")]
    public string TaxMode { get; set; } = string.Empty;

    [JsonPropertyName("partner_default_tax_mode")]
    public string PartnerDefaultTaxMode { get; set; } = string.Empty;

    [JsonPropertyName("taxable_amount")]
    public decimal TaxableAmount { get; set; }

    [JsonPropertyName("unpriced_line_count")]
    public int UnpricedLineCount { get; set; }

    [JsonPropertyName("price_status")]
    public string PriceStatus { get; set; } = string.Empty;

    [JsonPropertyName("ledger_status")]
    public string LedgerStatus { get; set; } = string.Empty;

    [JsonPropertyName("finance_status")]
    public string FinanceStatus { get; set; } = string.Empty;

    [JsonPropertyName("approved_at")]
    public long ApprovedAt { get; set; }

    [JsonPropertyName("approved_by")]
    public string ApprovedBy { get; set; } = string.Empty;

    [JsonPropertyName("reject_reason")]
    public string RejectReason { get; set; } = string.Empty;

    [JsonPropertyName("revision_no")]
    public long RevisionNo { get; set; }

    [JsonPropertyName("lock_flags")]
    public List<string> LockFlags { get; set; } = [];

    [JsonPropertyName("locked_at")]
    public long LockedAt { get; set; }

    [JsonPropertyName("locked_by")]
    public string LockedBy { get; set; } = string.Empty;

    [JsonPropertyName("lock_remark")]
    public string LockRemark { get; set; } = string.Empty;

    [JsonPropertyName("has_legacy_records")]
    public bool HasLegacyRecords { get; set; }

    [JsonPropertyName("creator_name")]
    public string CreatorName { get; set; } = string.Empty;

    [JsonPropertyName("created_at")]
    public long CreatedAt { get; set; }

    [JsonPropertyName("materials")]
    public List<InboundMaterialItem> Materials { get; set; } = [];

    [JsonPropertyName("annex")]
    public List<string> Annex { get; set; } = [];

    [JsonPropertyName("remark")]
    public string Remark { get; set; } = string.Empty;

    [JsonIgnore]
    public string OperatingEntityDisplayName => !string.IsNullOrWhiteSpace(OperatingEntityShortName)
        ? OperatingEntityShortName
        : (!string.IsNullOrWhiteSpace(OperatingEntityName) ? OperatingEntityName : "-");

    [JsonIgnore]
    public string PartnerDisplayName => !string.IsNullOrWhiteSpace(SupplierName)
        ? SupplierName
        : (!string.IsNullOrWhiteSpace(CustomerName) ? CustomerName : "-");

    [JsonIgnore]
    public bool IsLocked => LockFlags is { Count: > 0 };
}

public sealed class InboundMaterialItem
{
    [JsonPropertyName("index")]
    public int Index { get; set; }

    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("specification")]
    public string Specification { get; set; } = string.Empty;

    [JsonPropertyName("unit")]
    public string Unit { get; set; } = string.Empty;

    [JsonPropertyName("price")]
    public decimal Price { get; set; }

    [JsonPropertyName("tax_mode")]
    public string TaxMode { get; set; } = string.Empty;

    [JsonPropertyName("billable_amount")]
    public decimal BillableAmount { get; set; }

    [JsonPropertyName("quantity")]
    public decimal Quantity { get; set; }

    [JsonPropertyName("estimated_quantity")]
    public decimal EstimatedQuantity { get; set; }

    [JsonPropertyName("actual_quantity")]
    public decimal ActualQuantity { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("creator_name")]
    public string CreatorName { get; set; } = string.Empty;

    [JsonPropertyName("editor_name")]
    public string EditorName { get; set; } = string.Empty;

    [JsonPropertyName("created_at")]
    public long CreatedAt { get; set; }

    [JsonPropertyName("updated_at")]
    public long UpdatedAt { get; set; }

    [JsonIgnore]
    public decimal EffectiveQuantity => Quantity > 0m ? Quantity : (ActualQuantity > 0m ? ActualQuantity : EstimatedQuantity);
}

public sealed class InboundRemovePreview
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("finance_status")]
    public string FinanceStatus { get; set; } = string.Empty;

    [JsonPropertyName("partner_type")]
    public string PartnerType { get; set; } = string.Empty;

    [JsonPropertyName("partner_name")]
    public string PartnerName { get; set; } = string.Empty;

    [JsonPropertyName("allowed")]
    public bool Allowed { get; set; }

    [JsonPropertyName("block_reason")]
    public string BlockReason { get; set; } = string.Empty;

    [JsonPropertyName("preview_token")]
    public string PreviewToken { get; set; } = string.Empty;

    [JsonPropertyName("transaction_count")]
    public long TransactionCount { get; set; }

    [JsonPropertyName("ledger_impact")]
    public decimal LedgerImpact { get; set; }

    [JsonPropertyName("balance_before")]
    public decimal BalanceBefore { get; set; }

    [JsonPropertyName("credit_before")]
    public decimal CreditBefore { get; set; }

    [JsonPropertyName("balance_after")]
    public decimal BalanceAfter { get; set; }

    [JsonPropertyName("credit_after")]
    public decimal CreditAfter { get; set; }

    [JsonPropertyName("legacy_receive_count")]
    public long LegacyReceiveCount { get; set; }
}

public sealed class InboundReceivedRecord
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("inbound_receipt_id")]
    public string InboundReceiptId { get; set; } = string.Empty;

    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("carrier_name")]
    public string CarrierName { get; set; } = string.Empty;

    [JsonPropertyName("carrier_cost")]
    public decimal CarrierCost { get; set; }

    [JsonPropertyName("other_cost")]
    public decimal OtherCost { get; set; }

    [JsonPropertyName("total_amount")]
    public decimal TotalAmount { get; set; }

    [JsonPropertyName("receiving_date")]
    public long ReceivingDate { get; set; }

    [JsonPropertyName("materials")]
    public List<InboundReceiveMaterial> Materials { get; set; } = [];

    [JsonPropertyName("annex")]
    public List<string> Annex { get; set; } = [];

    [JsonPropertyName("remark")]
    public string Remark { get; set; } = string.Empty;

    [JsonPropertyName("creator_id")]
    public string CreatorId { get; set; } = string.Empty;

    [JsonPropertyName("creator_name")]
    public string CreatorName { get; set; } = string.Empty;

    [JsonPropertyName("created_at")]
    public long CreatedAt { get; set; }
}

public sealed class InboundReceiveMaterial
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("index")]
    public int Index { get; set; }

    [JsonPropertyName("price")]
    public decimal Price { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("unit")]
    public string Unit { get; set; } = string.Empty;

    [JsonPropertyName("actual_quantity")]
    public decimal ActualQuantity { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("warehouse_name")]
    public string WarehouseName { get; set; } = string.Empty;

    [JsonPropertyName("warehouse_zone_name")]
    public string WarehouseZoneName { get; set; } = string.Empty;

    [JsonPropertyName("warehouse_rack_name")]
    public string WarehouseRackName { get; set; } = string.Empty;

    [JsonPropertyName("warehouse_bin_name")]
    public string WarehouseBinName { get; set; } = string.Empty;

    [JsonPropertyName("tax_mode")]
    public string TaxMode { get; set; } = string.Empty;

    [JsonPropertyName("billable_amount")]
    public decimal BillableAmount { get; set; }

    [JsonIgnore]
    public string WarehouseLocationDisplay
    {
        get
        {
            var parts = new[] { WarehouseName, WarehouseZoneName, WarehouseRackName, WarehouseBinName }
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToList();
            return parts.Count > 0 ? string.Join(" / ", parts) : "—";
        }
    }
}

public sealed class InboundReviseMaterial
{
    [JsonPropertyName("index")]
    public int Index { get; set; }

    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("price")]
    public decimal Price { get; set; }

    [JsonPropertyName("tax_mode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TaxMode { get; set; }
}

public sealed class InboundReceiptReviseRequest
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("revision_no")]
    public long RevisionNo { get; set; }

    [JsonPropertyName("tax_mode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TaxMode { get; set; }

    [JsonPropertyName("reason")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reason { get; set; }

    [JsonPropertyName("materials")]
    public List<InboundReviseMaterial> Materials { get; set; } = [];
}

public sealed class InboundReceiptCorrectRequest
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("revision_no")]
    public long RevisionNo { get; set; }

    [JsonPropertyName("type")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Type { get; set; }

    [JsonPropertyName("supplier_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SupplierId { get; set; }

    [JsonPropertyName("customer_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CustomerId { get; set; }

    [JsonPropertyName("operating_entity_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OperatingEntityId { get; set; }

    [JsonPropertyName("receiving_date")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReceivingDate { get; set; }

    [JsonPropertyName("tax_mode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TaxMode { get; set; }

    [JsonPropertyName("carrier_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CarrierId { get; set; }

    [JsonPropertyName("carrier_cost")]
    public decimal CarrierCost { get; set; }

    [JsonPropertyName("other_cost")]
    public decimal OtherCost { get; set; }

    [JsonPropertyName("annex")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Annex { get; set; }

    [JsonPropertyName("remark")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Remark { get; set; }

    [JsonPropertyName("reason")]
    public string Reason { get; set; } = string.Empty;

    [JsonPropertyName("materials")]
    public List<InboundPricedMaterial> Materials { get; set; } = [];
}

public sealed class InboundPartnerMaterialItem
{
    [JsonPropertyName("material_id")]
    public string MaterialId { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("specification")]
    public string Specification { get; set; } = string.Empty;

    [JsonPropertyName("unit")]
    public string Unit { get; set; } = string.Empty;

    [JsonPropertyName("material")]
    public string Material { get; set; } = string.Empty;

    [JsonPropertyName("surface_treatment")]
    public string SurfaceTreatment { get; set; } = string.Empty;

    [JsonPropertyName("strength_grade")]
    public string StrengthGrade { get; set; } = string.Empty;

    [JsonPropertyName("last_inbound_time")]
    public long LastInboundTime { get; set; }

    [JsonPropertyName("inbound_count")]
    public long InboundCount { get; set; }
}

public sealed class InboundRecentSupplierItem
{
    [JsonPropertyName("supplier_id")]
    public string SupplierId { get; set; } = string.Empty;

    [JsonPropertyName("supplier_name")]
    public string SupplierName { get; set; } = string.Empty;

    [JsonPropertyName("supplier_code")]
    public string SupplierCode { get; set; } = string.Empty;

    [JsonPropertyName("default_tax_mode")]
    public string DefaultTaxMode { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_id")]
    public string OperatingEntityId { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_name")]
    public string OperatingEntityName { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_short_name")]
    public string OperatingEntityShortName { get; set; } = string.Empty;

    [JsonPropertyName("receipt_count")]
    public long ReceiptCount { get; set; }

    [JsonPropertyName("last_created_at")]
    public long LastCreatedAt { get; set; }
}

public sealed class InboundLatestPricesRequest
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("supplier_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SupplierId { get; set; }

    [JsonPropertyName("customer_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CustomerId { get; set; }

    [JsonPropertyName("material_ids")]
    public List<string> MaterialIds { get; set; } = [];
}

public sealed class InboundLatestPriceItem
{
    [JsonPropertyName("material_id")]
    public string MaterialId { get; set; } = string.Empty;

    [JsonPropertyName("price")]
    public decimal Price { get; set; }

    [JsonPropertyName("tax_mode")]
    public string TaxMode { get; set; } = string.Empty;

    [JsonPropertyName("source")]
    public string Source { get; set; } = string.Empty;

    [JsonPropertyName("last_date")]
    public long LastDate { get; set; }

    [JsonPropertyName("avg_quantity")]
    public decimal AvgQuantity { get; set; }

    [JsonPropertyName("count")]
    public long Count { get; set; }
}

public sealed class InboundPriceHistoryItem
{
    [JsonPropertyName("price")]
    public decimal Price { get; set; }

    [JsonPropertyName("since")]
    public long Since { get; set; }

    [JsonPropertyName("partner_id")]
    public string PartnerId { get; set; } = string.Empty;

    [JsonPropertyName("partner_name")]
    public string PartnerName { get; set; } = string.Empty;

    [JsonPropertyName("source_type")]
    public string SourceType { get; set; } = string.Empty;

    [JsonPropertyName("tax_mode")]
    public string TaxMode { get; set; } = string.Empty;

    [JsonPropertyName("order_code")]
    public string OrderCode { get; set; } = string.Empty;

    [JsonPropertyName("can_delete")]
    public bool CanDelete { get; set; }
}

public sealed class InboundSummaryQuery
{
    public string Side { get; set; } = "supplier";
    public string? SupplierId { get; set; }
    public string? CustomerId { get; set; }
    public string? OperatingEntityId { get; set; }
    public string? Type { get; set; }
    public string StartDate { get; set; } = string.Empty;
    public string EndDate { get; set; } = string.Empty;
}

public sealed class InboundSummaryRecord
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("partner_name")]
    public string PartnerName { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_id")]
    public string OperatingEntityId { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_name")]
    public string OperatingEntityName { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_short_name")]
    public string OperatingEntityShortName { get; set; } = string.Empty;

    [JsonPropertyName("receiving_date")]
    public long ReceivingDate { get; set; }

    [JsonPropertyName("material_id")]
    public string MaterialId { get; set; } = string.Empty;

    [JsonPropertyName("index")]
    public int Index { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("specification")]
    public string Specification { get; set; } = string.Empty;

    [JsonPropertyName("unit")]
    public string Unit { get; set; } = string.Empty;

    [JsonPropertyName("quantity")]
    public decimal Quantity { get; set; }

    [JsonPropertyName("price")]
    public decimal Price { get; set; }

    [JsonPropertyName("tax_mode")]
    public string TaxMode { get; set; } = string.Empty;

    [JsonPropertyName("billable_amount")]
    public decimal BillableAmount { get; set; }

    [JsonPropertyName("remark")]
    public string Remark { get; set; } = string.Empty;
}
