using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Storage;

namespace ZhengshiWMS.Core.Api;

public sealed class WmsApiClient : IWmsApiClient
{
    private readonly WmsHttpTransport _transport;

    public WmsHttpTransport Transport => _transport;

    public event Action? UnauthorizedDetected
    {
        add => _transport.UnauthorizedDetected += value;
        remove => _transport.UnauthorizedDetected -= value;
    }

    public string BaseUrl => _transport.BaseUrl;

    public WmsApiClient(HttpClient httpClient, IRedactedLogger? logger = null, string? baseUrl = null)
    {
        _transport = new WmsHttpTransport(httpClient, logger, baseUrl);
    }

    public void ConfigureBaseUrl(string baseUrl) => _transport.ConfigureBaseUrl(baseUrl);

    public void SetToken(string? token) => _transport.SetToken(token);

    // ─── IAuthApiClient ───

    public async Task<LoginData> LoginAsync(string mobile, string password, CancellationToken ct = default)
    {
        var req = new LoginRequest
        {
            Mobile = mobile.Trim(),
            Password = password,
            DeviceType = ClientConstants.DeviceType
        };
        var result = await _transport.SendJsonAsync<LoginData>(HttpMethod.Post, ApiRoutes.AuthLogin, null, req, WmsHttpTransport.WriteTimeout, ct, includeAuth: false).ConfigureAwait(false);
        if (result is null || string.IsNullOrWhiteSpace(result.Token))
        {
            throw new ApiBusinessException(500, "登录成功响应中缺少有效身份令牌");
        }
        return result;
    }

    public async Task LogoutAsync(CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Post, ApiRoutes.AuthLogout, null, null, WmsHttpTransport.LogoutTimeout, ct).ConfigureAwait(false);
    }

    public async Task<UserProfile> GetProfileAsync(CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<UserProfile>(HttpMethod.Get, ApiRoutes.AccountProfile, null, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new UserProfile();
    }

    public async Task ChangePasswordAsync(string oldPassword, string newPassword, CancellationToken ct = default)
    {
        var req = new ChangePasswordRequest
        {
            OldPassword = oldPassword,
            Password = newPassword
        };
        await _transport.SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.AccountPassword, null, req, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task<AccountPermissions> GetPermissionsAsync(CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<AccountPermissions>(HttpMethod.Get, ApiRoutes.AccountMenu, null, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new AccountPermissions();
    }

    public async Task<AppVersionCheckData> CheckAppVersionAsync(string platform, long versionCode, string versionName, string appId, CancellationToken ct = default)
    {
        var query = new Dictionary<string, string?>
        {
            ["platform"] = string.IsNullOrWhiteSpace(platform) ? ClientConstants.DeviceType : platform.Trim(),
            ["version_code"] = Math.Max(1, versionCode).ToString(),
            ["version_name"] = versionName,
            ["app_id"] = appId
        };
        return await _transport.SendJsonAsync<AppVersionCheckData>(
            HttpMethod.Get,
            ApiRoutes.AppVersionCheck,
            query,
            null,
            WmsHttpTransport.ReadTimeout,
            ct,
            includeAuth: false).ConfigureAwait(false)
            ?? new AppVersionCheckData();
    }

    // ─── IMasterDataApiClient ───

    public async Task<IReadOnlyList<CustomerItem>> GetCustomersAsync(CancellationToken ct = default)
    {
        var page = await _transport.SendJsonAsync<PaginateData<CustomerItem>>(HttpMethod.Get, ApiRoutes.CustomerList, null, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false);
        return page?.List ?? [];
    }

    public async Task<IReadOnlyList<SupplierItem>> GetSuppliersAsync(CancellationToken ct = default)
    {
        var page = await _transport.SendJsonAsync<PaginateData<SupplierItem>>(HttpMethod.Get, ApiRoutes.SupplierList, null, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false);
        return page?.List ?? [];
    }

    public async Task<PaginateData<CarrierItem>> GetCarriersAsync(int page = 1, int size = 100, string? name = null, CancellationToken ct = default)
    {
        var query = new Dictionary<string, string?>
        {
            ["page"] = Math.Max(1, page).ToString(),
            ["size"] = Math.Clamp(size, 5, 100).ToString(),
            ["name"] = string.IsNullOrWhiteSpace(name) ? null : name.Trim()
        };
        return await _transport.SendJsonAsync<PaginateData<CarrierItem>>(HttpMethod.Get, ApiRoutes.CarrierPage, query, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new PaginateData<CarrierItem>();
    }

    public async Task<IReadOnlyList<OperatingEntityOption>> GetOperatingEntityOptionsAsync(string status = "active", CancellationToken ct = default)
    {
        var query = new Dictionary<string, string?>
        {
            ["status"] = string.IsNullOrWhiteSpace(status) ? "active" : status.Trim()
        };
        return await _transport.SendJsonAsync<List<OperatingEntityOption>>(HttpMethod.Get, ApiRoutes.OperatingEntityOptions, query, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? [];
    }

    public async Task<PaginateData<MaterialItem>> GetMaterialsAsync(int page, int size, MaterialQueryFilters? filters = null, CancellationToken ct = default)
    {
        var query = new Dictionary<string, string?>
        {
            ["page"] = Math.Max(1, page).ToString(),
            ["size"] = Math.Clamp(size, 5, 100).ToString(),
            ["name"] = filters?.Name,
            ["model"] = filters?.Model,
            ["specification"] = filters?.Specification,
            ["material"] = filters?.Material,
            ["surface_treatment"] = filters?.SurfaceTreatment,
            ["strength_grade"] = filters?.StrengthGrade
        };
        return await _transport.SendJsonAsync<PaginateData<MaterialItem>>(HttpMethod.Get, ApiRoutes.MaterialPage, query, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new PaginateData<MaterialItem>();
    }

    public async Task<IReadOnlyList<MaterialPriceItem>> GetMaterialPricesAsync(string materialId, string? customerId, CancellationToken ct = default)
    {
        var query = new Dictionary<string, string?>
        {
            ["material_id"] = materialId.Trim(),
            ["customer_id"] = customerId
        };
        return await _transport.SendJsonAsync<List<MaterialPriceItem>>(HttpMethod.Get, ApiRoutes.MaterialPrices, query, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? [];
    }

    public async Task DeleteMaterialPriceAsync(string materialId, string customerId, decimal price, CancellationToken ct = default)
    {
        var query = new Dictionary<string, string?>
        {
            ["id"] = materialId.Trim(),
            ["customer_id"] = customerId.Trim(),
            ["price"] = price.ToString(CultureInfo.InvariantCulture)
        };
        await _transport.SendJsonAsync<object>(HttpMethod.Delete, ApiRoutes.MaterialPrices, query, null, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<MaterialLatestPriceItem>> GetLatestMaterialPricesAsync(string customerId, IReadOnlyList<string> materialIds, CancellationToken ct = default)
    {
        var cleanedIds = materialIds
            .Select(x => x?.Trim())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.Ordinal)
            .Take(100)
            .Cast<string>()
            .ToList();
        if (string.IsNullOrWhiteSpace(customerId) || cleanedIds.Count == 0)
        {
            return [];
        }

        var req = new MaterialLatestPricesRequest
        {
            CustomerId = customerId.Trim(),
            MaterialIds = cleanedIds
        };
        return await _transport.SendJsonAsync<List<MaterialLatestPriceItem>>(HttpMethod.Post, ApiRoutes.MaterialLatestPrices, null, req, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? [];
    }

    // ─── IOutboundApiClient ───

    public Task<PaginateData<OutboundOrderItem>> GetOutboundOrdersAsync(OutboundOrdersQuery query, CancellationToken ct = default)
        => GetOutboundOrdersCoreAsync(ApiRoutes.OutboundPage, query, ct);

    public Task<PaginateData<OutboundOrderItem>> GetOutboundOrdersWithMaterialsAsync(OutboundOrdersQuery query, CancellationToken ct = default)
        => GetOutboundOrdersCoreAsync(ApiRoutes.OutboundPage2, query, ct);

    private async Task<PaginateData<OutboundOrderItem>> GetOutboundOrdersCoreAsync(string route, OutboundOrdersQuery query, CancellationToken ct)
    {
        var qp = new Dictionary<string, string?>
        {
            ["page"] = Math.Max(1, query.Page).ToString(),
            ["size"] = Math.Clamp(query.Size, 5, 50).ToString(),
            ["code"] = query.Code,
            ["status"] = query.Status,
            ["type"] = query.Type,
            ["price_status"] = query.PriceStatus,
            ["finance_status"] = query.FinanceStatus,
            ["pending_finance"] = query.PendingFinance is > 0 ? query.PendingFinance.Value.ToString() : null,
            ["model"] = query.Model,
            ["customer_id"] = query.CustomerId,
            ["operating_entity_id"] = query.OperatingEntityId,
            ["start_time"] = string.IsNullOrWhiteSpace(query.StartTime) ? null : query.StartTime.Trim(),
            ["end_time"] = string.IsNullOrWhiteSpace(query.EndTime) ? null : query.EndTime.Trim()
        };
        return await _transport.SendJsonAsync<PaginateData<OutboundOrderItem>>(HttpMethod.Get, route, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new PaginateData<OutboundOrderItem>();
    }

    public async Task<OutboundOrderItem?> FindOutboundByCodeAsync(string code, CancellationToken ct = default)
    {
        var trimmed = code.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return null;
        }
        var page = await GetOutboundOrdersAsync(new OutboundOrdersQuery
        {
            Page = 1,
            Size = 50,
            Code = trimmed
        }, ct).ConfigureAwait(false);
        return page.List.FirstOrDefault(o => string.Equals(o.Code.Trim(), trimmed, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<IReadOnlyList<OutboundOrderMaterial>> GetOutboundMaterialsAsync(string orderCode, CancellationToken ct = default)
    {
        var query = new Dictionary<string, string?>
        {
            ["order_code"] = orderCode.Trim()
        };
        return await _transport.SendJsonAsync<List<OutboundOrderMaterial>>(HttpMethod.Get, ApiRoutes.OutboundMaterials, query, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? [];
    }

    public async Task<IReadOnlyList<OutboundCustomerMaterialItem>> GetCustomerMaterialsAsync(string customerId, string? keyword = null, int limit = 60, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(customerId))
        {
            return [];
        }
        var query = new Dictionary<string, string?>
        {
            ["customer_id"] = customerId.Trim(),
            ["keyword"] = keyword,
            ["limit"] = Math.Clamp(limit, 1, 200).ToString()
        };
        return await _transport.SendJsonAsync<List<OutboundCustomerMaterialItem>>(HttpMethod.Get, ApiRoutes.OutboundCustomerMaterials, query, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? [];
    }

    public async Task<IReadOnlyList<OutboundRecentCustomerItem>> GetRecentCustomersAsync(int days = 5, int limit = 5, CancellationToken ct = default)
    {
        var query = new Dictionary<string, string?>
        {
            ["days"] = Math.Clamp(days, 1, 90).ToString(),
            ["limit"] = Math.Clamp(limit, 1, 20).ToString()
        };
        return await _transport.SendJsonAsync<List<OutboundRecentCustomerItem>>(HttpMethod.Get, ApiRoutes.OutboundRecentCustomers, query, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? [];
    }

    public async Task<OutboundDispatchData> DispatchOutboundAsync(OutboundDispatchRequest request, CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<OutboundDispatchData>(HttpMethod.Post, ApiRoutes.OutboundDispatch, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false)
               ?? new OutboundDispatchData();
    }

    public async Task UpdateDispatchOutboundAsync(OutboundDispatchUpdateRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.OutboundDispatch, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task ReceiptOutboundAsync(OutboundOrderReceiptRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.OutboundReceipt, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task FastDepartureOutboundAsync(FastOutboundRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Post, ApiRoutes.OutboundFastDeparture, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task FinanceApproveOutboundAsync(OutboundFinanceApproveRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Post, ApiRoutes.OutboundFinanceApprove, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task FinanceRejectOutboundAsync(OutboundFinanceRejectRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Post, ApiRoutes.OutboundFinanceReject, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task ReviseOutboundAsync(OutboundOrderReviseRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.OutboundRevise, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task CorrectOutboundAsync(OutboundOrderCorrectRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.OutboundCorrect, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task LockOutboundAsync(DocumentLockRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.OutboundLock, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task<OutboundRemovePreview> GetOutboundRemovePreviewAsync(string id, CancellationToken ct = default)
    {
        var query = new Dictionary<string, string?>
        {
            ["id"] = id.Trim()
        };
        return await _transport.SendJsonAsync<OutboundRemovePreview>(HttpMethod.Get, ApiRoutes.OutboundRemovePreview, query, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new OutboundRemovePreview();
    }

    public async Task RemoveOutboundAsync(string id, string previewToken, CancellationToken ct = default)
    {
        var query = new Dictionary<string, string?>
        {
            ["id"] = (id ?? string.Empty).Trim(),
            ["preview_token"] = (previewToken ?? string.Empty).Trim()
        };
        await _transport.SendJsonAsync<object>(HttpMethod.Delete, ApiRoutes.OutboundRemove, query, null, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<OutboundOrderRecord>> GetOutboundSummaryAsync(OutboundSummaryQuery query, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?>
        {
            ["customer_id"] = query.CustomerId.Trim(),
            ["operating_entity_id"] = string.IsNullOrWhiteSpace(query.OperatingEntityId) ? null : query.OperatingEntityId.Trim(),
            ["start_date"] = query.StartDate.Trim(),
            ["end_date"] = query.EndDate.Trim()
        };
        return await _transport.SendJsonAsync<List<OutboundOrderRecord>>(HttpMethod.Get, ApiRoutes.OutboundSummary, qp, null, WmsHttpTransport.ReportTimeout, ct).ConfigureAwait(false)
               ?? [];
    }

    // ─── IInboundApiClient ───

    public async Task<PaginateData<InboundReceiptItem>> GetInboundReceiptsAsync(InboundReceiptsQuery query, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?>
        {
            ["page"] = Math.Max(1, query.Page).ToString(),
            ["size"] = Math.Clamp(query.Size, 5, 100).ToString(),
            ["code"] = string.IsNullOrWhiteSpace(query.Code) ? null : query.Code.Trim(),
            ["status"] = string.IsNullOrWhiteSpace(query.Status) ? null : query.Status.Trim(),
            ["finance_status"] = string.IsNullOrWhiteSpace(query.FinanceStatus) ? null : query.FinanceStatus.Trim(),
            ["pending_finance"] = query.PendingFinance is > 0 ? query.PendingFinance.Value.ToString() : null,
            ["price_status"] = string.IsNullOrWhiteSpace(query.PriceStatus) ? null : query.PriceStatus.Trim(),
            ["type"] = string.IsNullOrWhiteSpace(query.Type) ? null : query.Type.Trim(),
            ["model"] = string.IsNullOrWhiteSpace(query.Model) ? null : query.Model.Trim(),
            ["supplier_id"] = string.IsNullOrWhiteSpace(query.SupplierId) ? null : query.SupplierId.Trim(),
            ["customer_id"] = string.IsNullOrWhiteSpace(query.CustomerId) ? null : query.CustomerId.Trim(),
            ["operating_entity_id"] = string.IsNullOrWhiteSpace(query.OperatingEntityId) ? null : query.OperatingEntityId.Trim(),
            ["start_time"] = string.IsNullOrWhiteSpace(query.StartTime) ? null : query.StartTime.Trim(),
            ["end_time"] = string.IsNullOrWhiteSpace(query.EndTime) ? null : query.EndTime.Trim()
        };
        return await _transport.SendJsonAsync<PaginateData<InboundReceiptItem>>(HttpMethod.Get, ApiRoutes.InboundReceipt, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new PaginateData<InboundReceiptItem>();
    }

    public async Task<InboundReceiptCreateData> AddInboundReceiptAsync(InboundReceiptAddRequest request, CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<InboundReceiptCreateData>(HttpMethod.Post, ApiRoutes.InboundReceipt, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false)
               ?? new InboundReceiptCreateData();
    }

    public async Task UpdateInboundReceiptAsync(InboundReceiptUpdateRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Put, ApiRoutes.InboundReceipt, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task<InboundReceiptCreateData> FastAddInboundReceiptAsync(InboundFastRequest request, CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<InboundReceiptCreateData>(HttpMethod.Post, ApiRoutes.InboundReceiptFast, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false)
               ?? new InboundReceiptCreateData();
    }

    public async Task FinanceApproveInboundAsync(InboundFinanceApproveRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Post, ApiRoutes.InboundReceiptFinanceApprove, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task FinanceRejectInboundAsync(InboundFinanceRejectRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Post, ApiRoutes.InboundReceiptFinanceReject, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task<InboundRemovePreview> GetInboundRemovePreviewAsync(string id, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?> { ["id"] = id.Trim() };
        return await _transport.SendJsonAsync<InboundRemovePreview>(HttpMethod.Get, ApiRoutes.InboundReceiptRemovePreview, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new InboundRemovePreview();
    }

    public async Task RemoveInboundReceiptAsync(string id, string previewToken, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?>
        {
            ["id"] = id.Trim(),
            ["preview_token"] = string.IsNullOrWhiteSpace(previewToken) ? null : previewToken.Trim()
        };
        await _transport.SendJsonAsync<object>(HttpMethod.Delete, ApiRoutes.InboundReceipt, qp, null, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<InboundReceivedRecord>> GetInboundReceivedRecordsAsync(string inboundReceiptId, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?> { ["inbound_receipt_id"] = inboundReceiptId.Trim() };
        return await _transport.SendJsonAsync<List<InboundReceivedRecord>>(HttpMethod.Get, ApiRoutes.InboundReceiptReceiveRecords, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? [];
    }

    public async Task ReviseInboundReceiptAsync(InboundReceiptReviseRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.InboundReceiptRevise, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task CorrectInboundReceiptAsync(InboundReceiptCorrectRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.InboundReceiptCorrect, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task LockInboundReceiptsAsync(DocumentLockRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.InboundReceiptLock, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<InboundPartnerMaterialItem>> GetInboundPartnerMaterialsAsync(
        string? type, string? supplierId, string? customerId, string? keyword = null, int limit = 60, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?>
        {
            ["type"] = string.IsNullOrWhiteSpace(type) ? null : type.Trim(),
            ["supplier_id"] = string.IsNullOrWhiteSpace(supplierId) ? null : supplierId.Trim(),
            ["customer_id"] = string.IsNullOrWhiteSpace(customerId) ? null : customerId.Trim(),
            ["keyword"] = string.IsNullOrWhiteSpace(keyword) ? null : keyword.Trim(),
            ["limit"] = Math.Clamp(limit, 1, 200).ToString()
        };
        return await _transport.SendJsonAsync<List<InboundPartnerMaterialItem>>(HttpMethod.Get, ApiRoutes.InboundReceiptPartnerMaterials, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? [];
    }

    public async Task<IReadOnlyList<InboundRecentSupplierItem>> GetInboundRecentSuppliersAsync(int days = 5, int limit = 6, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?>
        {
            ["days"] = Math.Clamp(days, 1, 90).ToString(),
            ["limit"] = Math.Clamp(limit, 1, 20).ToString()
        };
        return await _transport.SendJsonAsync<List<InboundRecentSupplierItem>>(HttpMethod.Get, ApiRoutes.InboundReceiptRecentSuppliers, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? [];
    }

    public async Task<IReadOnlyList<InboundLatestPriceItem>> GetInboundLatestPricesAsync(InboundLatestPricesRequest request, CancellationToken ct = default)
    {
        var cleanedIds = (request.MaterialIds ?? [])
            .Select(x => x?.Trim())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.Ordinal)
            .Cast<string>()
            .ToList();
        if (cleanedIds.Count == 0)
        {
            return [];
        }
        var payload = new InboundLatestPricesRequest
        {
            Type = request.Type,
            SupplierId = string.IsNullOrWhiteSpace(request.SupplierId) ? null : request.SupplierId.Trim(),
            CustomerId = string.IsNullOrWhiteSpace(request.CustomerId) ? null : request.CustomerId.Trim(),
            MaterialIds = cleanedIds
        };
        return await _transport.SendJsonAsync<List<InboundLatestPriceItem>>(HttpMethod.Post, ApiRoutes.InboundReceiptLatestPrices, null, payload, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? [];
    }

    public async Task<IReadOnlyList<InboundPriceHistoryItem>> GetInboundPriceHistoryAsync(
        string type,
        string materialId,
        string? supplierId,
        string? customerId,
        CancellationToken ct = default)
    {
        var trimmedMaterial = materialId?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(type) || string.IsNullOrWhiteSpace(trimmedMaterial))
        {
            return [];
        }
        var qp = new Dictionary<string, string?>
        {
            ["type"] = type.Trim(),
            ["material_id"] = trimmedMaterial,
            ["supplier_id"] = string.IsNullOrWhiteSpace(supplierId) ? null : supplierId.Trim(),
            ["customer_id"] = string.IsNullOrWhiteSpace(customerId) ? null : customerId.Trim()
        };
        return await _transport.SendJsonAsync<List<InboundPriceHistoryItem>>(HttpMethod.Get, ApiRoutes.InboundReceiptPriceHistory, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? [];
    }

    public async Task<IReadOnlyList<InboundSummaryRecord>> GetInboundSummaryAsync(InboundSummaryQuery query, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?>
        {
            ["side"] = string.IsNullOrWhiteSpace(query.Side) ? "supplier" : query.Side.Trim(),
            ["supplier_id"] = string.IsNullOrWhiteSpace(query.SupplierId) ? null : query.SupplierId.Trim(),
            ["customer_id"] = string.IsNullOrWhiteSpace(query.CustomerId) ? null : query.CustomerId.Trim(),
            ["operating_entity_id"] = string.IsNullOrWhiteSpace(query.OperatingEntityId) ? null : query.OperatingEntityId.Trim(),
            ["type"] = string.IsNullOrWhiteSpace(query.Type) ? null : query.Type.Trim(),
            ["start_date"] = query.StartDate.Trim(),
            ["end_date"] = query.EndDate.Trim()
        };
        return await _transport.SendJsonAsync<List<InboundSummaryRecord>>(HttpMethod.Get, ApiRoutes.InboundReceiptSummary, qp, null, WmsHttpTransport.ReportTimeout, ct).ConfigureAwait(false)
               ?? [];
    }

    // ─── IPartnerApiClient ───

    public async Task<PaginateData<CustomerItem>> GetCustomerPageAsync(CustomerPageQuery query, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?>
        {
            ["page"] = Math.Max(1, query.Page).ToString(),
            ["size"] = Math.Clamp(query.Size, 5, 100).ToString(),
            ["name"] = TrimOrNull(query.Name),
            ["code"] = TrimOrNull(query.Code),
            ["manager"] = TrimOrNull(query.Manager),
            ["contact"] = TrimOrNull(query.Contact),
            ["email"] = TrimOrNull(query.Email),
            ["default_tax_mode"] = TrimOrNull(query.DefaultTaxMode),
            ["operating_entity_id"] = TrimOrNull(query.OperatingEntityId)
        };
        return await _transport.SendJsonAsync<PaginateData<CustomerItem>>(HttpMethod.Get, ApiRoutes.CustomerPage, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new PaginateData<CustomerItem>();
    }

    public async Task AddCustomerAsync(CustomerSaveRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Post, ApiRoutes.CustomerPage, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task UpdateCustomerAsync(CustomerSaveRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Put, ApiRoutes.CustomerPage, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task UpdateCustomerStatusAsync(string id, string status, CancellationToken ct = default)
    {
        var req = new CustomerStatusRequest { Id = id.Trim(), Status = status.Trim() };
        await _transport.SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.CustomerStatus, null, req, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task SetCustomerReconciledDateAsync(string id, string? reconciledUntilDate, CancellationToken ct = default)
    {
        var req = new PartnerReconciledDateRequest
        {
            Id = id.Trim(),
            ReconciledUntilDate = string.IsNullOrWhiteSpace(reconciledUntilDate) ? string.Empty : reconciledUntilDate.Trim()
        };
        await _transport.SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.CustomerReconciledDate, null, req, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task SetCustomerDefaultTaxModeAsync(string id, string defaultTaxMode, CancellationToken ct = default)
    {
        var req = new PartnerDefaultTaxModeRequest
        {
            Id = id.Trim(),
            DefaultTaxMode = TaxModes.NormalizePartnerDefault(defaultTaxMode)
        };
        await _transport.SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.CustomerDefaultTaxMode, null, req, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task RecountCustomerReceivablesAsync(CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Post, ApiRoutes.CustomerRecount, null, null, WmsHttpTransport.RecountTimeout, ct).ConfigureAwait(false);
    }

    public async Task<PaginateData<CustomerTransactionItem>> GetCustomerTransactionsAsync(string customerId, int page = 1, int size = 20, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?>
        {
            ["customer_id"] = customerId.Trim(),
            ["page"] = Math.Max(1, page).ToString(),
            ["size"] = Math.Clamp(size, 5, 100).ToString()
        };
        return await _transport.SendJsonAsync<PaginateData<CustomerTransactionItem>>(HttpMethod.Get, ApiRoutes.CustomerTransaction, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new PaginateData<CustomerTransactionItem>();
    }

    public async Task AddCustomerTransactionAsync(CustomerTransactionAddRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Post, ApiRoutes.CustomerTransaction, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task<PaginateData<SupplierItem>> GetSupplierPageAsync(SupplierPageQuery query, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?>
        {
            ["page"] = Math.Max(1, query.Page).ToString(),
            ["size"] = Math.Clamp(query.Size, 5, 100).ToString(),
            ["name"] = TrimOrNull(query.Name),
            ["code"] = TrimOrNull(query.Code),
            ["manager"] = TrimOrNull(query.Manager),
            ["contact"] = TrimOrNull(query.Contact),
            ["email"] = TrimOrNull(query.Email),
            ["level"] = query.Level is >= 1 and <= 10 ? query.Level.Value.ToString() : null,
            ["default_tax_mode"] = TrimOrNull(query.DefaultTaxMode),
            ["operating_entity_id"] = TrimOrNull(query.OperatingEntityId)
        };
        return await _transport.SendJsonAsync<PaginateData<SupplierItem>>(HttpMethod.Get, ApiRoutes.SupplierPage, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new PaginateData<SupplierItem>();
    }

    public async Task AddSupplierAsync(SupplierSaveRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Post, ApiRoutes.SupplierPage, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task UpdateSupplierAsync(SupplierSaveRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Put, ApiRoutes.SupplierPage, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task UpdateSupplierStatusAsync(string id, string status, CancellationToken ct = default)
    {
        var req = new SupplierStatusRequest { Id = id.Trim(), Status = status.Trim() };
        await _transport.SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.SupplierStatus, null, req, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task SetSupplierReconciledDateAsync(string id, string? reconciledUntilDate, CancellationToken ct = default)
    {
        var req = new PartnerReconciledDateRequest
        {
            Id = id.Trim(),
            ReconciledUntilDate = string.IsNullOrWhiteSpace(reconciledUntilDate) ? string.Empty : reconciledUntilDate.Trim()
        };
        await _transport.SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.SupplierReconciledDate, null, req, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task SetSupplierDefaultTaxModeAsync(string id, string defaultTaxMode, CancellationToken ct = default)
    {
        var req = new PartnerDefaultTaxModeRequest
        {
            Id = id.Trim(),
            DefaultTaxMode = TaxModes.NormalizePartnerDefault(defaultTaxMode)
        };
        await _transport.SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.SupplierDefaultTaxMode, null, req, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task<PartnerTransactionPageData> GetSupplierTransactionsAsync(string supplierId, int page = 1, int size = 20, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?>
        {
            ["supplier_id"] = supplierId.Trim(),
            ["page"] = Math.Max(1, page).ToString(),
            ["size"] = Math.Clamp(size, 5, 100).ToString()
        };
        return await _transport.SendJsonAsync<PartnerTransactionPageData>(HttpMethod.Get, ApiRoutes.SupplierTransaction, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new PartnerTransactionPageData();
    }

    public async Task AddSupplierTransactionAsync(SupplierTransactionAddRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Post, ApiRoutes.SupplierTransaction, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task<PaginateData<CarrierItem>> GetCarrierPageAsync(CarrierPageQuery query, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?>
        {
            ["page"] = Math.Max(1, query.Page).ToString(),
            ["size"] = Math.Clamp(query.Size, 5, 100).ToString(),
            ["name"] = TrimOrNull(query.Name),
            ["code"] = TrimOrNull(query.Code),
            ["manager"] = TrimOrNull(query.Manager),
            ["contact"] = TrimOrNull(query.Contact),
            ["email"] = TrimOrNull(query.Email),
            ["default_tax_mode"] = TrimOrNull(query.DefaultTaxMode),
            ["operating_entity_id"] = TrimOrNull(query.OperatingEntityId)
        };
        return await _transport.SendJsonAsync<PaginateData<CarrierItem>>(HttpMethod.Get, ApiRoutes.CarrierPage, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new PaginateData<CarrierItem>();
    }

    public async Task AddCarrierAsync(CarrierSaveRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Post, ApiRoutes.CarrierPage, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task UpdateCarrierAsync(CarrierSaveRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Put, ApiRoutes.CarrierPage, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task UpdateCarrierStatusAsync(string id, string status, CancellationToken ct = default)
    {
        var req = new CarrierStatusRequest { Id = id.Trim(), Status = status.Trim() };
        await _transport.SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.CarrierStatus, null, req, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task<PartnerTransactionPageData> GetCarrierTransactionsAsync(string carrierId, int page = 1, int size = 20, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?>
        {
            ["carrier_id"] = carrierId.Trim(),
            ["page"] = Math.Max(1, page).ToString(),
            ["size"] = Math.Clamp(size, 5, 100).ToString()
        };
        return await _transport.SendJsonAsync<PartnerTransactionPageData>(HttpMethod.Get, ApiRoutes.CarrierTransaction, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new PartnerTransactionPageData();
    }

    public async Task AddCarrierTransactionAsync(CarrierTransactionAddRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Post, ApiRoutes.CarrierTransaction, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    // ─── IFinanceApiClient ───

    public async Task<CustomerAcceptancePageData> GetCustomerAcceptancesAsync(CustomerDocumentPageQuery query, CancellationToken ct = default)
    {
        var qp = BuildCustomerDocumentQuery(query);
        return await _transport.SendJsonAsync<CustomerAcceptancePageData>(HttpMethod.Get, ApiRoutes.CustomerAcceptance, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new CustomerAcceptancePageData();
    }

    public async Task<CustomerAcceptanceItem> GetCustomerAcceptanceDetailAsync(string id, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?> { ["id"] = id.Trim() };
        return await _transport.SendJsonAsync<CustomerAcceptanceItem>(HttpMethod.Get, ApiRoutes.CustomerAcceptanceDetail, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new CustomerAcceptanceItem();
    }

    public async Task<CustomerAcceptanceItem> AddCustomerAcceptanceAsync(CustomerAcceptanceSaveRequest request, CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<CustomerAcceptanceItem>(HttpMethod.Post, ApiRoutes.CustomerAcceptance, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false)
               ?? new CustomerAcceptanceItem();
    }

    public async Task<CustomerAcceptanceItem> UpdateCustomerAcceptanceAsync(CustomerAcceptanceSaveRequest request, CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<CustomerAcceptanceItem>(HttpMethod.Put, ApiRoutes.CustomerAcceptance, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false)
               ?? new CustomerAcceptanceItem();
    }

    public async Task<CustomerAcceptanceItem> RedeemCustomerAcceptanceAsync(CustomerAcceptanceRedeemRequest request, CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<CustomerAcceptanceItem>(HttpMethod.Post, ApiRoutes.CustomerAcceptanceRedeem, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false)
               ?? new CustomerAcceptanceItem();
    }

    public async Task<CustomerAcceptanceItem> ReverseCustomerAcceptanceAsync(CustomerDocumentVoidRequest request, CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<CustomerAcceptanceItem>(HttpMethod.Post, ApiRoutes.CustomerAcceptanceReverse, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false)
               ?? new CustomerAcceptanceItem();
    }

    public async Task<CustomerAcceptanceItem> VoidCustomerAcceptanceAsync(CustomerDocumentVoidRequest request, CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<CustomerAcceptanceItem>(HttpMethod.Post, ApiRoutes.CustomerAcceptanceVoid, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false)
               ?? new CustomerAcceptanceItem();
    }

    public async Task<PaginateData<CustomerAcceptancePaymentItem>> GetCustomerAcceptancePaymentsAsync(string customerId, decimal amount, int page = 1, int size = 20, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?>
        {
            ["customer_id"] = customerId.Trim(),
            ["amount"] = amount.ToString("0.00", CultureInfo.InvariantCulture),
            ["page"] = Math.Max(1, page).ToString(),
            ["size"] = Math.Clamp(size, 1, 100).ToString()
        };
        return await _transport.SendJsonAsync<PaginateData<CustomerAcceptancePaymentItem>>(HttpMethod.Get, ApiRoutes.CustomerAcceptancePayments, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new PaginateData<CustomerAcceptancePaymentItem>();
    }

    public async Task<CustomerInvoicePageData> GetCustomerInvoicesAsync(CustomerDocumentPageQuery query, CancellationToken ct = default)
    {
        var qp = BuildCustomerDocumentQuery(query);
        return await _transport.SendJsonAsync<CustomerInvoicePageData>(HttpMethod.Get, ApiRoutes.CustomerInvoice, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new CustomerInvoicePageData();
    }

    public async Task<CustomerInvoiceItem> GetCustomerInvoiceDetailAsync(string id, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?> { ["id"] = id.Trim() };
        return await _transport.SendJsonAsync<CustomerInvoiceItem>(HttpMethod.Get, ApiRoutes.CustomerInvoiceDetail, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new CustomerInvoiceItem();
    }

    public async Task<CustomerInvoiceItem> AddCustomerInvoiceAsync(CustomerInvoiceSaveRequest request, CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<CustomerInvoiceItem>(HttpMethod.Post, ApiRoutes.CustomerInvoice, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false)
               ?? new CustomerInvoiceItem();
    }

    public async Task<CustomerInvoiceItem> UpdateCustomerInvoiceAsync(CustomerInvoiceSaveRequest request, CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<CustomerInvoiceItem>(HttpMethod.Put, ApiRoutes.CustomerInvoice, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false)
               ?? new CustomerInvoiceItem();
    }

    public async Task<CustomerInvoiceItem> VoidCustomerInvoiceAsync(CustomerDocumentVoidRequest request, CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<CustomerInvoiceItem>(HttpMethod.Post, ApiRoutes.CustomerInvoiceVoid, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false)
               ?? new CustomerInvoiceItem();
    }

    public async Task<SupplierInvoicePageData> GetSupplierInvoicesAsync(SupplierInvoicePageQuery query, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?>
        {
            ["page"] = Math.Max(1, query.Page).ToString(),
            ["size"] = Math.Clamp(query.Size, 1, 100).ToString(),
            ["supplier_id"] = TrimOrNull(query.SupplierId),
            ["operating_entity_id"] = TrimOrNull(query.OperatingEntityId),
            ["keyword"] = TrimOrNull(query.Keyword),
            ["status"] = TrimOrNull(query.Status),
            ["date_start"] = TrimOrNull(query.DateStart),
            ["date_end"] = TrimOrNull(query.DateEnd),
            ["tax_rate"] = TrimOrNull(query.TaxRate)
        };
        return await _transport.SendJsonAsync<SupplierInvoicePageData>(HttpMethod.Get, ApiRoutes.SupplierInvoice, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new SupplierInvoicePageData();
    }

    public async Task<SupplierInvoiceItem> GetSupplierInvoiceDetailAsync(string id, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?> { ["id"] = id.Trim() };
        return await _transport.SendJsonAsync<SupplierInvoiceItem>(HttpMethod.Get, ApiRoutes.SupplierInvoiceDetail, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new SupplierInvoiceItem();
    }

    public async Task<SupplierInvoiceItem> AddSupplierInvoiceAsync(SupplierInvoiceSaveRequest request, CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<SupplierInvoiceItem>(HttpMethod.Post, ApiRoutes.SupplierInvoice, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false)
               ?? new SupplierInvoiceItem();
    }

    public async Task<SupplierInvoiceItem> UpdateSupplierInvoiceAsync(SupplierInvoiceSaveRequest request, CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<SupplierInvoiceItem>(HttpMethod.Put, ApiRoutes.SupplierInvoice, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false)
               ?? new SupplierInvoiceItem();
    }

    public async Task<SupplierInvoiceItem> VoidSupplierInvoiceAsync(CustomerDocumentVoidRequest request, CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<SupplierInvoiceItem>(HttpMethod.Post, ApiRoutes.SupplierInvoiceVoid, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false)
               ?? new SupplierInvoiceItem();
    }

    public async Task<IReadOnlyList<InvoiceOpeningItem>> GetInvoiceOpeningsAsync(string partnerType, string? partnerId = null, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?>
        {
            ["partner_type"] = partnerType.Trim(),
            ["partner_id"] = TrimOrNull(partnerId)
        };
        return await _transport.SendJsonAsync<List<InvoiceOpeningItem>>(HttpMethod.Get, ApiRoutes.FinanceInvoiceOpening, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? [];
    }

    public async Task<InvoiceOpeningItem> SaveInvoiceOpeningAsync(InvoiceOpeningSaveRequest request, CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<InvoiceOpeningItem>(HttpMethod.Put, ApiRoutes.FinanceInvoiceOpening, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false)
               ?? new InvoiceOpeningItem();
    }

    public async Task<InvoiceReconciliationData> GetInvoiceReconciliationAsync(InvoiceReconciliationQuery query, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?>
        {
            ["side"] = string.IsNullOrWhiteSpace(query.Side) ? "customer" : query.Side.Trim(),
            ["partner_id"] = TrimOrNull(query.PartnerId),
            ["operating_entity_id"] = TrimOrNull(query.OperatingEntityId),
            ["keyword"] = TrimOrNull(query.Keyword),
            ["date_start"] = TrimOrNull(query.DateStart),
            ["date_end"] = TrimOrNull(query.DateEnd),
            ["only_nonzero"] = query.OnlyNonzero ? "true" : null
        };
        return await _transport.SendJsonAsync<InvoiceReconciliationData>(HttpMethod.Get, ApiRoutes.FinanceInvoiceReconciliation, qp, null, WmsHttpTransport.ReportTimeout, ct).ConfigureAwait(false)
               ?? new InvoiceReconciliationData();
    }

    private static Dictionary<string, string?> BuildCustomerDocumentQuery(CustomerDocumentPageQuery query)
    {
        return new Dictionary<string, string?>
        {
            ["page"] = Math.Max(1, query.Page).ToString(),
            ["size"] = Math.Clamp(query.Size, 1, 100).ToString(),
            ["customer_id"] = TrimOrNull(query.CustomerId),
            ["operating_entity_id"] = TrimOrNull(query.OperatingEntityId),
            ["keyword"] = TrimOrNull(query.Keyword),
            ["status"] = TrimOrNull(query.Status),
            ["date_start"] = TrimOrNull(query.DateStart),
            ["date_end"] = TrimOrNull(query.DateEnd),
            ["due_start"] = TrimOrNull(query.DueStart),
            ["due_end"] = TrimOrNull(query.DueEnd),
            ["redemption_start"] = TrimOrNull(query.RedemptionStart),
            ["redemption_end"] = TrimOrNull(query.RedemptionEnd),
            ["tax_rate"] = TrimOrNull(query.TaxRate),
            ["due_state"] = TrimOrNull(query.DueState)
        };
    }

    private static string? TrimOrNull(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // ─── IMaterialApiClient ───

    public async Task<MaterialItem> GetMaterialInfoAsync(string id, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?> { ["id"] = id.Trim() };
        return await _transport.SendJsonAsync<MaterialItem>(HttpMethod.Get, ApiRoutes.MaterialInfo, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new MaterialItem();
    }

    public async Task AddMaterialAsync(MaterialSaveRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Post, ApiRoutes.MaterialPage, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task UpdateMaterialAsync(MaterialSaveRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Put, ApiRoutes.MaterialPage, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task RemoveMaterialAsync(string id, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?> { ["id"] = id.Trim() };
        await _transport.SendJsonAsync<object>(HttpMethod.Delete, ApiRoutes.MaterialPage, qp, null, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task<PaginateData<NewCustomerMaterialItem>> GetNewCustomerMaterialsAsync(NewCustomerMaterialQuery query, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?>
        {
            ["page"] = Math.Max(1, query.Page).ToString(),
            ["size"] = Math.Clamp(query.Size, 5, 100).ToString(),
            ["customer_id"] = query.CustomerId.Trim(),
            ["start_time"] = query.StartTime.Trim(),
            ["end_time"] = query.EndTime.Trim(),
            ["quote_status"] = TrimOrNull(query.QuoteStatus),
            ["material_name"] = TrimOrNull(query.MaterialName),
            ["material_model"] = TrimOrNull(query.MaterialModel)
        };
        return await _transport.SendJsonAsync<PaginateData<NewCustomerMaterialItem>>(HttpMethod.Get, ApiRoutes.MaterialNewDelivery, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new PaginateData<NewCustomerMaterialItem>();
    }

    public Task<BinaryDownloadResult> ExportNewDeliveryQuotesAsync(NewCustomerMaterialExportRequest request, CancellationToken ct = default)
    {
        return _transport.SendJsonForDownloadAsync(
            HttpMethod.Post,
            ApiRoutes.MaterialNewDeliveryQuoteExport,
            null,
            request,
            WmsHttpTransport.ReportTimeout,
            ct: ct);
    }

    public async Task<MaterialDeliveryRebuildTask> TriggerMaterialDeliveryRebuildAsync(CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<MaterialDeliveryRebuildTask>(
            HttpMethod.Post,
            ApiRoutes.MaterialNewDeliveryRebuild,
            null,
            new { },
            WmsHttpTransport.WriteTimeout,
            ct).ConfigureAwait(false)
            ?? new MaterialDeliveryRebuildTask();
    }

    public async Task<MaterialDeliveryRebuildTask?> GetLatestMaterialDeliveryRebuildTaskAsync(CancellationToken ct = default)
    {
        var task = await _transport.SendJsonAsync<MaterialDeliveryRebuildTask>(
            HttpMethod.Get,
            ApiRoutes.MaterialNewDeliveryRebuildLatest,
            null,
            null,
            WmsHttpTransport.ReadTimeout,
            ct).ConfigureAwait(false);
        return task is null || string.IsNullOrWhiteSpace(task.Id) ? null : task;
    }

    public async Task<PaginateData<MaterialDeliveryRebuildTask>> GetMaterialDeliveryRebuildTasksAsync(int page = 1, int size = 20, string? status = null, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?>
        {
            ["page"] = Math.Max(1, page).ToString(),
            ["size"] = Math.Clamp(size, 5, 100).ToString(),
            ["status"] = TrimOrNull(status)
        };
        return await _transport.SendJsonAsync<PaginateData<MaterialDeliveryRebuildTask>>(HttpMethod.Get, ApiRoutes.MaterialNewDeliveryRebuildTasks, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new PaginateData<MaterialDeliveryRebuildTask>();
    }

    public async Task<PaginateData<MaterialQuoteItem>> GetMaterialQuotesAsync(MaterialQuotePageQuery query, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?>
        {
            ["page"] = Math.Max(1, query.Page).ToString(),
            ["size"] = Math.Clamp(query.Size, 5, 100).ToString(),
            ["customer_id"] = TrimOrNull(query.CustomerId),
            ["material_id"] = TrimOrNull(query.MaterialId),
            ["delivery_id"] = TrimOrNull(query.DeliveryId),
            ["status"] = TrimOrNull(query.Status),
            ["quote_mode"] = TrimOrNull(query.QuoteMode),
            ["material_name"] = TrimOrNull(query.MaterialName),
            ["material_model"] = TrimOrNull(query.MaterialModel)
        };
        return await _transport.SendJsonAsync<PaginateData<MaterialQuoteItem>>(HttpMethod.Get, ApiRoutes.MaterialQuote, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new PaginateData<MaterialQuoteItem>();
    }

    public async Task<MaterialQuoteItem> GetMaterialQuoteInfoAsync(string id, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?> { ["id"] = id.Trim() };
        return await _transport.SendJsonAsync<MaterialQuoteItem>(HttpMethod.Get, ApiRoutes.MaterialQuoteInfo, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new MaterialQuoteItem();
    }

    public async Task<MaterialQuoteItem> AddMaterialQuoteAsync(MaterialQuoteSaveRequest request, CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<MaterialQuoteItem>(HttpMethod.Post, ApiRoutes.MaterialQuote, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false)
               ?? new MaterialQuoteItem();
    }

    public async Task<MaterialQuoteItem> UpdateMaterialQuoteAsync(MaterialQuoteSaveRequest request, CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<MaterialQuoteItem>(HttpMethod.Put, ApiRoutes.MaterialQuote, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false)
               ?? new MaterialQuoteItem();
    }

    public async Task<MaterialQuoteItem> SubmitMaterialQuoteAsync(string id, CancellationToken ct = default)
    {
        var req = new MaterialQuoteIdRequest { Id = id.Trim() };
        return await _transport.SendJsonAsync<MaterialQuoteItem>(HttpMethod.Post, ApiRoutes.MaterialQuoteSubmit, null, req, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false)
               ?? new MaterialQuoteItem();
    }

    public Task<BinaryDownloadResult> ExportMaterialQuoteAsync(string id, CancellationToken ct = default)
    {
        var req = new MaterialQuoteIdRequest { Id = id.Trim() };
        return _transport.SendJsonForDownloadAsync(
            HttpMethod.Post,
            ApiRoutes.MaterialQuoteExport,
            null,
            req,
            WmsHttpTransport.ReportTimeout,
            ct: ct);
    }

    public async Task<MaterialQuoteItem> PriceMaterialQuoteAsync(MaterialQuotePriceRequest request, CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<MaterialQuoteItem>(HttpMethod.Post, ApiRoutes.MaterialQuotePrice, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false)
               ?? new MaterialQuoteItem();
    }

    public async Task VoidMaterialQuoteAsync(string id, CancellationToken ct = default)
    {
        var req = new MaterialQuoteIdRequest { Id = id.Trim() };
        await _transport.SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.MaterialQuoteVoid, null, req, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    // ─── IPlanApiClient ───

    public async Task<PaginateData<PlanItem>> GetPlansAsync(PlanPageQuery query, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?>
        {
            ["page"] = Math.Max(1, query.Page).ToString(),
            ["size"] = Math.Clamp(query.Size, 5, 50).ToString(),
            ["status"] = TrimOrNull(query.Status)
        };
        return await _transport.SendJsonAsync<PaginateData<PlanItem>>(HttpMethod.Get, ApiRoutes.Plan, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new PaginateData<PlanItem>();
    }

    public async Task AddPlanAsync(PlanAddRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Post, ApiRoutes.Plan, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task UpdatePlanAsync(PlanUpdateRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Put, ApiRoutes.Plan, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task UpdatePlanStatusAsync(string id, string status, CancellationToken ct = default)
    {
        var req = new PlanStatusRequest { Id = id.Trim(), Status = status.Trim() };
        await _transport.SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.PlanStatus, null, req, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task RemovePlanAsync(string id, CancellationToken ct = default)
    {
        // 后端 DELETE /plan 参数绑定 json:"id"，必须通过 JSON Request Body 传递
        var req = new PlanIdRequest { Id = id.Trim() };
        await _transport.SendJsonAsync<object>(HttpMethod.Delete, ApiRoutes.Plan, null, req, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    // ─── IAclApiClient ───

    public async Task<PaginateData<AclUserItem>> GetUsersAsync(AclUserPageQuery query, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?>
        {
            ["page"] = Math.Max(1, query.Page).ToString(),
            ["size"] = Math.Clamp(query.Size, 5, 100).ToString(),
            ["name"] = TrimOrNull(query.Name),
            ["mobile"] = TrimOrNull(query.Mobile)
        };
        return await _transport.SendJsonAsync<PaginateData<AclUserItem>>(HttpMethod.Get, ApiRoutes.User, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new PaginateData<AclUserItem>();
    }

    public async Task AddUserAsync(AclUserAddRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Post, ApiRoutes.User, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task UpdateUserAsync(AclUserUpdateRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Put, ApiRoutes.User, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task ResetUserPasswordAsync(string id, string newPassword, CancellationToken ct = default)
    {
        var req = new AclUserResetPasswordRequest { Id = id.Trim(), Password = newPassword };
        await _transport.SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.UserPassword, null, req, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task UpdateUsersStatusAsync(IReadOnlyList<string> ids, string status, CancellationToken ct = default)
    {
        var req = new AclUserStatusRequest
        {
            Id = ids.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct(StringComparer.Ordinal).ToList(),
            Status = status.Trim()
        };
        await _transport.SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.UserStatus, null, req, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task UpdateUserRolesAsync(string id, IReadOnlyList<string> roleIds, CancellationToken ct = default)
    {
        var req = new AclUserRolesRequest
        {
            Id = id.Trim(),
            RolesId = roleIds.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct(StringComparer.Ordinal).ToList()
        };
        await _transport.SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.UserRoles, null, req, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task RemoveUserHardAsync(string id, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?> { ["id"] = id.Trim() };
        await _transport.SendJsonAsync<object>(HttpMethod.Delete, ApiRoutes.User, qp, null, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task<PaginateData<AclRoleItem>> GetRolesPageAsync(AclRolePageQuery query, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?>
        {
            ["page"] = Math.Max(1, query.Page).ToString(),
            ["size"] = Math.Clamp(query.Size, 1, 100).ToString(),
            ["name"] = TrimOrNull(query.Name)
        };
        return await _transport.SendJsonAsync<PaginateData<AclRoleItem>>(HttpMethod.Get, ApiRoutes.Role, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new PaginateData<AclRoleItem>();
    }

    public async Task<IReadOnlyList<AclRoleItem>> GetRolesListAsync(string? name = null, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?> { ["name"] = TrimOrNull(name) };
        var data = await _transport.SendJsonAsync<PaginateData<AclRoleItem>>(HttpMethod.Get, ApiRoutes.RoleList, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false);
        return data?.List ?? [];
    }

    public async Task AddRoleAsync(AclRoleSaveRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Post, ApiRoutes.Role, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task UpdateRoleAsync(AclRoleSaveRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Put, ApiRoutes.Role, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task UpdateRolesStatusAsync(IReadOnlyList<string> ids, string status, CancellationToken ct = default)
    {
        var req = new AclRoleStatusRequest
        {
            Id = ids.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct(StringComparer.Ordinal).ToList(),
            Status = status.Trim()
        };
        await _transport.SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.RoleStatus, null, req, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task RemoveRoleHardAsync(string id, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?> { ["id"] = id.Trim() };
        await _transport.SendJsonAsync<object>(HttpMethod.Delete, ApiRoutes.Role, qp, null, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<string>> GetRoleMenusAsync(string roleId, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?> { ["id"] = roleId.Trim() };
        return await _transport.SendJsonAsync<List<string>>(HttpMethod.Get, ApiRoutes.RoleMenus, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? [];
    }

    public async Task AssignRoleMenusAsync(string roleId, IReadOnlyList<string> menuIds, CancellationToken ct = default)
    {
        var req = new AclRoleMenusRequest
        {
            Id = roleId.Trim(),
            MenusId = menuIds.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct(StringComparer.Ordinal).ToList()
        };
        await _transport.SendJsonAsync<object>(HttpMethod.Post, ApiRoutes.RoleMenus, null, req, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<string>> GetRoleApisAsync(string roleId, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?> { ["id"] = roleId.Trim() };
        return await _transport.SendJsonAsync<List<string>>(HttpMethod.Get, ApiRoutes.RoleApis, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? [];
    }

    public async Task AssignRoleApisAsync(string roleId, IReadOnlyList<string> apiIds, CancellationToken ct = default)
    {
        var req = new AclRoleApisRequest
        {
            Id = roleId.Trim(),
            ApisId = apiIds.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct(StringComparer.Ordinal).ToList()
        };
        await _transport.SendJsonAsync<object>(HttpMethod.Post, ApiRoutes.RoleApis, null, req, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<MenuNode>> GetAllMenusAsync(CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<List<MenuNode>>(HttpMethod.Get, ApiRoutes.MenuList, null, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? [];
    }

    public async Task AddMenuAsync(MenuNode request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Post, ApiRoutes.Menu, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task UpdateMenuAsync(MenuNode request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Put, ApiRoutes.Menu, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task RemoveMenuAsync(string id, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?> { ["id"] = id.Trim() };
        await _transport.SendJsonAsync<object>(HttpMethod.Delete, ApiRoutes.Menu, qp, null, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AclApiItem>> GetAllApisAsync(CancellationToken ct = default)
    {
        var list = await _transport.SendJsonAsync<List<AclApiItem>>(HttpMethod.Get, ApiRoutes.ApiCatalog, null, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
                   ?? [];
        return Services.AclDomainHelper.SortApiTree(list);
    }

    public async Task AddApiAsync(AclApiSaveRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Post, ApiRoutes.ApiCatalog, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task UpdateApiAsync(AclApiSaveRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Put, ApiRoutes.ApiCatalog, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task RemoveApiAsync(string id, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?> { ["id"] = id.Trim() };
        await _transport.SendJsonAsync<object>(HttpMethod.Delete, ApiRoutes.ApiCatalog, qp, null, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AclDepartmentItem>> GetAllDepartmentsAsync(CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<List<AclDepartmentItem>>(HttpMethod.Get, ApiRoutes.Department, null, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? [];
    }

    public async Task AddDepartmentAsync(AclDepartmentSaveRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Post, ApiRoutes.Department, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task UpdateDepartmentAsync(AclDepartmentSaveRequest request, CancellationToken ct = default)
    {
        await _transport.SendJsonAsync<object>(HttpMethod.Put, ApiRoutes.Department, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task RemoveDepartmentAsync(string id, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?> { ["id"] = id.Trim() };
        await _transport.SendJsonAsync<object>(HttpMethod.Delete, ApiRoutes.Department, qp, null, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task<PaginateData<OperatingEntityItem>> GetOperatingEntitiesAsync(OperatingEntityPageQuery query, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?>
        {
            ["page"] = Math.Max(1, query.Page).ToString(),
            ["size"] = Math.Clamp(query.Size, 5, 100).ToString(),
            ["keyword"] = TrimOrNull(query.Keyword),
            ["status"] = TrimOrNull(query.Status),
            ["taxpayer_type"] = TrimOrNull(query.TaxpayerType)
        };
        return await _transport.SendJsonAsync<PaginateData<OperatingEntityItem>>(HttpMethod.Get, ApiRoutes.OperatingEntity, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new PaginateData<OperatingEntityItem>();
    }

    public async Task<OperatingEntityItem> AddOperatingEntityAsync(OperatingEntitySaveRequest request, CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<OperatingEntityItem>(HttpMethod.Post, ApiRoutes.OperatingEntity, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false)
               ?? new OperatingEntityItem();
    }

    public async Task<OperatingEntityItem> UpdateOperatingEntityAsync(OperatingEntitySaveRequest request, CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<OperatingEntityItem>(HttpMethod.Put, ApiRoutes.OperatingEntity, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false)
               ?? new OperatingEntityItem();
    }

    public async Task UpdateOperatingEntityStatusAsync(string id, string status, CancellationToken ct = default)
    {
        var req = new OperatingEntityStatusRequest { Id = id.Trim(), Status = status.Trim() };
        await _transport.SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.OperatingEntityStatus, null, req, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task SetDefaultOperatingEntityAsync(string id, CancellationToken ct = default)
    {
        var req = new OperatingEntityDefaultRequest { Id = id.Trim() };
        await _transport.SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.OperatingEntityDefault, null, req, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task RemoveOperatingEntityAsync(string id, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?> { ["id"] = id.Trim() };
        await _transport.SendJsonAsync<object>(HttpMethod.Delete, ApiRoutes.OperatingEntity, qp, null, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task<AppVersionPageData> GetAppVersionsAsync(AppVersionPageQuery query, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?>
        {
            ["page"] = Math.Max(1, query.Page).ToString(),
            ["size"] = Math.Clamp(query.Size, 5, 100).ToString(),
            ["platform"] = TrimOrNull(query.Platform),
            ["status"] = TrimOrNull(query.Status),
            ["keyword"] = TrimOrNull(query.Keyword)
        };
        return await _transport.SendJsonAsync<AppVersionPageData>(HttpMethod.Get, ApiRoutes.AppVersion, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new AppVersionPageData();
    }

    public async Task<AppVersionItem> AddAppVersionAsync(AppVersionSaveRequest request, CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<AppVersionItem>(HttpMethod.Post, ApiRoutes.AppVersion, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false)
               ?? new AppVersionItem();
    }

    public async Task<AppVersionItem> UpdateAppVersionAsync(AppVersionSaveRequest request, CancellationToken ct = default)
    {
        return await _transport.SendJsonAsync<AppVersionItem>(HttpMethod.Put, ApiRoutes.AppVersion, null, request, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false)
               ?? new AppVersionItem();
    }

    public async Task UpdateAppVersionStatusAsync(string id, string status, CancellationToken ct = default)
    {
        var req = new AppVersionStatusRequest { Id = id.Trim(), Status = status.Trim() };
        await _transport.SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.AppVersionStatus, null, req, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task RemoveAppVersionAsync(string id, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?> { ["id"] = id.Trim() };
        await _transport.SendJsonAsync<object>(HttpMethod.Delete, ApiRoutes.AppVersion, qp, null, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task<AppVersionUploadData> UploadAppVersionPackageAsync(string filePath, string platform, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            throw new FileNotFoundException("待上传安装包文件不存在", filePath);
        }

        // platform 通过 URL Query String 传递，multipart 字段名为 "file"，流式上传支持 5 分钟超时与进度汇报
        var qp = new Dictionary<string, string?>
        {
            ["platform"] = string.IsNullOrWhiteSpace(platform) ? AppVersionPlatforms.Android : platform.Trim()
        };

        await using var stream = File.OpenRead(filePath);
        using var form = new MultipartFormDataContent();
        var fileContent = new WmsHttpTransport.ProgressStreamContent(stream, progress);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(WmsHttpTransport.GuessMimeType(filePath));
        form.Add(fileContent, "file", Path.GetFileName(filePath));

        var result = await _transport.SendCoreAsync<AppVersionUploadData>(
            HttpMethod.Post,
            ApiRoutes.AppVersionUpload,
            qp,
            form,
            WmsHttpTransport.PackageUploadTimeout,
            ct).ConfigureAwait(false);
        if (result is null || string.IsNullOrWhiteSpace(result.FileName))
        {
            throw new ApiBusinessException(500, "安装包上传响应缺少有效文件名");
        }
        return result;
    }

    // ─── IMediaApiClient ───

    public async Task<string> UploadScopedImageAsync(string filePath, string scope, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            throw new FileNotFoundException("待上传文件不存在", filePath);
        }

        await using var stream = File.OpenRead(filePath);
        using var form = new MultipartFormDataContent();
        if (!string.IsNullOrWhiteSpace(scope))
        {
            form.Add(new StringContent(scope.Trim(), Encoding.UTF8), "scope");
        }

        var fileContent = new StreamContent(stream);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(WmsHttpTransport.GuessMimeType(filePath));
        form.Add(fileContent, "files", Path.GetFileName(filePath));

        var result = await _transport.SendCoreAsync<ImageUrlData>(HttpMethod.Post, ApiRoutes.ImagesUpload, null, form, WmsHttpTransport.UploadTimeout, ct).ConfigureAwait(false);
        if (result is null || string.IsNullOrWhiteSpace(result.Url))
        {
            throw new ApiBusinessException(500, "文件上传响应缺少有效链接");
        }
        return result.Url;
    }

    public async Task<PaginateData<ImageLibraryItem>> GetImagesAsync(ImageLibraryQuery query, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?>
        {
            ["page"] = Math.Max(1, query.Page).ToString(),
            ["size"] = Math.Clamp(query.Size, 5, 100).ToString(),
            ["name"] = TrimOrNull(query.Name),
            ["scope"] = TrimOrNull(query.Scope)
        };
        return await _transport.SendJsonAsync<PaginateData<ImageLibraryItem>>(HttpMethod.Get, ApiRoutes.ImagesUpload, qp, null, WmsHttpTransport.ReadTimeout, ct).ConfigureAwait(false)
               ?? new PaginateData<ImageLibraryItem>();
    }

    public async Task RemoveImageAsync(string key, CancellationToken ct = default)
    {
        var qp = new Dictionary<string, string?> { ["key"] = key.Trim() };
        await _transport.SendJsonAsync<object>(HttpMethod.Delete, ApiRoutes.ImagesUpload, qp, null, WmsHttpTransport.WriteTimeout, ct).ConfigureAwait(false);
    }

    public string BuildImageUrl(string reference, string? thumbSuffix = null)
        => Services.MaterialQuoteCalculator.BuildImageUrl(AppConfig.ResolveImageBaseUrl(), reference, thumbSuffix);

    public Task<byte[]> DownloadImageAsync(string imageReference, CancellationToken ct = default)
    {
        var resolved = ResolveImageUrl(AppConfig.ResolveImageBaseUrl(), imageReference);
        return _transport.DownloadBytesAsync(
            resolved,
            "image/*",
            WmsHttpTransport.MaxAttachmentDownloadBytes,
            WmsHttpTransport.DownloadTimeout,
            progress: null,
            ct);
    }

    public Task<byte[]> DownloadAttachmentAsync(string reference, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var resolved = ResolveImageUrl(AppConfig.ResolveImageBaseUrl(), reference);
        return _transport.DownloadBytesAsync(
            resolved,
            "*/*",
            WmsHttpTransport.MaxAttachmentDownloadBytes,
            WmsHttpTransport.DownloadTimeout,
            progress,
            ct);
    }

    public Task DownloadFileAsync(string absoluteOrRelativeUrl, string destinationFilePath, long maxBytes = 250 * 1024 * 1024, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var resolved = WmsHttpTransport.ResolveAssetUrl(BaseUrl, absoluteOrRelativeUrl);
        return _transport.DownloadToFileAsync(resolved, destinationFilePath, maxBytes, TimeSpan.FromMinutes(5), progress, ct);
    }

    public static string ResolveImageUrl(string imageBaseUrl, string reference)
        => WmsHttpTransport.ResolveAssetUrl(imageBaseUrl, reference);
}
