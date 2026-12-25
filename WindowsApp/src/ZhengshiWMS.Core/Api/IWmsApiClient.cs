namespace ZhengshiWMS.Core.Api;

/// <summary>
/// 聚合 API 客户端门面：保持向后兼容，同时允许新模块按需依赖细粒度领域接口。
/// </summary>
public interface IWmsApiClient : IAuthApiClient, IMasterDataApiClient, IMaterialApiClient, IPlanApiClient, IAclApiClient, IOutboundApiClient, IInboundApiClient, IPartnerApiClient, IFinanceApiClient, IMediaApiClient
{
    string BaseUrl { get; }
    event Action? UnauthorizedDetected;

    void ConfigureBaseUrl(string baseUrl);
    void SetToken(string? token);
}
