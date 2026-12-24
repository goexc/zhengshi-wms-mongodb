namespace ZhengshiWMS.Core.Configuration;

public static class ClientConstants
{
    public const string DefaultApiBaseUrl = "https://wmsx.api.goexc.cn:1443";
    public const string ApiBaseUrlEnv = "ZHENGSHI_WMS_API_BASE_URL";
    public const string DefaultImageBaseUrl = "https://wms.file.goexc.cn/images/";
    public const string ImageBaseUrlEnv = "ZHENGSHI_WMS_IMAGE_BASE_URL";
    public const string AppVersion = "3.0.0";
    public const long VersionCode = 30000;
    public const string AppId = "zhengshi-wms-windows";
    public const string SingleInstanceMutexName = @"Local\ZhengshiWMS.WindowsApp";
    public const string SingleInstancePipeName = "ZhengshiWMS.WindowsApp.Activate";
    public const string DeviceType = "windows";
    public const string OutboundReceiptImageScope = "outbound_receipt";
}

public static class OutboundTypes
{
    public const string Sale = "销售出库";
    public const string Sample = "样品出库";
    public const string Gift = "赠品出库";

    public static readonly IReadOnlyList<string> All = [Sale, Sample, Gift];

    public static bool IsValid(string? value)
        => !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim(), StringComparer.Ordinal);
}

public static class OutboundStatuses
{
    public const string Dispatched = "已出库";
    public const string Signed = "已签收";
}

public static class TaxModes
{
    public const string Included = "tax_included";
    public const string Excluded = "tax_excluded";

    public static string Normalize(string? value)
        => string.Equals(value?.Trim(), Excluded, StringComparison.Ordinal) ? Excluded : Included;

    public static string Label(string? value)
        => Normalize(value) == Excluded ? "未税" : "含税";
}
