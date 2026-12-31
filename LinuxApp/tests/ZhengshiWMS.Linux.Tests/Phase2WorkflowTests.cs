using System.Net;
using System.Text;
using Avalonia.Headless.XUnit;
using SkiaSharp;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Modules.Outbound;
using ZhengshiWMS.Linux.App.ViewModels;
using ZhengshiWMS.Linux.App.Views.Dialogs;
using ZhengshiWMS.Linux.Infrastructure.Files;
using ZhengshiWMS.Linux.Infrastructure.Printing;
using ZhengshiWMS.Linux.Infrastructure.Storage;

namespace ZhengshiWMS.Linux.Tests;

internal sealed class StubOutboundApiClient : IOutboundApiClient
{
    public Func<string, Task<OutboundRemovePreview>>? OnPreview { get; set; }
    public Func<string, string, Task>? OnRemove { get; set; }
    public int RemoveCallCount { get; private set; }

    public Task<PaginateData<OutboundOrderItem>> GetOutboundOrdersAsync(OutboundOrdersQuery query, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task<PaginateData<OutboundOrderItem>> GetOutboundOrdersWithMaterialsAsync(OutboundOrdersQuery query, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task<OutboundOrderItem?> FindOutboundByCodeAsync(string code, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task<IReadOnlyList<OutboundOrderMaterial>> GetOutboundMaterialsAsync(string orderCode, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task<IReadOnlyList<OutboundCustomerMaterialItem>> GetCustomerMaterialsAsync(string customerId, string? keyword = null, int limit = 60, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task<IReadOnlyList<OutboundRecentCustomerItem>> GetRecentCustomersAsync(int days = 5, int limit = 5, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task<OutboundDispatchData> DispatchOutboundAsync(OutboundDispatchRequest request, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task UpdateDispatchOutboundAsync(OutboundDispatchUpdateRequest request, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task ReceiptOutboundAsync(OutboundOrderReceiptRequest request, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task FastDepartureOutboundAsync(FastOutboundRequest request, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task FinanceApproveOutboundAsync(OutboundFinanceApproveRequest request, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task FinanceRejectOutboundAsync(OutboundFinanceRejectRequest request, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task ReviseOutboundAsync(OutboundOrderReviseRequest request, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task CorrectOutboundAsync(OutboundOrderCorrectRequest request, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task LockOutboundAsync(DocumentLockRequest request, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task<OutboundRemovePreview> GetOutboundRemovePreviewAsync(string id, CancellationToken ct = default)
        => OnPreview is not null ? OnPreview(id) : throw new NotImplementedException();

    public Task RemoveOutboundAsync(string id, string previewToken, CancellationToken ct = default)
    {
        RemoveCallCount++;
        return OnRemove is not null ? OnRemove(id, previewToken) : Task.CompletedTask;
    }

    public Task<IReadOnlyList<OutboundOrderRecord>> GetOutboundSummaryAsync(OutboundSummaryQuery query, CancellationToken ct = default)
        => throw new NotImplementedException();
}

[Collection("AvaloniaHeadless")]
public sealed class Phase2WorkflowTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SkiaReportPrintEngine_RendersMultiPageA4Landscape_PdfAndPng(bool canViewPrice)
    {
        var doc = SkiaReportPrintEngine.CreateSampleDocument(canViewPrice: canViewPrice, rowCount: 34);
        var plan = ReportPrintPlanner.BuildPlan(doc);

        Assert.True(plan.Pages.Count >= 2, "34 行样本数据应分页至至少 2 页以覆盖跨页 RowSpan 续画");
        Assert.Equal(297d, plan.PageWidthMm);
        Assert.Equal(210d, plan.PageHeightMm);

        var pdfBytes = SkiaReportPrintEngine.RenderPdfBytes(doc, plan);
        Assert.True(pdfBytes.Length > 4000);
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(pdfBytes, 0, 5));

        var pngPage1 = SkiaReportPrintEngine.RenderPreviewPng(doc, plan, pageIndex: 0, dpi: 150);
        var pngPage2 = SkiaReportPrintEngine.RenderPreviewPng(doc, plan, pageIndex: 1, dpi: 150);
        Assert.True(pngPage1.Length > 10000);
        Assert.True(pngPage2.Length > 5000);

        using var bmp = SKBitmap.Decode(pngPage1);
        Assert.NotNull(bmp);
        // 297mm / 25.4 * 150 ≈ 1754px, 210mm / 25.4 * 150 ≈ 1240px
        Assert.InRange(bmp!.Width, 1740, 1770);
        Assert.InRange(bmp.Height, 1230, 1255);
    }

    [Fact]
    public async Task OutboundRemoveViewModel_ClearsOneTimePreviewToken_On409AndNetworkErrors()
    {
        var stub = new StubOutboundApiClient
        {
            OnPreview = id => Task.FromResult(new OutboundRemovePreview
            {
                Id = id,
                Code = "CK20261231001",
                CustomerName = "测试客户",
                Status = OutboundStatuses.Signed,
                Allowed = true,
                PreviewToken = "tok-once-001",
                TransactionCount = 2,
                ReceivableReduction = 500m
            }),
            OnRemove = (_, _) => throw new ApiBusinessException(409, "单据状态冲突")
        };

        var vm = new OutboundRemoveViewModel(stub, "id-1", "CK20261231001");
        await vm.RefreshPreviewAsync();
        Assert.True(vm.CanSubmit);
        Assert.Equal("tok-once-001", vm.Preview?.PreviewToken);

        // 1. 409 冲突必须立即清空一次性 preview_token，并阻止复用提交
        await vm.ConfirmRemoveAsync();
        Assert.Null(vm.Preview);
        Assert.False(vm.CanSubmit);
        Assert.Contains("失效", vm.ErrorMessage);
        Assert.Equal(1, stub.RemoveCallCount);

        // 再次点击提交绝不能发起第二次删除请求
        await vm.ConfirmRemoveAsync();
        Assert.Equal(1, stub.RemoveCallCount);

        // 2. 重新预览获取新令牌，模拟网络异常/超时：同样必须清空令牌且绝不自动重试
        stub.OnPreview = id => Task.FromResult(new OutboundRemovePreview
        {
            Id = id,
            Code = "CK20261231001",
            CustomerName = "测试客户",
            Status = OutboundStatuses.Signed,
            Allowed = true,
            PreviewToken = "tok-once-002"
        });
        stub.OnRemove = (_, _) => throw new HttpRequestException("simulated timeout", null, HttpStatusCode.RequestTimeout);

        await vm.RefreshPreviewAsync();
        Assert.True(vm.CanSubmit);
        await vm.ConfirmRemoveAsync();
        Assert.Null(vm.Preview);
        Assert.False(vm.CanSubmit);
        Assert.Contains("不会自动重试", vm.ErrorMessage);
        Assert.Equal(2, stub.RemoveCallCount);
    }

    [AvaloniaFact]
    public void Phase2FinanceDialogs_AndReportPreview_MountCleanlyInHeadless()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"zhengshi-p2-headless-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            using var http = new HttpClient();
            var apiClient = new WmsApiClient(http);
            var cfgStore = new LinuxJsonAppConfigStore(Path.Combine(tempDir, "cfg.json"));
            var sessStore = new LinuxSessionStore(Path.Combine(tempDir, "sess.dat"), allowSecretService: false);
            var sessionManager = new SessionManager(apiClient, cfgStore, sessStore);
            var attachmentService = new LinuxAttachmentFileService(apiClient);
            var dialogs = new FakeDialogService();

            var sampleOrder = new OutboundOrderItem
            {
                Id = "order-p2-1",
                Code = "CK20261231099",
                Type = OutboundTypes.Sale,
                Status = OutboundStatuses.Signed,
                FinanceStatus = "pending_review",
                CustomerId = "cus-1",
                CustomerName = "苏州精工装备制造有限公司",
                OperatingEntityName = "昆山正时精密五金有限公司",
                RevisionNo = 3,
                DepartureTime = DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeSeconds(),
                ReceiptTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                Materials =
                [
                    new OutboundOrderMaterial
                    {
                        Id = "m1",
                        MaterialId = "mat-01",
                        Index = 1,
                        Name = "内六角螺钉",
                        Model = "M8×25",
                        Specification = "12.9级",
                        Unit = "千件",
                        Quantity = 20m,
                        Price = 128.5m,
                        TaxMode = TaxModes.Included
                    }
                ]
            };

            // 1. TextPromptWindow
            var promptWin = new TextPromptWindow("退回出库单", "请填写退回原因", "例如：实交数量与回单不一致");
            promptWin.Show();
            Assert.True(promptWin.IsVisible);
            promptWin.Close();

            // 2. DocumentLockWindow
            var lockWin = new DocumentLockWindow("出库单", ["order-p2-1"], ["CK20261231099"], isUnlock: false, (_, _) => Task.CompletedTask);
            lockWin.Show();
            Assert.True(lockWin.IsVisible);
            lockWin.Close();

            // 3. OutboundFinanceApproveWindow (左图右表)
            var approveVm = new OutboundFinanceApproveViewModel(apiClient, attachmentService, dialogs, sampleOrder, canEditCustomer: true);
            var approveWin = new OutboundFinanceApproveWindow(approveVm);
            approveWin.Show();
            Assert.True(approveWin.IsVisible);
            approveWin.Close();

            // 4. OutboundReviseWindow
            var reviseVm = new OutboundReviseViewModel(apiClient, dialogs, sampleOrder);
            var reviseWin = new OutboundReviseWindow(reviseVm);
            reviseWin.Show();
            Assert.True(reviseWin.IsVisible);
            reviseWin.Close();

            // 5. OutboundCorrectWindow
            var correctVm = new OutboundCorrectViewModel(apiClient, dialogs, sampleOrder, canEditCustomer: true);
            var correctWin = new OutboundCorrectWindow(correctVm);
            correctWin.Show();
            Assert.True(correctWin.IsVisible);
            correctWin.Close();

            // 6. OutboundRemoveWindow
            var removeVm = new OutboundRemoveViewModel(new StubOutboundApiClient
            {
                OnPreview = _ => Task.FromResult(new OutboundRemovePreview { Id = sampleOrder.Id, Code = sampleOrder.Code, Allowed = false, BlockReason = "已被对账锁锁定" })
            }, sampleOrder.Id, sampleOrder.Code);
            var removeWin = new OutboundRemoveWindow(removeVm);
            removeWin.Show();
            Assert.True(removeWin.IsVisible);
            removeWin.Close();

            // 7. ReportPrintPreviewWindow (A4 横版多页预览)
            var rptDoc = SkiaReportPrintEngine.CreateSampleDocument(canViewPrice: true, rowCount: 34);
            using var rptPreviewVm = new ReportPrintPreviewViewModel(rptDoc, sessionManager, dialogs);
            var rptPreviewWin = new ReportPrintPreviewWindow(rptPreviewVm);
            rptPreviewWin.Show();
            Assert.True(rptPreviewWin.IsVisible);
            Assert.True(rptPreviewVm.CanGoNext);
            Assert.NotNull(rptPreviewVm.PreviewBitmap);
            rptPreviewVm.NextPageCommand.Execute(null);
            Assert.True(rptPreviewVm.CanGoPrev);
            Assert.NotNull(rptPreviewVm.PreviewBitmap);
            rptPreviewWin.Close();
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
