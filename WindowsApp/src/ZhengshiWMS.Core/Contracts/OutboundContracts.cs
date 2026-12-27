using System.Text.Json.Serialization;

namespace ZhengshiWMS.Core.Contracts;

public sealed class OutboundDispatchSnapshot
{
    [JsonPropertyName("index")]
    public int Index { get; set; }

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

    [JsonPropertyName("quantity")]
    public decimal Quantity { get; set; }
}

public sealed class OutboundOrderMaterial
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("order_code")]
    public string OrderCode { get; set; } = string.Empty;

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

    [JsonPropertyName("price")]
    public decimal Price { get; set; }

    [JsonPropertyName("tax_mode")]
    public string TaxMode { get; set; } = string.Empty;

    [JsonPropertyName("billable_amount")]
    public decimal BillableAmount { get; set; }

    [JsonPropertyName("quantity")]
    public decimal Quantity { get; set; }

    [JsonPropertyName("weight")]
    public decimal Weight { get; set; }

    [JsonPropertyName("unit")]
    public string Unit { get; set; } = string.Empty;
}

public sealed class OutboundOrderItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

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

    [JsonIgnore]
    public string OperatingEntityDisplayName =>
        !string.IsNullOrWhiteSpace(OperatingEntityShortName)
            ? OperatingEntityShortName.Trim()
            : OperatingEntityName.Trim();

    [JsonPropertyName("carrier_id")]
    public string CarrierId { get; set; } = string.Empty;

    [JsonPropertyName("carrier_name")]
    public string CarrierName { get; set; } = string.Empty;

    [JsonPropertyName("carrier_cost")]
    public decimal CarrierCost { get; set; }

    [JsonPropertyName("other_cost")]
    public decimal OtherCost { get; set; }

    [JsonPropertyName("departure_time")]
    public long DepartureTime { get; set; }

    [JsonPropertyName("receipt_time")]
    public long ReceiptTime { get; set; }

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

    [JsonPropertyName("ar_status")]
    public string ArStatus { get; set; } = string.Empty;

    [JsonPropertyName("finance_status")]
    public string FinanceStatus { get; set; } = string.Empty;

    [JsonPropertyName("revision_no")]
    public long RevisionNo { get; set; }

    [JsonPropertyName("inventory_deducted")]
    public bool InventoryDeducted { get; set; }

    [JsonPropertyName("lock_flags")]
    public List<string> LockFlags { get; set; } = [];

    [JsonPropertyName("locked_at")]
    public long LockedAt { get; set; }

    [JsonPropertyName("locked_by")]
    public string LockedBy { get; set; } = string.Empty;

    [JsonPropertyName("lock_remark")]
    public string LockRemark { get; set; } = string.Empty;

    [JsonPropertyName("delivery_changed")]
    public bool DeliveryChanged { get; set; }

    [JsonPropertyName("delivery_has_mark")]
    public bool DeliveryHasMark { get; set; }

    [JsonPropertyName("delivery_remark")]
    public string DeliveryRemark { get; set; } = string.Empty;

    [JsonPropertyName("delivered_by")]
    public string DeliveredBy { get; set; } = string.Empty;

    [JsonPropertyName("approved_at")]
    public long ApprovedAt { get; set; }

    [JsonPropertyName("approved_by")]
    public string ApprovedBy { get; set; } = string.Empty;

    [JsonPropertyName("reject_reason")]
    public string RejectReason { get; set; } = string.Empty;

    [JsonPropertyName("creator_name")]
    public string CreatorName { get; set; } = string.Empty;

    [JsonPropertyName("created_at")]
    public long CreatedAt { get; set; }

    [JsonPropertyName("annex")]
    public List<string> Annex { get; set; } = [];

    [JsonPropertyName("remark")]
    public string Remark { get; set; } = string.Empty;

    [JsonPropertyName("dispatch_materials")]
    public List<OutboundDispatchSnapshot> DispatchMaterials { get; set; } = [];

    [JsonPropertyName("materials")]
    public List<OutboundOrderMaterial> Materials { get; set; } = [];
}

public sealed class OutboundOrdersQuery
{
    public int Page { get; set; } = 1;
    public int Size { get; set; } = 20;
    public string? Code { get; set; }
    public string? Status { get; set; }
    public string? Type { get; set; }
    public string? PriceStatus { get; set; }
    public string? FinanceStatus { get; set; }
    public int? PendingFinance { get; set; }
    public string? Model { get; set; }
    public string? CustomerId { get; set; }
    public string? OperatingEntityId { get; set; }
    public string? StartTime { get; set; }
    public string? EndTime { get; set; }
}

public sealed class OutboundDispatchMaterial
{
    [JsonPropertyName("material_id")]
    public string MaterialId { get; set; } = string.Empty;

    [JsonPropertyName("quantity")]
    public decimal Quantity { get; set; }
}

public sealed class OutboundDispatchRequest
{
    [JsonPropertyName("code")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Code { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("customer_id")]
    public string CustomerId { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OperatingEntityId { get; set; }

    [JsonPropertyName("departure_time")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DepartureTime { get; set; }

    [JsonPropertyName("remark")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Remark { get; set; }

    [JsonPropertyName("materials")]
    public List<OutboundDispatchMaterial> Materials { get; set; } = [];
}

public sealed class OutboundDispatchUpdateRequest
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("revision_no")]
    public long RevisionNo { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("customer_id")]
    public string CustomerId { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OperatingEntityId { get; set; }

    [JsonPropertyName("departure_time")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DepartureTime { get; set; }

    [JsonPropertyName("remark")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Remark { get; set; }

    [JsonPropertyName("materials")]
    public List<OutboundDispatchMaterial> Materials { get; set; } = [];
}

public sealed class OutboundDispatchData
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;
}

public sealed class OutboundCustomerMaterialItem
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

    [JsonPropertyName("last_delivery_time")]
    public long LastDeliveryTime { get; set; }

    [JsonPropertyName("delivery_count")]
    public long DeliveryCount { get; set; }
}

public sealed class OutboundRecentCustomerItem
{
    [JsonPropertyName("customer_id")]
    public string CustomerId { get; set; } = string.Empty;

    [JsonPropertyName("customer_name")]
    public string CustomerName { get; set; } = string.Empty;

    [JsonPropertyName("customer_code")]
    public string CustomerCode { get; set; } = string.Empty;

    [JsonPropertyName("default_tax_mode")]
    public string DefaultTaxMode { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_id")]
    public string OperatingEntityId { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_name")]
    public string OperatingEntityName { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_short_name")]
    public string OperatingEntityShortName { get; set; } = string.Empty;

    [JsonPropertyName("order_count")]
    public long OrderCount { get; set; }

    [JsonPropertyName("last_created_at")]
    public long LastCreatedAt { get; set; }
}

public sealed class OutboundOrderReceiptRequest
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("revision_no")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? RevisionNo { get; set; }

    [JsonPropertyName("receipt_time")]
    public long ReceiptTime { get; set; }

    [JsonPropertyName("annex")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Annex { get; set; }

    [JsonPropertyName("materials")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<OutboundDispatchMaterial>? Materials { get; set; }

    [JsonPropertyName("delivery_has_mark")]
    public bool DeliveryHasMark { get; set; }

    [JsonPropertyName("delivery_remark")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DeliveryRemark { get; set; }
}

public sealed class FastOutboundMaterialRequest
{
    [JsonPropertyName("material_id")]
    public string MaterialId { get; set; } = string.Empty;

    [JsonPropertyName("price")]
    public decimal Price { get; set; }

    [JsonPropertyName("quantity")]
    public decimal Quantity { get; set; }

    [JsonPropertyName("tax_mode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TaxMode { get; set; }
}

public sealed class FastOutboundRequest
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("customer_id")]
    public string CustomerId { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OperatingEntityId { get; set; }

    [JsonPropertyName("departure_time")]
    public string DepartureTime { get; set; } = string.Empty;

    [JsonPropertyName("picking_time")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PickingTime { get; set; }

    [JsonPropertyName("packing_time")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PackingTime { get; set; }

    [JsonPropertyName("weighing_time")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WeighingTime { get; set; }

    [JsonPropertyName("receipt_time")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReceiptTime { get; set; }

    [JsonPropertyName("tax_mode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TaxMode { get; set; }

    [JsonPropertyName("annex")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Annex { get; set; }

    [JsonPropertyName("remark")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Remark { get; set; }

    [JsonPropertyName("materials")]
    public List<FastOutboundMaterialRequest> Materials { get; set; } = [];
}

public sealed class OutboundCorrectMaterial
{
    [JsonPropertyName("material_id")]
    public string MaterialId { get; set; } = string.Empty;

    [JsonPropertyName("price")]
    public decimal Price { get; set; }

    [JsonPropertyName("quantity")]
    public decimal Quantity { get; set; }

    [JsonPropertyName("tax_mode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TaxMode { get; set; }
}

public sealed class OutboundFinanceApproveRequest
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("revision_no")]
    public long RevisionNo { get; set; }

    [JsonPropertyName("type")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Type { get; set; }

    [JsonPropertyName("operating_entity_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OperatingEntityId { get; set; }

    [JsonPropertyName("tax_mode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TaxMode { get; set; }

    [JsonPropertyName("receipt_time")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? ReceiptTime { get; set; }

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
    public List<OutboundCorrectMaterial> Materials { get; set; } = [];
}

public sealed class OutboundFinanceRejectRequest
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("revision_no")]
    public long RevisionNo { get; set; }

    [JsonPropertyName("reason")]
    public string Reason { get; set; } = string.Empty;
}

public sealed class OutboundMaterialPrice
{
    [JsonPropertyName("material_id")]
    public string MaterialId { get; set; } = string.Empty;

    [JsonPropertyName("price")]
    public decimal Price { get; set; }

    [JsonPropertyName("tax_mode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TaxMode { get; set; }
}

public sealed class OutboundOrderReviseRequest
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("customer_id")]
    public string CustomerId { get; set; } = string.Empty;

    [JsonPropertyName("materials_price")]
    public List<OutboundMaterialPrice> MaterialsPrice { get; set; } = [];
}

public sealed class OutboundOrderCorrectRequest
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("revision_no")]
    public long RevisionNo { get; set; }

    [JsonPropertyName("customer_id")]
    public string CustomerId { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OperatingEntityId { get; set; }

    [JsonPropertyName("type")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Type { get; set; }

    [JsonPropertyName("tax_mode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TaxMode { get; set; }

    [JsonPropertyName("remark")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Remark { get; set; }

    [JsonPropertyName("reason")]
    public string Reason { get; set; } = string.Empty;

    [JsonPropertyName("materials")]
    public List<OutboundCorrectMaterial> Materials { get; set; } = [];
}

public sealed class OutboundRemoveInventory
{
    [JsonPropertyName("inventory_id")]
    public string InventoryId { get; set; } = string.Empty;

    [JsonPropertyName("material_id")]
    public string MaterialId { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("unit")]
    public string Unit { get; set; } = string.Empty;

    [JsonPropertyName("warehouse_name")]
    public string WarehouseName { get; set; } = string.Empty;

    [JsonPropertyName("release_locked_quantity")]
    public decimal ReleaseLockedQuantity { get; set; }

    [JsonPropertyName("restore_available_quantity")]
    public decimal RestoreAvailableQuantity { get; set; }
}

public sealed class OutboundRemovePreview
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("customer_name")]
    public string CustomerName { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("allowed")]
    public bool Allowed { get; set; }

    [JsonPropertyName("block_reason")]
    public string BlockReason { get; set; } = string.Empty;

    [JsonPropertyName("preview_token")]
    public string PreviewToken { get; set; } = string.Empty;

    [JsonPropertyName("transaction_count")]
    public long TransactionCount { get; set; }

    [JsonPropertyName("receivable_reduction")]
    public decimal ReceivableReduction { get; set; }

    [JsonPropertyName("receivable_before")]
    public decimal ReceivableBefore { get; set; }

    [JsonPropertyName("credit_before")]
    public decimal CreditBefore { get; set; }

    [JsonPropertyName("receivable_after")]
    public decimal ReceivableAfter { get; set; }

    [JsonPropertyName("credit_after")]
    public decimal CreditAfter { get; set; }

    [JsonPropertyName("inventorys")]
    public List<OutboundRemoveInventory> Inventorys { get; set; } = [];
}

public sealed class OutboundSummaryQuery
{
    public string CustomerId { get; set; } = string.Empty;
    public string? OperatingEntityId { get; set; }
    public string StartDate { get; set; } = string.Empty;
    public string EndDate { get; set; } = string.Empty;
}

public sealed class OutboundOrderRecord
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_id")]
    public string OperatingEntityId { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_name")]
    public string OperatingEntityName { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_short_name")]
    public string OperatingEntityShortName { get; set; } = string.Empty;

    [JsonPropertyName("departure_date")]
    public long DepartureDate { get; set; }

    [JsonPropertyName("receipt_date")]
    public long ReceiptDate { get; set; }

    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("order_code")]
    public string OrderCode { get; set; } = string.Empty;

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

    [JsonPropertyName("price")]
    public decimal Price { get; set; }

    [JsonPropertyName("tax_mode")]
    public string TaxMode { get; set; } = string.Empty;

    [JsonPropertyName("billable_amount")]
    public decimal BillableAmount { get; set; }

    [JsonPropertyName("quantity")]
    public decimal Quantity { get; set; }

    [JsonPropertyName("weight")]
    public decimal Weight { get; set; }

    [JsonPropertyName("unit")]
    public string Unit { get; set; } = string.Empty;

    [JsonIgnore]
    public string EffectiveOrderCode => !string.IsNullOrWhiteSpace(OrderCode) ? OrderCode : Code;
}
