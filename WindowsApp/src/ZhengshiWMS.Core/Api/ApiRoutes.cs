namespace ZhengshiWMS.Core.Api;

public readonly record struct ApiRouteContract(string Method, string Path);

/// <summary>
/// 静态 API 路由注册表：供 WmsApiClient 调用、单元测试与跨端契约校检脚本 verify-contracts.mjs 共同消费。
/// </summary>
public static class ApiRoutes
{
    public const string AuthLogin = "/auth/login";
    public const string AuthLogout = "/auth/logout";
    public const string AccountProfile = "/account/profile";
    public const string AccountMenu = "/account/menu";

    public const string CustomerList = "/customer/list";
    public const string OperatingEntityOptions = "/operating-entity/options";
    public const string MaterialPage = "/material";
    public const string MaterialPrices = "/material/price";
    public const string MaterialLatestPrices = "/material/price/latest";

    public const string OutboundPage = "/outbound/page";
    public const string OutboundMaterials = "/outbound/materials";
    public const string OutboundCustomerMaterials = "/outbound/customer-materials";
    public const string OutboundRecentCustomers = "/outbound/recent-customers";
    public const string OutboundDispatch = "/outbound/dispatch";
    public const string OutboundReceipt = "/outbound/receipt";
    public const string OutboundFastDeparture = "/outbound/fast_departure";

    public const string ImagesUpload = "/images";

    public static readonly IReadOnlyList<ApiRouteContract> RegisteredRoutes =
    [
        new("POST", AuthLogin),
        new("POST", AuthLogout),
        new("GET", AccountProfile),
        new("GET", AccountMenu),
        new("GET", CustomerList),
        new("GET", OperatingEntityOptions),
        new("GET", MaterialPage),
        new("GET", MaterialPrices),
        new("POST", MaterialLatestPrices),
        new("GET", OutboundPage),
        new("GET", OutboundMaterials),
        new("GET", OutboundCustomerMaterials),
        new("GET", OutboundRecentCustomers),
        new("POST", OutboundDispatch),
        new("PATCH", OutboundDispatch),
        new("PATCH", OutboundReceipt),
        new("POST", OutboundFastDeparture),
        new("POST", ImagesUpload),
    ];
}
