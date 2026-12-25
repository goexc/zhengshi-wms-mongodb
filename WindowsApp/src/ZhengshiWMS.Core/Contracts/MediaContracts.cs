using System.Text.Json.Serialization;

namespace ZhengshiWMS.Core.Contracts;

public sealed class ImageLibraryItem
{
    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    [JsonPropertyName("alt")]
    public string Alt { get; set; } = string.Empty;
}

public sealed class ImageLibraryQuery
{
    public int Page { get; set; } = 1;
    public int Size { get; set; } = 30;
    public string? Name { get; set; }
    public string? Scope { get; set; }
}
