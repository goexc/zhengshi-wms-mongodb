using System.Text.Json;
using System.Text.Json.Serialization;

namespace ZhengshiWMS.Core.Contracts;

public sealed class ApiEnvelope<T>
{
    [JsonPropertyName("code")]
    public int Code { get; set; }

    [JsonPropertyName("msg")]
    public string Msg { get; set; } = string.Empty;

    [JsonPropertyName("data")]
    public T? Data { get; set; }
}

public sealed class RawApiEnvelope
{
    [JsonPropertyName("code")]
    public int Code { get; set; }

    [JsonPropertyName("msg")]
    public string Msg { get; set; } = string.Empty;

    [JsonPropertyName("data")]
    public JsonElement Data { get; set; }
}

public sealed class PaginateData<T>
{
    [JsonPropertyName("total")]
    public long Total { get; set; }

    [JsonPropertyName("list")]
    public List<T> List { get; set; } = [];
}

public sealed class ImageUrlData
{
    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;
}

/// <summary>
/// 单据锁定/解锁请求（出库单与入库单共用，严格对齐 api/apis/inbound.api DocumentLockRequest）。
/// </summary>
public sealed class DocumentLockRequest
{
    [JsonPropertyName("ids")]
    public List<string> Ids { get; set; } = [];

    [JsonPropertyName("action")]
    public string Action { get; set; } = "lock";

    [JsonPropertyName("flags")]
    public List<string> Flags { get; set; } = [];

    [JsonPropertyName("remark")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Remark { get; set; }
}
