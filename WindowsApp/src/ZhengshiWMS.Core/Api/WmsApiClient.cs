using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Storage;

namespace ZhengshiWMS.Core.Api;

public sealed class WmsApiClient : IWmsApiClient
{
    private const int MaxResponseBytes = 4 * 1024 * 1024;
    private const int MaxImageDownloadBytes = 25 * 1024 * 1024;

    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(35);
    private static readonly TimeSpan ImageUploadTimeout = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan ImageDownloadTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan LogoutTimeout = TimeSpan.FromSeconds(2);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _httpClient;
    private readonly IRedactedLogger? _logger;
    private readonly object _stateLock = new();
    private string _baseUrl;
    private string? _token;
    private long _requestSeq;

    public event Action? UnauthorizedDetected;

    public string BaseUrl
    {
        get
        {
            lock (_stateLock)
            {
                return _baseUrl;
            }
        }
    }

    public WmsApiClient(HttpClient httpClient, IRedactedLogger? logger = null, string? baseUrl = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _logger = logger;
        _baseUrl = NormalizeBaseUrl(baseUrl ?? ClientConstants.DefaultApiBaseUrl);
    }

    public void ConfigureBaseUrl(string baseUrl)
    {
        lock (_stateLock)
        {
            _baseUrl = NormalizeBaseUrl(baseUrl);
        }
    }

    public void SetToken(string? token)
    {
        lock (_stateLock)
        {
            _token = string.IsNullOrWhiteSpace(token) ? null : token.Trim();
        }
    }

    public async Task<LoginData> LoginAsync(string mobile, string password, CancellationToken ct = default)
    {
        var req = new LoginRequest
        {
            Mobile = mobile.Trim(),
            Password = password,
            DeviceType = ClientConstants.DeviceType
        };
        var result = await SendJsonAsync<LoginData>(HttpMethod.Post, ApiRoutes.AuthLogin, null, req, WriteTimeout, ct).ConfigureAwait(false);
        if (result is null || string.IsNullOrWhiteSpace(result.Token))
        {
            throw new ApiBusinessException(500, "登录成功响应中缺少有效身份令牌");
        }
        return result;
    }

    public async Task LogoutAsync(CancellationToken ct = default)
    {
        await SendJsonAsync<object>(HttpMethod.Post, ApiRoutes.AuthLogout, null, null, LogoutTimeout, ct).ConfigureAwait(false);
    }

    public async Task<UserProfile> GetProfileAsync(CancellationToken ct = default)
    {
        return await SendJsonAsync<UserProfile>(HttpMethod.Get, ApiRoutes.AccountProfile, null, null, ReadTimeout, ct).ConfigureAwait(false)
               ?? new UserProfile();
    }

    public async Task<AccountPermissions> GetPermissionsAsync(CancellationToken ct = default)
    {
        return await SendJsonAsync<AccountPermissions>(HttpMethod.Get, ApiRoutes.AccountMenu, null, null, ReadTimeout, ct).ConfigureAwait(false)
               ?? new AccountPermissions();
    }

    public async Task<IReadOnlyList<CustomerItem>> GetCustomersAsync(CancellationToken ct = default)
    {
        var page = await SendJsonAsync<PaginateData<CustomerItem>>(HttpMethod.Get, ApiRoutes.CustomerList, null, null, ReadTimeout, ct).ConfigureAwait(false);
        return page?.List ?? [];
    }

    public async Task<IReadOnlyList<OperatingEntityOption>> GetOperatingEntityOptionsAsync(string status = "active", CancellationToken ct = default)
    {
        var query = new Dictionary<string, string?>
        {
            ["status"] = string.IsNullOrWhiteSpace(status) ? "active" : status.Trim()
        };
        return await SendJsonAsync<List<OperatingEntityOption>>(HttpMethod.Get, ApiRoutes.OperatingEntityOptions, query, null, ReadTimeout, ct).ConfigureAwait(false)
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
            ["category_id"] = filters?.CategoryId,
            ["material"] = filters?.Material,
            ["surface_treatment"] = filters?.SurfaceTreatment,
            ["strength_grade"] = filters?.StrengthGrade
        };
        return await SendJsonAsync<PaginateData<MaterialItem>>(HttpMethod.Get, ApiRoutes.MaterialPage, query, null, ReadTimeout, ct).ConfigureAwait(false)
               ?? new PaginateData<MaterialItem>();
    }

    public async Task<IReadOnlyList<MaterialPriceItem>> GetMaterialPricesAsync(string materialId, string? customerId, CancellationToken ct = default)
    {
        var query = new Dictionary<string, string?>
        {
            ["material_id"] = materialId.Trim(),
            ["customer_id"] = customerId
        };
        return await SendJsonAsync<List<MaterialPriceItem>>(HttpMethod.Get, ApiRoutes.MaterialPrices, query, null, ReadTimeout, ct).ConfigureAwait(false)
               ?? [];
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
        return await SendJsonAsync<List<MaterialLatestPriceItem>>(HttpMethod.Post, ApiRoutes.MaterialLatestPrices, null, req, ReadTimeout, ct).ConfigureAwait(false)
               ?? [];
    }

    public async Task<PaginateData<OutboundOrderItem>> GetOutboundOrdersAsync(OutboundOrdersQuery query, CancellationToken ct = default)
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
        return await SendJsonAsync<PaginateData<OutboundOrderItem>>(HttpMethod.Get, ApiRoutes.OutboundPage, qp, null, ReadTimeout, ct).ConfigureAwait(false)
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
        return await SendJsonAsync<List<OutboundOrderMaterial>>(HttpMethod.Get, ApiRoutes.OutboundMaterials, query, null, ReadTimeout, ct).ConfigureAwait(false)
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
        return await SendJsonAsync<List<OutboundCustomerMaterialItem>>(HttpMethod.Get, ApiRoutes.OutboundCustomerMaterials, query, null, ReadTimeout, ct).ConfigureAwait(false)
               ?? [];
    }

    public async Task<IReadOnlyList<OutboundRecentCustomerItem>> GetRecentCustomersAsync(int days = 5, int limit = 5, CancellationToken ct = default)
    {
        var query = new Dictionary<string, string?>
        {
            ["days"] = Math.Clamp(days, 1, 90).ToString(),
            ["limit"] = Math.Clamp(limit, 1, 20).ToString()
        };
        return await SendJsonAsync<List<OutboundRecentCustomerItem>>(HttpMethod.Get, ApiRoutes.OutboundRecentCustomers, query, null, ReadTimeout, ct).ConfigureAwait(false)
               ?? [];
    }

    public async Task<OutboundDispatchData> DispatchOutboundAsync(OutboundDispatchRequest request, CancellationToken ct = default)
    {
        return await SendJsonAsync<OutboundDispatchData>(HttpMethod.Post, ApiRoutes.OutboundDispatch, null, request, WriteTimeout, ct).ConfigureAwait(false)
               ?? new OutboundDispatchData();
    }

    public async Task UpdateDispatchOutboundAsync(OutboundDispatchUpdateRequest request, CancellationToken ct = default)
    {
        await SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.OutboundDispatch, null, request, WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task ReceiptOutboundAsync(OutboundOrderReceiptRequest request, CancellationToken ct = default)
    {
        await SendJsonAsync<object>(HttpMethod.Patch, ApiRoutes.OutboundReceipt, null, request, WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task FastDepartureOutboundAsync(FastOutboundRequest request, CancellationToken ct = default)
    {
        await SendJsonAsync<object>(HttpMethod.Post, ApiRoutes.OutboundFastDeparture, null, request, WriteTimeout, ct).ConfigureAwait(false);
    }

    public async Task<string> UploadScopedImageAsync(string filePath, string scope, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            throw new FileNotFoundException("待上传图片文件不存在", filePath);
        }

        await using var stream = File.OpenRead(filePath);
        using var form = new MultipartFormDataContent();
        if (!string.IsNullOrWhiteSpace(scope))
        {
            form.Add(new StringContent(scope.Trim(), Encoding.UTF8), "scope");
        }

        var fileContent = new StreamContent(stream);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(GuessImageMimeType(filePath));
        form.Add(fileContent, "files", Path.GetFileName(filePath));

        var result = await SendCoreAsync<ImageUrlData>(HttpMethod.Post, ApiRoutes.ImagesUpload, null, form, ImageUploadTimeout, ct).ConfigureAwait(false);
        if (result is null || string.IsNullOrWhiteSpace(result.Url))
        {
            throw new ApiBusinessException(500, "图片上传响应缺少有效链接");
        }
        return result.Url;
    }

    public async Task<byte[]> DownloadImageAsync(string imageReference, CancellationToken ct = default)
    {
        var resolved = ResolveImageUrl(AppConfig.ResolveImageBaseUrl(), imageReference);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(ImageDownloadTimeout);

        using var req = new HttpRequestMessage(HttpMethod.Get, resolved);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("image/*"));

        HttpResponseMessage resp;
        try
        {
            resp = await _httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            throw new ApiTransportException("下载图片超时，请重试。", ex, isTimeout: true);
        }
        catch (HttpRequestException ex)
        {
            throw new ApiTransportException($"下载图片失败：{ex.Message}", ex);
        }

        using (resp)
        {
            if (!resp.IsSuccessStatusCode)
            {
                throw new ApiBusinessException((int)resp.StatusCode, $"下载图片失败（HTTP {(int)resp.StatusCode}）");
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
            using var ms = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer, cts.Token).ConfigureAwait(false)) > 0)
            {
                if (ms.Length + read > MaxImageDownloadBytes)
                {
                    throw new ApiBusinessException(413, "图片文件超过 25 MB，无法预览");
                }
                ms.Write(buffer, 0, read);
            }

            if (ms.Length == 0)
            {
                throw new ApiBusinessException(500, "图片文件内容为空");
            }
            return ms.ToArray();
        }
    }

    public static string ResolveImageUrl(string imageBaseUrl, string reference)
    {
        var trimmed = reference?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new ArgumentException("图片地址为空", nameof(reference));
        }
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var abs))
        {
            if (!string.Equals(abs.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(abs.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"不支持的图片协议：{abs.Scheme}", nameof(reference));
            }
            return abs.AbsoluteUri;
        }

        var normalizedBase = imageBaseUrl.Trim().TrimEnd('/') + "/";
        if (!Uri.TryCreate(normalizedBase, UriKind.Absolute, out var baseUri))
        {
            throw new ArgumentException("图片服务基础地址无效", nameof(imageBaseUrl));
        }
        return new Uri(baseUri, trimmed.TrimStart('/')).AbsoluteUri;
    }

    private Task<T?> SendJsonAsync<T>(HttpMethod method, string path, IDictionary<string, string?>? query, object? payload, TimeSpan timeout, CancellationToken ct)
    {
        HttpContent? content = null;
        if (payload is not null)
        {
            var json = JsonSerializer.Serialize(payload, payload.GetType(), JsonOptions);
            content = new StringContent(json, Encoding.UTF8, "application/json");
        }
        return SendCoreAsync<T>(method, path, query, content, timeout, ct);
    }

    private async Task<T?> SendCoreAsync<T>(HttpMethod method, string path, IDictionary<string, string?>? query, HttpContent? content, TimeSpan timeout, CancellationToken ct)
    {
        string baseUrl;
        string? token;
        lock (_stateLock)
        {
            baseUrl = _baseUrl;
            token = _token;
        }

        var targetUrl = BuildUrl(baseUrl, path, query);
        var requestId = $"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}-{Interlocked.Increment(ref _requestSeq)}";
        var sw = Stopwatch.StartNew();

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);

        using var req = new HttpRequestMessage(method, targetUrl) { Content = content };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!string.IsNullOrWhiteSpace(token))
        {
            // 服务端要求原始 JWT 字符串，不带 Bearer 前缀
            req.Headers.TryAddWithoutValidation("Authorization", token);
        }

        HttpResponseMessage resp;
        try
        {
            resp = await _httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _logger?.RecordRequest(requestId, method.Method, path, null, null, sw.ElapsedMilliseconds, "cancelled");
            throw;
        }
        catch (OperationCanceledException ex)
        {
            _logger?.RecordRequest(requestId, method.Method, path, null, null, sw.ElapsedMilliseconds, "timeout");
            throw new ApiTransportException("连接线上服务超时，服务端状态未知，请刷新核对后再操作。", ex, isTimeout: true);
        }
        catch (HttpRequestException ex)
        {
            _logger?.RecordRequest(requestId, method.Method, path, null, null, sw.ElapsedMilliseconds, "network_error");
            throw new ApiTransportException($"网络请求失败：{ex.Message}", ex);
        }

        using (resp)
        {
            byte[] rawBytes;
            try
            {
                rawBytes = await ReadBoundedBytesAsync(resp.Content, MaxResponseBytes, cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                _logger?.RecordRequest(requestId, method.Method, path, (int)resp.StatusCode, null, sw.ElapsedMilliseconds, "cancelled");
                throw;
            }
            catch (Exception ex)
            {
                _logger?.RecordRequest(requestId, method.Method, path, (int)resp.StatusCode, null, sw.ElapsedMilliseconds, "read_error");
                throw new ApiTransportException("读取服务端响应中断，状态未知。", ex, isTimeout: ex is OperationCanceledException);
            }

            if (resp.StatusCode == HttpStatusCode.Unauthorized)
            {
                var msg = "登录已过期，请重新登录";
                if (TryDeserializeEnvelope(rawBytes, out var unauthEnv) && !string.IsNullOrWhiteSpace(unauthEnv?.Msg))
                {
                    msg = unauthEnv.Msg;
                }
                _logger?.RecordRequest(requestId, method.Method, path, 401, 401, sw.ElapsedMilliseconds, "unauthorized");
                if (!string.Equals(path, ApiRoutes.AuthLogin, StringComparison.Ordinal))
                {
                    UnauthorizedDetected?.Invoke();
                }
                throw new ApiBusinessException(401, msg);
            }

            if (!TryDeserializeEnvelope(rawBytes, out var env) || env is null)
            {
                _logger?.RecordRequest(requestId, method.Method, path, (int)resp.StatusCode, null, sw.ElapsedMilliseconds, "invalid_json");
                throw new ApiTransportException($"服务端返回了无法识别的响应（HTTP {(int)resp.StatusCode}）");
            }

            _logger?.RecordRequest(requestId, method.Method, path, (int)resp.StatusCode, env.Code, sw.ElapsedMilliseconds, env.Code == 200 ? "ok" : "business_error");

            if (env.Code != 200)
            {
                if (env.Code == 401 && !string.Equals(path, ApiRoutes.AuthLogin, StringComparison.Ordinal))
                {
                    UnauthorizedDetected?.Invoke();
                }
                throw new ApiBusinessException(env.Code, env.Msg);
            }

            if (typeof(T) == typeof(object)
                || env.Data.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            {
                return default;
            }

            try
            {
                return env.Data.Deserialize<T>(JsonOptions);
            }
            catch (JsonException ex)
            {
                throw new ApiTransportException($"响应数据解析失败：{ex.Message}", ex);
            }
        }
    }

    private static bool TryDeserializeEnvelope(byte[] rawBytes, out RawApiEnvelope? envelope)
    {
        envelope = null;
        if (rawBytes.Length == 0)
        {
            return false;
        }
        try
        {
            envelope = JsonSerializer.Deserialize<RawApiEnvelope>(rawBytes, JsonOptions);
            return envelope is not null;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static async Task<byte[]> ReadBoundedBytesAsync(HttpContent content, int maxBytes, CancellationToken ct)
    {
        await using var stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buffer = new byte[16384];
        int read;
        while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (ms.Length + read > maxBytes)
            {
                throw new IOException("响应体超过允许上限");
            }
            ms.Write(buffer, 0, read);
        }
        return ms.ToArray();
    }

    private static string BuildUrl(string baseUrl, string path, IDictionary<string, string?>? query)
    {
        var sb = new StringBuilder();
        sb.Append(baseUrl);
        if (!path.StartsWith('/'))
        {
            sb.Append('/');
        }
        sb.Append(path);

        if (query is { Count: > 0 })
        {
            var first = true;
            foreach (var (key, value) in query)
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    continue;
                }
                sb.Append(first ? '?' : '&');
                first = false;
                sb.Append(Uri.EscapeDataString(key));
                sb.Append('=');
                sb.Append(Uri.EscapeDataString(value.Trim()));
            }
        }
        return sb.ToString();
    }

    private static string NormalizeBaseUrl(string url)
        => string.IsNullOrWhiteSpace(url) ? ClientConstants.DefaultApiBaseUrl : url.Trim().TrimEnd('/');

    private static string GuessImageMimeType(string filePath)
    {
        return Path.GetExtension(filePath).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".bmp" => "image/bmp",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            _ => "application/octet-stream"
        };
    }
}
