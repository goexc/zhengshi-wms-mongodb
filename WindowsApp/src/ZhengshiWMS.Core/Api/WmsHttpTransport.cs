using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Storage;

namespace ZhengshiWMS.Core.Api;

public sealed record BinaryDownloadResult(byte[] Bytes, string? FileName, string ContentType);

/// <summary>
/// 统一 HTTP 传输引擎：承载原始 JWT 注入、分级超时、401 全局防重、统一拆包与流式上传下载。
/// 供各业务域 API 客户端共享，避免单一客户端巨石膨胀。
/// </summary>
public sealed class WmsHttpTransport
{
    public const int MaxJsonResponseBytes = 16 * 1024 * 1024;
    public const int MaxAttachmentDownloadBytes = 25 * 1024 * 1024;

    private sealed class ResponseSizeExceededException(string message) : IOException(message);

    public static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(25);
    public static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(35);
    public static readonly TimeSpan ReportTimeout = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan UploadTimeout = TimeSpan.FromSeconds(90);
    public static readonly TimeSpan PackageUploadTimeout = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan RecountTimeout = TimeSpan.FromSeconds(120);
    public static readonly TimeSpan DownloadTimeout = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan LogoutTimeout = TimeSpan.FromSeconds(2);

    public static readonly JsonSerializerOptions JsonOptions = new()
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

    public WmsHttpTransport(HttpClient httpClient, IRedactedLogger? logger = null, string? baseUrl = null)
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

    public Task<T?> SendJsonAsync<T>(
        HttpMethod method,
        string path,
        IDictionary<string, string?>? query,
        object? payload,
        TimeSpan timeout,
        CancellationToken ct = default,
        bool includeAuth = true)
    {
        HttpContent? content = null;
        if (payload is not null)
        {
            var json = JsonSerializer.Serialize(payload, payload.GetType(), JsonOptions);
            content = new StringContent(json, Encoding.UTF8, "application/json");
        }
        return SendCoreAsync<T>(method, path, query, content, timeout, ct, includeAuth);
    }

    public async Task<T?> SendCoreAsync<T>(
        HttpMethod method,
        string path,
        IDictionary<string, string?>? query,
        HttpContent? content,
        TimeSpan timeout,
        CancellationToken ct = default,
        bool includeAuth = true)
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
        if (includeAuth && !string.IsNullOrWhiteSpace(token))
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
                rawBytes = await ReadBoundedBytesAsync(resp.Content, MaxJsonResponseBytes, cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                _logger?.RecordRequest(requestId, method.Method, path, (int)resp.StatusCode, null, sw.ElapsedMilliseconds, "cancelled");
                throw;
            }
            catch (ResponseSizeExceededException ex)
            {
                _logger?.RecordRequest(requestId, method.Method, path, (int)resp.StatusCode, null, sw.ElapsedMilliseconds, "response_too_large");
                throw new ApiBusinessException(413, ex.Message);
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
                if (ShouldNotifyUnauthorized(includeAuth, path, token))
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
                if (env.Code == 401 && ShouldNotifyUnauthorized(includeAuth, path, token))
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

    public async Task<BinaryDownloadResult> SendJsonForDownloadAsync(
        HttpMethod method,
        string path,
        IDictionary<string, string?>? query,
        object? payload,
        TimeSpan timeout,
        int maxBytes = MaxAttachmentDownloadBytes,
        CancellationToken ct = default,
        bool includeAuth = true)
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

        HttpContent? content = null;
        if (payload is not null)
        {
            var json = JsonSerializer.Serialize(payload, payload.GetType(), JsonOptions);
            content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        using var req = new HttpRequestMessage(method, targetUrl) { Content = content };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*"));
        if (includeAuth && !string.IsNullOrWhiteSpace(token))
        {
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
            throw new ApiTransportException("导出文件超时，请稍后重试。", ex, isTimeout: true);
        }
        catch (HttpRequestException ex)
        {
            _logger?.RecordRequest(requestId, method.Method, path, null, null, sw.ElapsedMilliseconds, "network_error");
            throw new ApiTransportException($"导出请求失败：{ex.Message}", ex);
        }

        using (resp)
        {
            byte[] rawBytes;
            try
            {
                rawBytes = await ReadBoundedBytesAsync(resp.Content, maxBytes, cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                _logger?.RecordRequest(requestId, method.Method, path, (int)resp.StatusCode, null, sw.ElapsedMilliseconds, "cancelled");
                throw;
            }
            catch (ResponseSizeExceededException ex)
            {
                _logger?.RecordRequest(requestId, method.Method, path, (int)resp.StatusCode, null, sw.ElapsedMilliseconds, "response_too_large");
                throw new ApiBusinessException(413, ex.Message);
            }
            catch (Exception ex)
            {
                _logger?.RecordRequest(requestId, method.Method, path, (int)resp.StatusCode, null, sw.ElapsedMilliseconds, "read_error");
                throw new ApiTransportException($"读取导出文件内容失败：{ex.Message}", ex, isTimeout: ex is OperationCanceledException);
            }

            var mediaType = resp.Content.Headers.ContentType?.MediaType ?? string.Empty;

            if (resp.StatusCode == HttpStatusCode.Unauthorized)
            {
                var msg = "登录已过期，请重新登录";
                if (TryDeserializeEnvelope(rawBytes, out var unauthEnv) && !string.IsNullOrWhiteSpace(unauthEnv?.Msg))
                {
                    msg = unauthEnv.Msg;
                }
                _logger?.RecordRequest(requestId, method.Method, path, 401, 401, sw.ElapsedMilliseconds, "unauthorized");
                if (ShouldNotifyUnauthorized(includeAuth, path, token))
                {
                    UnauthorizedDetected?.Invoke();
                }
                throw new ApiBusinessException(401, msg);
            }

            // 后端导出接口业务校验失败时可能返回 HTTP 200 + application/json { code, msg }（兼容 UTF-8 BOM 与前导空白）
            var trimmedBytes = TrimBomAndAsciiWhitespace(rawBytes);
            var looksLikeJson = mediaType.Contains("json", StringComparison.OrdinalIgnoreCase)
                || (trimmedBytes.Length > 0 && trimmedBytes[0] == (byte)'{');
            if (looksLikeJson && TryDeserializeEnvelope(rawBytes, out var env) && env is not null)
            {
                _logger?.RecordRequest(requestId, method.Method, path, (int)resp.StatusCode, env.Code, sw.ElapsedMilliseconds, env.Code == 200 ? "unexpected_json" : "business_error");
                if (env.Code == 401 && ShouldNotifyUnauthorized(includeAuth, path, token))
                {
                    UnauthorizedDetected?.Invoke();
                }
                var message = string.IsNullOrWhiteSpace(env.Msg) ? "导出失败，服务端未返回文件流" : env.Msg;
                throw new ApiBusinessException(env.Code == 200 ? 500 : env.Code, message);
            }

            if (!resp.IsSuccessStatusCode)
            {
                _logger?.RecordRequest(requestId, method.Method, path, (int)resp.StatusCode, null, sw.ElapsedMilliseconds, "http_error");
                throw new ApiBusinessException((int)resp.StatusCode, $"导出失败（HTTP {(int)resp.StatusCode}）");
            }

            if (rawBytes.Length == 0)
            {
                _logger?.RecordRequest(requestId, method.Method, path, (int)resp.StatusCode, null, sw.ElapsedMilliseconds, "empty_download");
                throw new ApiBusinessException(500, "导出的文件内容为空");
            }

            var fileName = ExtractContentDispositionFileName(resp.Content.Headers.ContentDisposition);
            _logger?.RecordRequest(requestId, method.Method, path, (int)resp.StatusCode, 200, sw.ElapsedMilliseconds, "download_ok");
            return new BinaryDownloadResult(rawBytes, fileName, string.IsNullOrWhiteSpace(mediaType) ? "application/octet-stream" : mediaType);
        }
    }

    private static string? ExtractContentDispositionFileName(ContentDispositionHeaderValue? header)
    {
        if (header is null) return null;
        string cleaned;
        if (!string.IsNullOrWhiteSpace(header.FileNameStar))
        {
            // .NET ContentDispositionHeaderValue.FileNameStar 已按 RFC 5987 自动解码，严禁二次 UnescapeDataString
            cleaned = header.FileNameStar.Trim().Trim('"');
        }
        else if (!string.IsNullOrWhiteSpace(header.FileName))
        {
            cleaned = header.FileName.Trim().Trim('"');
            if (cleaned.Contains('%', StringComparison.Ordinal))
            {
                try
                {
                    cleaned = Uri.UnescapeDataString(cleaned);
                }
                catch
                {
                    // 保留原值，后续统一做安全文件名清洗
                }
            }
        }
        else
        {
            return null;
        }

        // 剥离目录穿越路径（含 / 与 \），并剔除非法字符与控制字符
        var leaf = Path.GetFileName(cleaned.Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(leaf)) return null;

        var invalidChars = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(leaf.Length);
        foreach (var ch in leaf)
        {
            if (ch < 0x20 || ch == 0x7F) continue;
            sb.Append(Array.IndexOf(invalidChars, ch) >= 0 ? '_' : ch);
        }

        var safe = sb.ToString().Trim().TrimEnd('.');
        if (string.IsNullOrWhiteSpace(safe) || safe is "." or "..")
        {
            return null;
        }
        return safe;
    }

    public async Task<byte[]> DownloadBytesAsync(
        string absoluteUrl,
        string acceptHeader,
        int maxBytes,
        TimeSpan timeout,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);

        using var req = new HttpRequestMessage(HttpMethod.Get, absoluteUrl);
        if (!string.IsNullOrWhiteSpace(acceptHeader))
        {
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(acceptHeader));
        }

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
            throw new ApiTransportException("下载文件超时，请重试。", ex, isTimeout: true);
        }
        catch (HttpRequestException ex)
        {
            throw new ApiTransportException($"下载文件失败：{ex.Message}", ex);
        }

        using (resp)
        {
            if (!resp.IsSuccessStatusCode)
            {
                throw new ApiBusinessException((int)resp.StatusCode, $"下载文件失败（HTTP {(int)resp.StatusCode}）");
            }

            try
            {
                var totalBytes = resp.Content.Headers.ContentLength;
                await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
                using var ms = new MemoryStream();
                var buffer = new byte[81920];
                int read;
                while ((read = await stream.ReadAsync(buffer, cts.Token).ConfigureAwait(false)) > 0)
                {
                    if (ms.Length + read > maxBytes)
                    {
                        throw new ApiBusinessException(413, $"文件大小超过 {maxBytes / (1024 * 1024)} MB 限制");
                    }
                    ms.Write(buffer, 0, read);
                    if (progress is not null && totalBytes is > 0)
                    {
                        progress.Report(Math.Clamp((double)ms.Length / totalBytes.Value, 0d, 1d));
                    }
                }

                if (ms.Length == 0)
                {
                    throw new ApiBusinessException(500, "下载的文件内容为空");
                }
                progress?.Report(1d);
                return ms.ToArray();
            }
            catch (ApiBusinessException)
            {
                throw;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException ex)
            {
                throw new ApiTransportException("下载文件超时，请重试。", ex, isTimeout: true);
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException)
            {
                throw new ApiTransportException($"下载文件失败：{ex.Message}", ex);
            }
        }
    }

    public async Task DownloadToFileAsync(
        string absoluteUrl,
        string destinationFilePath,
        long maxBytes,
        TimeSpan timeout,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);

        using var req = new HttpRequestMessage(HttpMethod.Get, absoluteUrl);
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
            throw new ApiTransportException("下载文件超时，请重试。", ex, isTimeout: true);
        }
        catch (HttpRequestException ex)
        {
            throw new ApiTransportException($"下载文件失败：{ex.Message}", ex);
        }

        using (resp)
        {
            if (!resp.IsSuccessStatusCode)
            {
                throw new ApiBusinessException((int)resp.StatusCode, $"下载文件失败（HTTP {(int)resp.StatusCode}）");
            }

            var dir = Path.GetDirectoryName(destinationFilePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var tempPath = $"{destinationFilePath}.{Guid.NewGuid():N}.part";
            try
            {
                var totalBytes = resp.Content.Headers.ContentLength;
                await using (var src = await resp.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false))
                await using (var dst = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                {
                    var buffer = new byte[81920];
                    long written = 0;
                    int read;
                    while ((read = await src.ReadAsync(buffer, cts.Token).ConfigureAwait(false)) > 0)
                    {
                        written += read;
                        if (written > maxBytes)
                        {
                            throw new ApiBusinessException(413, $"文件大小超过 {maxBytes / (1024 * 1024)} MB 限制");
                        }
                        await dst.WriteAsync(buffer.AsMemory(0, read), cts.Token).ConfigureAwait(false);
                        if (progress is not null && totalBytes is > 0)
                        {
                            progress.Report(Math.Clamp((double)written / totalBytes.Value, 0d, 1d));
                        }
                    }

                    if (written == 0)
                    {
                        throw new ApiBusinessException(500, "下载的文件内容为空");
                    }
                    await dst.FlushAsync(cts.Token).ConfigureAwait(false);
                }

                File.Move(tempPath, destinationFilePath, overwrite: true);
                progress?.Report(1d);
            }
            catch (ApiBusinessException)
            {
                TryDeleteTempFile(tempPath);
                throw;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                TryDeleteTempFile(tempPath);
                throw;
            }
            catch (OperationCanceledException ex)
            {
                TryDeleteTempFile(tempPath);
                throw new ApiTransportException("下载文件超时，请重试。", ex, isTimeout: true);
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException)
            {
                TryDeleteTempFile(tempPath);
                throw new ApiTransportException($"下载文件失败：{ex.Message}", ex);
            }
            catch
            {
                TryDeleteTempFile(tempPath);
                throw;
            }
        }
    }

    public static string BuildUrl(string baseUrl, string path, IDictionary<string, string?>? query)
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

    public static string ResolveAssetUrl(string assetBaseUrl, string reference)
    {
        var trimmed = reference?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new ArgumentException("附件地址为空", nameof(reference));
        }
        if (trimmed.Any(ch => ch < 0x20 || ch == 0x7F) || trimmed.Contains('\\', StringComparison.Ordinal))
        {
            throw new ArgumentException("附件地址包含非法字符", nameof(reference));
        }

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var abs))
        {
            if (!IsHttpOrHttps(abs))
            {
                throw new ArgumentException($"不支持的附件协议：{abs.Scheme}", nameof(reference));
            }
            return abs.AbsoluteUri;
        }

        if (trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            throw new ArgumentException("不支持相对协议地址", nameof(reference));
        }

        var normalizedBase = (assetBaseUrl ?? string.Empty).Trim().TrimEnd('/') + "/";
        if (!Uri.TryCreate(normalizedBase, UriKind.Absolute, out var baseUri) || !IsHttpOrHttps(baseUri))
        {
            throw new ArgumentException("附件服务基础地址无效", nameof(assetBaseUrl));
        }

        var relative = trimmed.TrimStart('/');
        if (string.IsNullOrWhiteSpace(relative))
        {
            throw new ArgumentException("附件地址为空", nameof(reference));
        }

        // 防止 "/file:///..."、"/javascript:..."、"/../..." 在 TrimStart('/') 后被解析成新协议或越界目录
        var pathPart = relative.Split('?', '#')[0];
        if (pathPart.Contains(':', StringComparison.Ordinal))
        {
            throw new ArgumentException("附件相对地址不允许包含协议前缀", nameof(reference));
        }
        foreach (var seg in pathPart.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var decodedSeg = seg;
            try { decodedSeg = Uri.UnescapeDataString(seg); } catch { }
            if (decodedSeg is "." or ".." || decodedSeg.Contains("..", StringComparison.Ordinal))
            {
                throw new ArgumentException("附件相对地址不允许包含目录穿越段", nameof(reference));
            }
        }

        if (!Uri.TryCreate(baseUri, relative, out var resolved) || !IsHttpOrHttps(resolved))
        {
            throw new ArgumentException("附件地址解析失败", nameof(reference));
        }
        if (!string.Equals(resolved.Scheme, baseUri.Scheme, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(resolved.Host, baseUri.Host, StringComparison.OrdinalIgnoreCase)
            || resolved.Port != baseUri.Port)
        {
            throw new ArgumentException("附件相对地址不允许跨站跳转", nameof(reference));
        }
        if (!resolved.AbsolutePath.StartsWith(baseUri.AbsolutePath, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("附件相对地址超出基础目录范围", nameof(reference));
        }

        return resolved.AbsoluteUri;
    }

    public static bool IsHttpOrHttps(Uri uri)
        => string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
           || string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    public static string NormalizeBaseUrl(string url)
        => string.IsNullOrWhiteSpace(url) ? ClientConstants.DefaultApiBaseUrl : url.Trim().TrimEnd('/');

    public static string GuessMimeType(string filePath)
    {
        return Path.GetExtension(filePath).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".bmp" => "image/bmp",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            ".pdf" => "application/pdf",
            ".ofd" => "application/ofd",
            ".doc" => "application/msword",
            ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            ".xls" => "application/vnd.ms-excel",
            ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            ".csv" => "text/csv",
            ".apk" => "application/vnd.android.package-archive",
            ".exe" => "application/octet-stream",
            ".msi" => "application/x-msi",
            ".zip" => "application/zip",
            _ => "application/octet-stream"
        };
    }

    /// <summary>
    /// 流式进度上报 HttpContent：用于大体积 APK / Windows 安装包上传，避免一次性读入内存并实时回报传输百分比。
    /// </summary>
    public sealed class ProgressStreamContent : HttpContent
    {
        private readonly Stream _stream;
        private readonly long _initialPosition;
        private readonly long _totalLength;
        private readonly IProgress<double>? _progress;
        private readonly int _bufferSize;

        public ProgressStreamContent(Stream stream, IProgress<double>? progress = null, int bufferSize = 81920)
        {
            _stream = stream ?? throw new ArgumentNullException(nameof(stream));
            _initialPosition = stream.CanSeek ? stream.Position : 0;
            _totalLength = stream.CanSeek ? Math.Max(0L, stream.Length - _initialPosition) : -1;
            _progress = progress;
            _bufferSize = Math.Max(4096, bufferSize);
        }

        protected override Task SerializeToStreamAsync(Stream target, TransportContext? context)
            => SerializeToStreamAsync(target, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(Stream target, TransportContext? context, CancellationToken cancellationToken)
        {
            if (_stream.CanSeek)
            {
                _stream.Position = _initialPosition;
            }
            var buffer = new byte[_bufferSize];
            long uploaded = 0;
            int read;
            while ((read = await _stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                uploaded += read;
                if (_progress is not null && _totalLength > 0)
                {
                    _progress.Report(Math.Clamp((double)uploaded / _totalLength, 0d, 1d));
                }
            }
            _progress?.Report(1d);
        }

        protected override bool TryComputeLength(out long length)
        {
            if (_totalLength >= 0)
            {
                length = _totalLength;
                return true;
            }
            length = 0;
            return false;
        }
    }

    private bool ShouldNotifyUnauthorized(bool includeAuth, string path, string? requestToken)
    {
        if (!includeAuth)
        {
            return false;
        }
        if (string.Equals(path, ApiRoutes.AuthLogin, StringComparison.Ordinal)
            || string.Equals(path, ApiRoutes.AuthLogout, StringComparison.Ordinal))
        {
            return false;
        }
        if (string.IsNullOrWhiteSpace(requestToken))
        {
            return false;
        }
        lock (_stateLock)
        {
            // 仅当触发 401 的请求与当前有效令牌一致时才广播登出，防止旧会话在途请求误踢新会话
            return string.Equals(_token, requestToken, StringComparison.Ordinal);
        }
    }

    private static ReadOnlySpan<byte> TrimBomAndAsciiWhitespace(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            bytes = bytes[3..];
        }
        var start = 0;
        while (start < bytes.Length && bytes[start] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
        {
            start++;
        }
        return bytes[start..];
    }

    private static bool TryDeserializeEnvelope(byte[] rawBytes, out RawApiEnvelope? envelope)
    {
        envelope = null;
        var span = TrimBomAndAsciiWhitespace(rawBytes);
        if (span.Length == 0)
        {
            return false;
        }
        try
        {
            envelope = JsonSerializer.Deserialize<RawApiEnvelope>(span, JsonOptions);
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
                throw new ResponseSizeExceededException($"响应体超过 {Math.Max(1, maxBytes / (1024 * 1024))} MB 限制");
            }
            ms.Write(buffer, 0, read);
        }
        return ms.ToArray();
    }

    private static void TryDeleteTempFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // ignore cleanup errors
        }
    }
}
