using ZhengshiWMS.Core.Contracts;

namespace ZhengshiWMS.Core.Api;

public interface IWmsApiClient
{
    string BaseUrl { get; }
    event Action? UnauthorizedDetected;

    void ConfigureBaseUrl(string baseUrl);
    void SetToken(string? token);

    Task<LoginData> LoginAsync(string mobile, string password, CancellationToken ct = default);
    Task LogoutAsync(CancellationToken ct = default);
    Task<UserProfile> GetProfileAsync(CancellationToken ct = default);
    Task<AccountPermissions> GetPermissionsAsync(CancellationToken ct = default);

    Task<IReadOnlyList<CustomerItem>> GetCustomersAsync(CancellationToken ct = default);
    Task<IReadOnlyList<OperatingEntityOption>> GetOperatingEntityOptionsAsync(string status = "active", CancellationToken ct = default);
    Task<PaginateData<MaterialItem>> GetMaterialsAsync(int page, int size, MaterialQueryFilters? filters = null, CancellationToken ct = default);
    Task<IReadOnlyList<MaterialPriceItem>> GetMaterialPricesAsync(string materialId, string? customerId, CancellationToken ct = default);
    Task<IReadOnlyList<MaterialLatestPriceItem>> GetLatestMaterialPricesAsync(string customerId, IReadOnlyList<string> materialIds, CancellationToken ct = default);

    Task<PaginateData<OutboundOrderItem>> GetOutboundOrdersAsync(OutboundOrdersQuery query, CancellationToken ct = default);
    Task<OutboundOrderItem?> FindOutboundByCodeAsync(string code, CancellationToken ct = default);
    Task<IReadOnlyList<OutboundOrderMaterial>> GetOutboundMaterialsAsync(string orderCode, CancellationToken ct = default);
    Task<IReadOnlyList<OutboundCustomerMaterialItem>> GetCustomerMaterialsAsync(string customerId, string? keyword = null, int limit = 60, CancellationToken ct = default);
    Task<IReadOnlyList<OutboundRecentCustomerItem>> GetRecentCustomersAsync(int days = 5, int limit = 5, CancellationToken ct = default);

    Task<OutboundDispatchData> DispatchOutboundAsync(OutboundDispatchRequest request, CancellationToken ct = default);
    Task UpdateDispatchOutboundAsync(OutboundDispatchUpdateRequest request, CancellationToken ct = default);
    Task ReceiptOutboundAsync(OutboundOrderReceiptRequest request, CancellationToken ct = default);
    Task FastDepartureOutboundAsync(FastOutboundRequest request, CancellationToken ct = default);

    Task<string> UploadScopedImageAsync(string filePath, string scope, CancellationToken ct = default);
    Task<byte[]> DownloadImageAsync(string imageReference, CancellationToken ct = default);
}
