using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Xunit;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Core.Storage;

namespace ZhengshiWMS.Tests;

internal sealed class StubHttpMessageHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, int, Task<HttpResponseMessage>> _responder;
    public int CallCount { get; private set; }
    public List<HttpRequestMessage> CapturedRequests { get; } = [];

    public StubHttpMessageHandler(Func<HttpRequestMessage, int, Task<HttpResponseMessage>> responder)
    {
        _responder = responder;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        CallCount++;
        CapturedRequests.Add(request);
        return await _responder(request, CallCount);
    }

    public static HttpResponseMessage JsonResponse(object body, HttpStatusCode status = HttpStatusCode.OK)
        => new(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };
}

internal sealed class InMemoryConfigStore : IAppConfigStore
{
    public AppConfig Current { get; set; } = AppConfig.CreateDefault();
    public AppConfig Load() => Current;
    public void Save(AppConfig config) => Current = config;
}

internal sealed class InMemorySessionStore : ISessionStore
{
    public CachedSession? Stored { get; set; }
    public CachedSession? Load() => Stored;
    public void Save(CachedSession session) => Stored = session;
    public void Delete() => Stored = null;
}

public sealed class WmsApiClientAndSessionTests
{
    [Fact]
    public async Task LoginSendsWindowsDeviceTypeAndUsesRawJwtWithoutBearerPrefix()
    {
        string? seenLoginBody = null;
        string? seenAuthHeader = null;

        var handler = new StubHttpMessageHandler(async (req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == ApiRoutes.AuthLogin)
            {
                seenLoginBody = await req.Content!.ReadAsStringAsync();
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new { name = "张师傅", mobile = "13800001111", token = "raw-jwt-token-xyz", exp = DateTimeOffset.UtcNow.AddHours(6).ToUnixTimeSeconds() }
                });
            }
            if (req.RequestUri!.AbsolutePath == ApiRoutes.AccountProfile)
            {
                seenAuthHeader = req.Headers.TryGetValues("Authorization", out var vals) ? string.Join(",", vals) : null;
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new { name = "张师傅", department_name = "仓库部", company_name = "诸城市双喜机械有限公司" }
                });
            }
            if (req.RequestUri!.AbsolutePath == ApiRoutes.AccountMenu)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        menus = Array.Empty<object>(),
                        buttons = new[] { new { name = "极速开单", perms = "outbound:order:dispatch" } }
                    }
                });
            }
            return StubHttpMessageHandler.JsonResponse(new { code = 404, msg = "not found" }, HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler);
        var client = new WmsApiClient(http);
        var cfgStore = new InMemoryConfigStore();
        var sessStore = new InMemorySessionStore();
        var mgr = new SessionManager(client, cfgStore, sessStore);

        var session = await mgr.LoginAsync("13800001111", "secret123", rememberUser: true, keepLoggedIn: true);

        Assert.NotNull(seenLoginBody);
        Assert.Contains("\"device_type\":\"windows\"", seenLoginBody);
        Assert.Equal("raw-jwt-token-xyz", seenAuthHeader);
        Assert.DoesNotContain("Bearer", seenAuthHeader!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("张师傅", session.DisplayName);
        Assert.NotNull(sessStore.Stored);
        Assert.Equal("raw-jwt-token-xyz", sessStore.Stored!.Token);
    }

    [Fact]
    public async Task LogoutAlwaysClearsLocalSessionEvenWhenServerIsUnreachable()
    {
        var handler = new StubHttpMessageHandler((_, _) => throw new HttpRequestException("offline"));
        using var http = new HttpClient(handler);
        var client = new WmsApiClient(http);
        var cfgStore = new InMemoryConfigStore();
        var sessStore = new InMemorySessionStore
        {
            Stored = new CachedSession
            {
                Token = "old-token",
                ExpiresAt = DateTimeOffset.UtcNow.AddHours(2).ToUnixTimeSeconds(),
                Mobile = "13800001111",
                ApiBaseUrl = ClientConstants.DefaultApiBaseUrl
            }
        };
        var mgr = new SessionManager(client, cfgStore, sessStore);

        await mgr.LogoutAsync();

        Assert.Null(sessStore.Stored);
        Assert.Null(mgr.CurrentSession);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task Unauthorized401ClearsSessionAndRaisesExpiredEvent()
    {
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == ApiRoutes.AccountProfile)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { name = "测试员" } }));
            }
            if (req.RequestUri!.AbsolutePath == ApiRoutes.AccountMenu)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { menus = Array.Empty<object>(), buttons = Array.Empty<object>() } }));
            }
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 401, msg = "token revoked" }, HttpStatusCode.Unauthorized));
        });

        using var http = new HttpClient(handler);
        var client = new WmsApiClient(http);
        var cfgStore = new InMemoryConfigStore();
        var sessStore = new InMemorySessionStore
        {
            Stored = new CachedSession
            {
                Token = "tok-401",
                ExpiresAt = DateTimeOffset.UtcNow.AddHours(2).ToUnixTimeSeconds(),
                Mobile = "13800001111",
                ApiBaseUrl = ClientConstants.DefaultApiBaseUrl
            }
        };
        var mgr = new SessionManager(client, cfgStore, sessStore);
        var expiredRaised = false;
        mgr.SessionExpired += () => expiredRaised = true;

        var restored = await mgr.TryRestoreAsync();
        Assert.Equal(SessionRestoreStatus.Restored, restored.Status);

        await Assert.ThrowsAsync<ApiBusinessException>(() => client.GetCustomersAsync());
        Assert.True(expiredRaised);
        Assert.Null(sessStore.Stored);
        Assert.Null(mgr.CurrentSession);
    }

    [Fact]
    public async Task FastDepartureNeverAutoRetriesAndRecoversViaReadbackWhenUncertain()
    {
        var writeCalls = 0;
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == ApiRoutes.OutboundFastDeparture)
            {
                writeCalls++;
                throw new HttpRequestException("connection reset after commit");
            }
            if (req.RequestUri!.AbsolutePath == ApiRoutes.OutboundPage)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        total = 1,
                        list = new[] { new { id = "oid1", code = "O-202612-001", status = "已签收" } }
                    }
                }));
            }
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 404, msg = "not found" }));
        });

        using var http = new HttpClient(handler);
        var workflow = new OutboundWorkflowService(new WmsApiClient(http));
        var req = CreateValidFastRequest("O-202612-001");

        var result = await workflow.SubmitFastDepartureWithVerificationAsync(req);

        Assert.Equal(1, writeCalls);
        Assert.Equal(FastDepartureOutcome.RecoveredAfterUncertainResponse, result.Outcome);
        Assert.NotNull(result.VerifiedOrder);
    }

    [Fact]
    public async Task FastDepartureLocksFormWhenBothSubmitAndReadbackAreUncertain()
    {
        var handler = new StubHttpMessageHandler((_, _) => throw new HttpRequestException("network down"));
        using var http = new HttpClient(handler);
        var workflow = new OutboundWorkflowService(new WmsApiClient(http));

        var result = await workflow.SubmitFastDepartureWithVerificationAsync(CreateValidFastRequest("O-202612-002"));

        Assert.Equal(FastDepartureOutcome.UncertainLockRequired, result.Outcome);
    }

    [Fact]
    public void ValidateFastDepartureRejectsInvalidTimeChainAndDuplicateMaterials()
    {
        var now = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.FromHours(8));
        const string d1 = "2026-12-22";
        const string d2 = "2026-12-23";
        const string future = "2026-12-25";

        var reversed = CreateValidFastRequest("O-1");
        reversed.PickingTime = d2;
        reversed.DepartureTime = d2;
        reversed.ReceiptTime = d1;
        Assert.NotNull(OutboundWorkflowService.ValidateFastDepartureRequest(reversed, now));

        var futureReq = CreateValidFastRequest("O-2");
        futureReq.PickingTime = future;
        futureReq.DepartureTime = future;
        futureReq.ReceiptTime = future;
        Assert.NotNull(OutboundWorkflowService.ValidateFastDepartureRequest(futureReq, now));

        var badFormat = CreateValidFastRequest("O-2B");
        badFormat.DepartureTime = "2026-02-30";
        Assert.NotNull(OutboundWorkflowService.ValidateFastDepartureRequest(badFormat, now));

        var dupMat = CreateValidFastRequest("O-3");
        dupMat.DepartureTime = d2;
        dupMat.PickingTime = d2;
        dupMat.ReceiptTime = d2;
        dupMat.Materials.Add(new FastOutboundMaterialRequest { MaterialId = "65f100000000000000000001", Price = 5m, Quantity = 2m });
        Assert.NotNull(OutboundWorkflowService.ValidateFastDepartureRequest(dupMat, now));

        var valid = CreateValidFastRequest("O-4");
        valid.PickingTime = d1;
        valid.DepartureTime = d2;
        valid.ReceiptTime = d2;
        Assert.Null(OutboundWorkflowService.ValidateFastDepartureRequest(valid, now));
    }

    [Fact]
    public async Task GetRecentCustomersSendsExpectedQueryAndDeserializesItems()
    {
        Uri? seenUri = null;
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            seenUri = req.RequestUri;
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
            {
                code = 200,
                msg = "成功",
                data = new[]
                {
                    new
                    {
                        customer_id = "65f000000000000000000001",
                        customer_name = "高频客户A",
                        customer_code = "C00001",
                        default_tax_mode = "tax_included",
                        operating_entity_id = "65f000000000000000000099",
                        operating_entity_name = "正时主公司",
                        operating_entity_short_name = "正时主",
                        order_count = 12,
                        last_created_at = 1766563200
                    }
                }
            }));
        });

        using var http = new HttpClient(handler);
        var client = new WmsApiClient(http);
        client.ConfigureBaseUrl("https://wmsx.example.test");
        client.SetToken("token-abc");

        var list = await client.GetRecentCustomersAsync(days: 5, limit: 5);

        Assert.NotNull(seenUri);
        Assert.Equal(ApiRoutes.OutboundRecentCustomers, seenUri!.AbsolutePath);
        Assert.Contains("days=5", seenUri.Query);
        Assert.Contains("limit=5", seenUri.Query);
        Assert.Single(list);
        Assert.Equal("65f000000000000000000001", list[0].CustomerId);
        Assert.Equal("高频客户A", list[0].CustomerName);
        Assert.Equal("tax_included", list[0].DefaultTaxMode);
        Assert.Equal("正时主", list[0].OperatingEntityShortName);
        Assert.Equal(12, list[0].OrderCount);
        Assert.Equal(1766563200, list[0].LastCreatedAt);
    }

    private static FastOutboundRequest CreateValidFastRequest(string code)
    {
        var today = BeijingTime.FormatDate(BeijingTime.Today);
        return new FastOutboundRequest
        {
            Code = code,
            Type = OutboundTypes.Sale,
            CustomerId = "65f000000000000000000001",
            PickingTime = today,
            DepartureTime = today,
            ReceiptTime = today,
            TaxMode = TaxModes.Included,
            Materials =
            [
                new FastOutboundMaterialRequest
                {
                    MaterialId = "65f100000000000000000001",
                    Price = 12.5m,
                    Quantity = 10m,
                    TaxMode = TaxModes.Included
                }
            ]
        };
    }
}
