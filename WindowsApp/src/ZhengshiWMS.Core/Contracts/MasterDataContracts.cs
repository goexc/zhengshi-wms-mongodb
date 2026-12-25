using System.Text.Json.Serialization;

namespace ZhengshiWMS.Core.Contracts;

public sealed class CustomerItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("image")]
    public string Image { get; set; } = string.Empty;

    [JsonPropertyName("legal_representative")]
    public string LegalRepresentative { get; set; } = string.Empty;

    [JsonPropertyName("unified_social_credit_identifier")]
    public string UnifiedSocialCreditIdentifier { get; set; } = string.Empty;

    [JsonPropertyName("address")]
    public string Address { get; set; } = string.Empty;

    [JsonPropertyName("contact")]
    public string Contact { get; set; } = string.Empty;

    [JsonPropertyName("manager")]
    public string Manager { get; set; } = string.Empty;

    [JsonPropertyName("email")]
    public string Email { get; set; } = string.Empty;

    [JsonPropertyName("remark")]
    public string Remark { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("receivable_balance")]
    public decimal ReceivableBalance { get; set; }

    [JsonPropertyName("credit_balance")]
    public decimal CreditBalance { get; set; }

    [JsonPropertyName("default_tax_mode")]
    public string DefaultTaxMode { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_id")]
    public string OperatingEntityId { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_name")]
    public string OperatingEntityName { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_short_name")]
    public string OperatingEntityShortName { get; set; } = string.Empty;

    [JsonPropertyName("reconciled_until_date")]
    public long ReconciledUntilDate { get; set; }

    [JsonPropertyName("create_by")]
    public string CreateBy { get; set; } = string.Empty;

    [JsonPropertyName("created_at")]
    public long CreatedAt { get; set; }

    [JsonPropertyName("updated_at")]
    public long UpdatedAt { get; set; }

    [JsonIgnore]
    public string DisplayLabel => string.IsNullOrWhiteSpace(Code) ? Name : $"{Name}（{Code}）";
}

public sealed class SupplierItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("image")]
    public string Image { get; set; } = string.Empty;

    [JsonPropertyName("legal_representative")]
    public string LegalRepresentative { get; set; } = string.Empty;

    [JsonPropertyName("unified_social_credit_identifier")]
    public string UnifiedSocialCreditIdentifier { get; set; } = string.Empty;

    [JsonPropertyName("address")]
    public string Address { get; set; } = string.Empty;

    [JsonPropertyName("contact")]
    public string Contact { get; set; } = string.Empty;

    [JsonPropertyName("manager")]
    public string Manager { get; set; } = string.Empty;

    [JsonPropertyName("level")]
    public int Level { get; set; }

    [JsonPropertyName("email")]
    public string Email { get; set; } = string.Empty;

    [JsonPropertyName("remark")]
    public string Remark { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("payable_balance")]
    public decimal PayableBalance { get; set; }

    [JsonPropertyName("prepaid_balance")]
    public decimal PrepaidBalance { get; set; }

    [JsonPropertyName("default_tax_mode")]
    public string DefaultTaxMode { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_id")]
    public string OperatingEntityId { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_name")]
    public string OperatingEntityName { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_short_name")]
    public string OperatingEntityShortName { get; set; } = string.Empty;

    [JsonPropertyName("reconciled_until_date")]
    public long ReconciledUntilDate { get; set; }

    [JsonPropertyName("create_by")]
    public string CreateBy { get; set; } = string.Empty;

    [JsonPropertyName("created_at")]
    public long CreatedAt { get; set; }

    [JsonPropertyName("updated_at")]
    public long UpdatedAt { get; set; }

    [JsonIgnore]
    public string DisplayLabel => string.IsNullOrWhiteSpace(Code) ? Name : $"{Name}（{Code}）";
}

public sealed class CarrierItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("image")]
    public string Image { get; set; } = string.Empty;

    [JsonPropertyName("legal_representative")]
    public string LegalRepresentative { get; set; } = string.Empty;

    [JsonPropertyName("unified_social_credit_identifier")]
    public string UnifiedSocialCreditIdentifier { get; set; } = string.Empty;

    [JsonPropertyName("address")]
    public string Address { get; set; } = string.Empty;

    [JsonPropertyName("contact")]
    public string Contact { get; set; } = string.Empty;

    [JsonPropertyName("manager")]
    public string Manager { get; set; } = string.Empty;

    [JsonPropertyName("email")]
    public string Email { get; set; } = string.Empty;

    [JsonPropertyName("remark")]
    public string Remark { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("payable_balance")]
    public decimal PayableBalance { get; set; }

    [JsonPropertyName("prepaid_balance")]
    public decimal PrepaidBalance { get; set; }

    [JsonPropertyName("operating_entity_id")]
    public string OperatingEntityId { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_name")]
    public string OperatingEntityName { get; set; } = string.Empty;

    [JsonPropertyName("operating_entity_short_name")]
    public string OperatingEntityShortName { get; set; } = string.Empty;

    [JsonPropertyName("create_by")]
    public string CreateBy { get; set; } = string.Empty;

    [JsonPropertyName("created_at")]
    public long CreatedAt { get; set; }

    [JsonPropertyName("updated_at")]
    public long UpdatedAt { get; set; }

    [JsonIgnore]
    public string DisplayLabel => string.IsNullOrWhiteSpace(Code) ? Name : $"{Name}（{Code}）";
}

public sealed class OperatingEntityOption
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("short_name")]
    public string ShortName { get; set; } = string.Empty;

    [JsonPropertyName("taxpayer_type")]
    public string TaxpayerType { get; set; } = string.Empty;

    [JsonPropertyName("is_default")]
    public bool IsDefault { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("sort_id")]
    public long SortId { get; set; }

    [JsonIgnore]
    public string DisplayName => !string.IsNullOrWhiteSpace(ShortName) ? ShortName : Name;

    [JsonIgnore]
    public string DisplayLabel
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Id)) return DisplayName;
            var tags = new List<string>();
            if (IsDefault) tags.Add("默认");
            if (string.Equals(Status, "disabled", StringComparison.OrdinalIgnoreCase)) tags.Add("已停用");
            return tags.Count > 0 ? $"{DisplayName}（{string.Join("/", tags)}）" : DisplayName;
        }
    }
}

public sealed class MaterialItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("image")]
    public string Image { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("material")]
    public string Material { get; set; } = string.Empty;

    [JsonPropertyName("specification")]
    public string Specification { get; set; } = string.Empty;

    [JsonPropertyName("surface_treatment")]
    public string SurfaceTreatment { get; set; } = string.Empty;

    [JsonPropertyName("strength_grade")]
    public string StrengthGrade { get; set; } = string.Empty;

    [JsonPropertyName("quantity")]
    public decimal Quantity { get; set; }

    [JsonPropertyName("unit")]
    public string Unit { get; set; } = string.Empty;

    [JsonPropertyName("remark")]
    public string Remark { get; set; } = string.Empty;

    [JsonPropertyName("prices")]
    public List<MaterialPriceItem> Prices { get; set; } = [];

    [JsonPropertyName("creator")]
    public string Creator { get; set; } = string.Empty;

    [JsonPropertyName("creator_name")]
    public string CreatorName { get; set; } = string.Empty;

    [JsonPropertyName("created_at")]
    public long CreatedAt { get; set; }

    [JsonPropertyName("updated_at")]
    public long UpdatedAt { get; set; }
}

public sealed class MaterialQueryFilters
{
    public string? Name { get; set; }
    public string? Model { get; set; }
    public string? Specification { get; set; }
    public string? Material { get; set; }
    public string? SurfaceTreatment { get; set; }
    public string? StrengthGrade { get; set; }
}

public sealed class MaterialPriceItem
{
    [JsonPropertyName("price")]
    public decimal Price { get; set; }

    [JsonPropertyName("since")]
    public long Since { get; set; }

    [JsonPropertyName("customer_id")]
    public string CustomerId { get; set; } = string.Empty;

    [JsonPropertyName("customer_name")]
    public string CustomerName { get; set; } = string.Empty;

    [JsonPropertyName("source_type")]
    public string SourceType { get; set; } = string.Empty;

    [JsonPropertyName("source_quote_id")]
    public string SourceQuoteId { get; set; } = string.Empty;

    [JsonPropertyName("source_delivery_id")]
    public string SourceDeliveryId { get; set; } = string.Empty;

    [JsonPropertyName("source_valid")]
    public bool SourceValid { get; set; }

    [JsonPropertyName("source_invalid_reason")]
    public string SourceInvalidReason { get; set; } = string.Empty;
}

public sealed class MaterialLatestPricesRequest
{
    [JsonPropertyName("customer_id")]
    public string CustomerId { get; set; } = string.Empty;

    [JsonPropertyName("material_ids")]
    public List<string> MaterialIds { get; set; } = [];
}

public sealed class MaterialLatestPriceItem
{
    [JsonPropertyName("material_id")]
    public string MaterialId { get; set; } = string.Empty;

    [JsonPropertyName("price")]
    public decimal Price { get; set; }

    [JsonPropertyName("since")]
    public long Since { get; set; }

    [JsonPropertyName("source_type")]
    public string SourceType { get; set; } = string.Empty;

    [JsonPropertyName("source_quote_id")]
    public string SourceQuoteId { get; set; } = string.Empty;

    [JsonPropertyName("has_price")]
    public bool HasPrice { get; set; }

    [JsonPropertyName("avg_quantity")]
    public decimal AvgQuantity { get; set; }

    [JsonPropertyName("delivery_count")]
    public long DeliveryCount { get; set; }
}
