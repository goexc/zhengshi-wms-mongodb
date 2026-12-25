using System.Text.Json.Serialization;

namespace ZhengshiWMS.Core.Configuration;

public sealed class DeliveryPrintConfig
{
    [JsonPropertyName("printer_name")]
    public string PrinterName { get; set; } = string.Empty;

    [JsonPropertyName("paper_preset")]
    public string PaperPreset { get; set; } = "a5_landscape_a5r";

    [JsonPropertyName("copies")]
    public int Copies { get; set; } = 2;
}

public sealed class WindowLayoutConfig
{
    [JsonPropertyName("width")]
    public double Width { get; set; }

    [JsonPropertyName("height")]
    public double Height { get; set; }

    [JsonPropertyName("left")]
    public double Left { get; set; }

    [JsonPropertyName("top")]
    public double Top { get; set; }

    [JsonPropertyName("bounds_set")]
    public bool BoundsSet { get; set; }

    [JsonPropertyName("maximized")]
    public bool Maximized { get; set; }
}

public sealed class AppConfig
{
    [JsonPropertyName("api_base_url")]
    public string ApiBaseUrl { get; set; } = ClientConstants.DefaultApiBaseUrl;

    [JsonPropertyName("remember_user")]
    public bool RememberUser { get; set; } = true;

    [JsonPropertyName("keep_logged_in")]
    public bool KeepLoggedIn { get; set; } = true;

    [JsonPropertyName("mobile")]
    public string Mobile { get; set; } = string.Empty;

    [JsonPropertyName("delivery_print")]
    public DeliveryPrintConfig DeliveryPrint { get; set; } = new();

    [JsonPropertyName("window_layout")]
    public WindowLayoutConfig WindowLayout { get; set; } = new();

    [JsonPropertyName("default_landing_route")]
    public string DefaultLandingRoute { get; set; } = "/home";

    [JsonPropertyName("sidebar_collapsed")]
    public bool SidebarCollapsed { get; set; }

    [JsonPropertyName("report_printer_name")]
    public string ReportPrinterName { get; set; } = string.Empty;

    public static AppConfig CreateDefault() => new()
    {
        ApiBaseUrl = ClientConstants.DefaultApiBaseUrl,
        RememberUser = true,
        KeepLoggedIn = true,
        DeliveryPrint = new DeliveryPrintConfig(),
        WindowLayout = new WindowLayoutConfig(),
        DefaultLandingRoute = "/home",
        SidebarCollapsed = false,
        ReportPrinterName = string.Empty
    };

    public static string ResolveImageBaseUrl()
    {
        var env = Environment.GetEnvironmentVariable(ClientConstants.ImageBaseUrlEnv);
        return string.IsNullOrWhiteSpace(env) ? ClientConstants.DefaultImageBaseUrl : env.Trim();
    }
}

public sealed class CachedSession
{
    [JsonPropertyName("token")]
    public string Token { get; set; } = string.Empty;

    [JsonPropertyName("expires_at")]
    public long ExpiresAt { get; set; }

    [JsonPropertyName("mobile")]
    public string Mobile { get; set; } = string.Empty;

    [JsonPropertyName("api_base_url")]
    public string ApiBaseUrl { get; set; } = string.Empty;

    public bool IsStructurallyValid()
        => !string.IsNullOrWhiteSpace(Token)
           && ExpiresAt > 0
           && !string.IsNullOrWhiteSpace(ApiBaseUrl);
}
