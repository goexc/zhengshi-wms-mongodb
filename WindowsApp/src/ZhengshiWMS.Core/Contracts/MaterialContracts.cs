using System.Text.Json.Serialization;

namespace ZhengshiWMS.Core.Contracts;

public sealed class MaterialSaveRequest
{
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("image")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Image { get; set; }

    [JsonPropertyName("material")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Material { get; set; }

    [JsonPropertyName("specification")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Specification { get; set; }

    [JsonPropertyName("surface_treatment")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SurfaceTreatment { get; set; }

    [JsonPropertyName("strength_grade")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? StrengthGrade { get; set; }

    [JsonPropertyName("quantity")]
    public decimal Quantity { get; set; }

    [JsonPropertyName("unit")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Unit { get; set; }

    [JsonPropertyName("remark")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Remark { get; set; }

    [JsonPropertyName("price")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Price { get; set; }
}

public sealed class NewCustomerMaterialQuery
{
    public int Page { get; set; } = 1;
    public int Size { get; set; } = 10;
    public string CustomerId { get; set; } = string.Empty;
    public string StartTime { get; set; } = string.Empty;
    public string EndTime { get; set; } = string.Empty;
    public string? QuoteStatus { get; set; }
    public string? MaterialName { get; set; }
    public string? MaterialModel { get; set; }
}

public sealed class NewCustomerMaterialExportRequest
{
    [JsonPropertyName("customer_id")]
    public string CustomerId { get; set; } = string.Empty;

    [JsonPropertyName("start_time")]
    public string StartTime { get; set; } = string.Empty;

    [JsonPropertyName("end_time")]
    public string EndTime { get; set; } = string.Empty;

    [JsonPropertyName("quote_status")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? QuoteStatus { get; set; }

    [JsonPropertyName("material_name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MaterialName { get; set; }

    [JsonPropertyName("material_model")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MaterialModel { get; set; }
}

public sealed class NewCustomerMaterialItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("customer_id")]
    public string CustomerId { get; set; } = string.Empty;

    [JsonPropertyName("customer_name")]
    public string CustomerName { get; set; } = string.Empty;

    [JsonPropertyName("material_id")]
    public string MaterialId { get; set; } = string.Empty;

    [JsonPropertyName("material_name")]
    public string MaterialName { get; set; } = string.Empty;

    [JsonPropertyName("material_model")]
    public string MaterialModel { get; set; } = string.Empty;

    [JsonPropertyName("material_specification")]
    public string MaterialSpecification { get; set; } = string.Empty;

    [JsonPropertyName("material_unit")]
    public string MaterialUnit { get; set; } = string.Empty;

    [JsonPropertyName("first_delivery_time")]
    public long FirstDeliveryTime { get; set; }

    [JsonPropertyName("first_delivery_order_code")]
    public string FirstDeliveryOrderCode { get; set; } = string.Empty;

    [JsonPropertyName("first_delivery_quantity")]
    public decimal FirstDeliveryQuantity { get; set; }

    [JsonPropertyName("first_delivery_price")]
    public decimal FirstDeliveryPrice { get; set; }

    [JsonPropertyName("quote_status")]
    public string QuoteStatus { get; set; } = string.Empty;

    [JsonPropertyName("latest_quote_id")]
    public string LatestQuoteId { get; set; } = string.Empty;

    [JsonPropertyName("latest_quote_no")]
    public string LatestQuoteNo { get; set; } = string.Empty;

    [JsonPropertyName("latest_price")]
    public decimal LatestPrice { get; set; }
}

public sealed class MaterialDeliveryRebuildTask
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("order_count")]
    public long OrderCount { get; set; }

    [JsonPropertyName("delivery_count")]
    public long DeliveryCount { get; set; }

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;

    [JsonPropertyName("error_message")]
    public string ErrorMessage { get; set; } = string.Empty;

    [JsonPropertyName("creator_id")]
    public string CreatorId { get; set; } = string.Empty;

    [JsonPropertyName("creator_name")]
    public string CreatorName { get; set; } = string.Empty;

    [JsonPropertyName("created_at")]
    public long CreatedAt { get; set; }

    [JsonPropertyName("started_at")]
    public long StartedAt { get; set; }

    [JsonPropertyName("finished_at")]
    public long FinishedAt { get; set; }

    [JsonPropertyName("updated_at")]
    public long UpdatedAt { get; set; }
}

public sealed class MaterialQuoteCostItem
{
    [JsonPropertyName("index")]
    public int Index { get; set; }

    [JsonPropertyName("category_code")]
    public string CategoryCode { get; set; } = string.Empty;

    [JsonPropertyName("category_name")]
    public string CategoryName { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    [JsonPropertyName("custom")]
    public bool Custom { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    [JsonPropertyName("remark")]
    public string Remark { get; set; } = string.Empty;
}

public sealed class MaterialQuoteItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("quote_no")]
    public string QuoteNo { get; set; } = string.Empty;

    [JsonPropertyName("customer_id")]
    public string CustomerId { get; set; } = string.Empty;

    [JsonPropertyName("customer_name")]
    public string CustomerName { get; set; } = string.Empty;

    [JsonPropertyName("material_id")]
    public string MaterialId { get; set; } = string.Empty;

    [JsonPropertyName("material_name")]
    public string MaterialName { get; set; } = string.Empty;

    [JsonPropertyName("material_model")]
    public string MaterialModel { get; set; } = string.Empty;

    [JsonPropertyName("material_specification")]
    public string MaterialSpecification { get; set; } = string.Empty;

    [JsonPropertyName("material_unit")]
    public string MaterialUnit { get; set; } = string.Empty;

    [JsonPropertyName("delivery_id")]
    public string DeliveryId { get; set; } = string.Empty;

    [JsonPropertyName("source_order_code")]
    public string SourceOrderCode { get; set; } = string.Empty;

    [JsonPropertyName("quote_mode")]
    public string QuoteMode { get; set; } = "detailed";

    [JsonPropertyName("status")]
    public string Status { get; set; } = "draft";

    [JsonPropertyName("currency")]
    public string Currency { get; set; } = "CNY";

    [JsonPropertyName("cost_items")]
    public List<MaterialQuoteCostItem> CostItems { get; set; } = [];

    [JsonPropertyName("simple_price")]
    public decimal SimplePrice { get; set; }

    [JsonPropertyName("total_cost")]
    public decimal TotalCost { get; set; }

    [JsonPropertyName("profit_rate")]
    public decimal ProfitRate { get; set; }

    [JsonPropertyName("profit_amount")]
    public decimal ProfitAmount { get; set; }

    [JsonPropertyName("tax_rate")]
    public decimal TaxRate { get; set; }

    [JsonPropertyName("tax_amount")]
    public decimal TaxAmount { get; set; }

    [JsonPropertyName("final_price")]
    public decimal FinalPrice { get; set; }

    [JsonPropertyName("total_amount")]
    public decimal TotalAmount { get; set; }

    [JsonPropertyName("valid_from")]
    public long ValidFrom { get; set; }

    [JsonPropertyName("valid_to")]
    public long ValidTo { get; set; }

    [JsonPropertyName("remark")]
    public string Remark { get; set; } = string.Empty;

    [JsonPropertyName("source_valid")]
    public bool SourceValid { get; set; } = true;

    [JsonPropertyName("source_invalid_reason")]
    public string SourceInvalidReason { get; set; } = string.Empty;

    [JsonPropertyName("creator_id")]
    public string CreatorId { get; set; } = string.Empty;

    [JsonPropertyName("creator_name")]
    public string CreatorName { get; set; } = string.Empty;

    [JsonPropertyName("created_at")]
    public long CreatedAt { get; set; }

    [JsonPropertyName("updated_at")]
    public long UpdatedAt { get; set; }
}

public sealed class MaterialQuoteSaveRequest
{
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; set; }

    [JsonPropertyName("delivery_id")]
    public string DeliveryId { get; set; } = string.Empty;

    [JsonPropertyName("quote_mode")]
    public string QuoteMode { get; set; } = "detailed";

    [JsonPropertyName("currency")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Currency { get; set; }

    [JsonPropertyName("cost_items")]
    public List<MaterialQuoteCostItem> CostItems { get; set; } = [];

    [JsonPropertyName("simple_price")]
    public decimal SimplePrice { get; set; }

    [JsonPropertyName("profit_amount")]
    public decimal ProfitAmount { get; set; }

    [JsonPropertyName("tax_rate")]
    public decimal TaxRate { get; set; }

    [JsonPropertyName("final_price")]
    public decimal FinalPrice { get; set; }

    [JsonPropertyName("valid_from")]
    public long ValidFrom { get; set; }

    [JsonPropertyName("valid_to")]
    public long ValidTo { get; set; }

    [JsonPropertyName("remark")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Remark { get; set; }
}

public sealed class MaterialQuotePageQuery
{
    public int Page { get; set; } = 1;
    public int Size { get; set; } = 20;
    public string? CustomerId { get; set; }
    public string? MaterialId { get; set; }
    public string? DeliveryId { get; set; }
    public string? Status { get; set; }
    public string? QuoteMode { get; set; }
    public string? MaterialName { get; set; }
    public string? MaterialModel { get; set; }
}

public sealed class MaterialQuoteIdRequest
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;
}

public sealed class MaterialQuotePriceRequest
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("final_price")]
    public decimal FinalPrice { get; set; }

    [JsonPropertyName("effective_at")]
    public long EffectiveAt { get; set; }

    [JsonPropertyName("remark")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Remark { get; set; }
}
