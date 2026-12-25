using System.Text.Json.Serialization;

namespace ZhengshiWMS.Core.Contracts;

public sealed class PlanItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("customer_id")]
    public string CustomerId { get; set; } = string.Empty;

    [JsonPropertyName("customer_name")]
    public string CustomerName { get; set; } = string.Empty;

    [JsonPropertyName("supplier_id")]
    public string SupplierId { get; set; } = string.Empty;

    [JsonPropertyName("supplier_name")]
    public string SupplierName { get; set; } = string.Empty;

    [JsonPropertyName("material_id")]
    public string MaterialId { get; set; } = string.Empty;

    [JsonPropertyName("material_name")]
    public string MaterialName { get; set; } = string.Empty;

    [JsonPropertyName("material_model")]
    public string MaterialModel { get; set; } = string.Empty;

    [JsonPropertyName("material_image")]
    public string MaterialImage { get; set; } = string.Empty;

    [JsonPropertyName("material_unit")]
    public string MaterialUnit { get; set; } = string.Empty;

    [JsonPropertyName("material_quantity")]
    public decimal MaterialQuantity { get; set; }

    [JsonPropertyName("deadline")]
    public long Deadline { get; set; }
}

public sealed class PlanAddRequest
{
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("customer_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CustomerId { get; set; }

    [JsonPropertyName("supplier_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SupplierId { get; set; }

    [JsonPropertyName("material_id")]
    public string MaterialId { get; set; } = string.Empty;

    [JsonPropertyName("material_quantity")]
    public decimal MaterialQuantity { get; set; }

    [JsonPropertyName("deadline")]
    public string Deadline { get; set; } = string.Empty;
}

public sealed class PlanUpdateRequest
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("material_quantity")]
    public decimal MaterialQuantity { get; set; }

    [JsonPropertyName("deadline")]
    public string Deadline { get; set; } = string.Empty;
}

public sealed class PlanStatusRequest
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;
}

public sealed class PlanIdRequest
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;
}

public sealed class PlanPageQuery
{
    public int Page { get; set; } = 1;
    public int Size { get; set; } = 10;
    public string? Status { get; set; }
}
