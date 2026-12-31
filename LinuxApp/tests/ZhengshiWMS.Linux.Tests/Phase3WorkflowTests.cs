using System.Net;
using System.Text;
using Avalonia.Headless.XUnit;
using SkiaSharp;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Modules.Inbound;
using ZhengshiWMS.Linux.Infrastructure.Files;
using ZhengshiWMS.Linux.Infrastructure.Printing;

namespace ZhengshiWMS.Linux.Tests;

internal sealed class StubInboundApiClient : IInboundApiClient
{
    public Func<string, Task<InboundRemovePreview>>? OnPreview { get; set; }
    public Func<string, string, Task>? OnRemove { get; set; }
    public Func<string, Task<IReadOnlyList<InboundReceivedRecord>>>? OnRecords { get; set; }
    public int RemoveCallCount { get; private set; }

    public Task<PaginateData<InboundReceiptItem>> GetInboundReceiptsAsync(InboundReceiptsQuery query, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task<InboundReceiptCreateData> AddInboundReceiptAsync(InboundReceiptAddRequest request, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task UpdateInboundReceiptAsync(InboundReceiptUpdateRequest request, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task<InboundReceiptCreateData> FastAddInboundReceiptAsync(InboundFastRequest request, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task FinanceApproveInboundAsync(InboundFinanceApproveRequest request, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task FinanceRejectInboundAsync(InboundFinanceRejectRequest request, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task<InboundRemovePreview> GetInboundRemovePreviewAsync(string id, CancellationToken ct = default)
        => OnPreview is not null ? OnPreview(id) : throw new NotImplementedException();

    public Task RemoveInboundReceiptAsync(string id, string previewToken, CancellationToken ct = default)
    {
        RemoveCallCount++;
        return OnRemove is not null ? OnRemove(id, previewToken) : Task.CompletedTask;
    }

    public Task<IReadOnlyList<InboundReceivedRecord>> GetInboundReceivedRecordsAsync(string inboundReceiptId, CancellationToken ct = default)
        => OnRecords is not null ? OnRecords(inboundReceiptId) : Task.FromResult<IReadOnlyList<InboundReceivedRecord>>([]);

    public Task ReviseInboundReceiptAsync(InboundReceiptReviseRequest request, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task CorrectInboundReceiptAsync(InboundReceiptCorrectRequest request, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task LockInboundReceiptsAsync(DocumentLockRequest request, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task<IReadOnlyList<InboundPartnerMaterialItem>> GetInboundPartnerMaterialsAsync(string? type, string? supplierId, string? customerId, string? keyword = null, int limit = 60, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task<IReadOnlyList<InboundRecentSupplierItem>> GetInboundRecentSuppliersAsync(int days = 5, int limit = 6, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task<IReadOnlyList<InboundLatestPriceItem>> GetInboundLatestPricesAsync(InboundLatestPricesRequest request, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task<IReadOnlyList<InboundPriceHistoryItem>> GetInboundPriceHistoryAsync(string type, string materialId, string? supplierId, string? customerId, CancellationToken ct = default)
        => throw new NotImplementedException();

    public Task<IReadOnlyList<InboundSummaryRecord>> GetInboundSummaryAsync(InboundSummaryQuery query, CancellationToken ct = default)
        => throw new NotImplementedException();
}

[Collection("AvaloniaHeadless")]
public sealed class Phase3WorkflowTests
{
    [Fact]
    public void InboundReceiptRowVm_EnforcesStrictPriceIsolation_AndMutuallyExclusiveButtons()
    {
        var pendingReceipt = new InboundReceiptItem
        {
            Id = "in-1",
            Code = "RK2026120001",
            Type = InboundTypes.Purchase,
            FinanceStatus = InboundFinanceStatuses.PendingReview,
            SupplierName = "华东精密供应商",
            TotalAmount = 8888.888m,
            CarrierCost = 120m,
            Materials =
            [
                new InboundMaterialItem { Id = "m1", Index = 1, Name = "内六角螺钉", Model = "M8x25", Quantity = 100m, Price = 88.888m, TaxMode = TaxModes.Included }
            ]
        };

        var warehousePerms = new InboundVoucherPermissions(
            CanViewPrice: false, CanEdit: true, CanFinanceApprove: false, CanReviseOrCorrect: false, CanLock: false, CanDelete: false, CanViewRecord: true);

        using var whRow = new InboundReceiptRowVm(pendingReceipt, warehousePerms);
        Assert.False(whRow.CanViewPrice);
        Assert.Equal("—", whRow.TotalAmountCurrencyText);
        Assert.Equal(string.Empty, whRow.ChineseUpperText);
        Assert.Equal(string.Empty, whRow.CostDisplay);
        Assert.Equal(string.Empty, whRow.MaterialRows[0].PriceText);
        Assert.Equal(string.Empty, whRow.MaterialRows[0].SubtotalText);
        Assert.True(whRow.ShowEditButton);
        Assert.False(whRow.ShowFinanceApproveButton);
        Assert.False(whRow.ShowReviseButton);
        Assert.False(whRow.ShowDeleteButton);

        var financePerms = new InboundVoucherPermissions(
            CanViewPrice: true, CanEdit: true, CanFinanceApprove: true, CanReviseOrCorrect: true, CanLock: true, CanDelete: true, CanViewRecord: true);

        using var finPending = new InboundReceiptRowVm(pendingReceipt, financePerms);
        Assert.True(finPending.ShowFinanceApproveButton);
        Assert.False(finPending.ShowReviseButton);
        Assert.False(finPending.ShowCorrectButton);
        Assert.True(finPending.ShowLockButton);
        Assert.False(finPending.ShowUnlockButton);
        Assert.True(finPending.ShowDeleteButton);

        var approvedLegacy = new InboundReceiptItem
        {
            Id = "in-2",
            Code = "RK2026120002",
            Type = InboundTypes.Purchase,
            FinanceStatus = InboundFinanceStatuses.Approved,
            HasLegacyRecords = true,
            LockFlags = ["reconciled"],
            SupplierName = "华东精密供应商",
            TotalAmount = 5000m
        };
        using var finLegacy = new InboundReceiptRowVm(approvedLegacy, financePerms);
        Assert.False(finLegacy.ShowEditButton);
        Assert.False(finLegacy.ShowFinanceApproveButton);
        Assert.False(finLegacy.ShowReviseButton); // 锁定状态下禁用调价
        Assert.False(finLegacy.ShowCorrectButton); // 历史分批旧单禁用原单修正
        Assert.False(finLegacy.ShowLockButton);
        Assert.True(finLegacy.ShowUnlockButton);
        Assert.True(finLegacy.ShowRecordButton);
        Assert.False(finLegacy.ShowDeleteButton); // 锁定与旧分批单禁删
    }

    [Fact]
    public async Task InboundRemoveViewModel_ClearsOneTimePreviewToken_On409AndNetworkErrors()
    {
        var stub = new StubInboundApiClient
        {
            OnPreview = id => Task.FromResult(new InboundRemovePreview
            {
                Id = id,
                Code = "RK2026120009",
                PartnerType = "supplier",
                PartnerName = "华东精密供应商",
                FinanceStatus = InboundFinanceStatuses.Approved,
                Allowed = true,
                PreviewToken = "in-tok-001",
                TransactionCount = 1,
                LedgerImpact = 1200m
            }),
            OnRemove = (_, _) => throw new ApiBusinessException(409, "入库单版本或账务已变化")
        };

        var vm = new InboundRemoveViewModel(stub, "in-9", "RK2026120009");
        await vm.RefreshPreviewAsync();
        Assert.True(vm.CanSubmit);

        await vm.ConfirmRemoveAsync();
        Assert.Null(vm.Preview);
        Assert.False(vm.CanSubmit);
        Assert.Contains("失效", vm.ErrorMessage);
        Assert.Equal(1, stub.RemoveCallCount);

        // 绝不复用已失效令牌
        await vm.ConfirmRemoveAsync();
        Assert.Equal(1, stub.RemoveCallCount);

        // 网络超时同样清空令牌且绝不自动重试
        stub.OnPreview = id => Task.FromResult(new InboundRemovePreview
        {
            Id = id,
            Code = "RK2026120009",
            PartnerType = "customer",
            PartnerName = "退货客户",
            Allowed = true,
            PreviewToken = "in-tok-002"
        });
        stub.OnRemove = (_, _) => throw new HttpRequestException("simulated timeout", null, HttpStatusCode.GatewayTimeout);

        await vm.RefreshPreviewAsync();
        Assert.True(vm.CanSubmit);
        await vm.ConfirmRemoveAsync();
        Assert.Null(vm.Preview);
        Assert.False(vm.CanSubmit);
        Assert.Contains("不会自动重试", vm.ErrorMessage);
        Assert.Equal(2, stub.RemoveCallCount);
    }

    [Theory]
    [InlineData(InboundReportSide.Supplier, true)]
    [InlineData(InboundReportSide.Supplier, false)]
    [InlineData(InboundReportSide.Customer, true)]
    public void InboundReportBuilder_AndSkiaEngine_RenderMultiPageA4Landscape_PdfAndPng(InboundReportSide side, bool canViewPrice)
    {
        var baseRec = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.FromHours(8)).ToUnixTimeSeconds();
        var records = new List<InboundSummaryRecord>();
        for (var i = 0; i < 32; i++)
        {
            var g = i / 4;
            records.Add(new InboundSummaryRecord
            {
                Code = $"RK20261200{(i % 6) + 1:00}",
                Type = side == InboundReportSide.Customer ? InboundTypes.Return : InboundTypes.Purchase,
                PartnerName = side == InboundReportSide.Customer ? "苏州退货客户" : "华东标准件厂",
                OperatingEntityName = "昆山正时精密五金有限公司",
                ReceivingDate = baseRec + (i % 6) * 86400L,
                MaterialId = $"m-{g}",
                Index = i + 1,
                Model = $"GB/T70.1-M{6 + g}x25",
                Name = $"标准紧固件-{g + 1}",
                Specification = "12.9级 发黑",
                Unit = "千件",
                Quantity = 20m + (i % 4) * 5m,
                Price = 65.5m + g * 12m,
                TaxMode = i % 3 == 0 ? TaxModes.Excluded : TaxModes.Included,
                BillableAmount = i % 3 == 0 ? 0m : (20m + (i % 4) * 5m) * (65.5m + g * 12m)
            });
        }

        var snapshot = InboundReportBuilder.Analyze(records);
        var doc = InboundReportBuilder.BuildPrintDocument(
            snapshot,
            side,
            InboundReportViewMode.ByMaterial,
            "昆山正时精密五金有限公司",
            side == InboundReportSide.Customer ? "苏州退货客户" : "华东标准件厂",
            selectedType: null,
            startDate: "2026-12-01",
            endDate: "2026-12-31",
            canViewPrice: canViewPrice);

        var plan = ReportPrintPlanner.BuildPlan(doc);
        Assert.True(plan.Pages.Count >= 2);

        var pdf = SkiaReportPrintEngine.RenderPdfBytes(doc, plan);
        Assert.True(pdf.Length > 4000);
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(pdf, 0, 5));

        var png = SkiaReportPrintEngine.RenderPreviewPng(doc, plan, pageIndex: 0, dpi: 150);
        using var bmp = SKBitmap.Decode(png);
        Assert.NotNull(bmp);
        Assert.InRange(bmp!.Width, 1740, 1770);
        Assert.InRange(bmp.Height, 1230, 1255);
    }

    [AvaloniaFact]
    public void Phase3InboundDialogs_MountCleanlyInHeadless()
    {
        using var http = new HttpClient();
        var apiClient = new WmsApiClient(http);
        var attachmentService = new LinuxAttachmentFileService(apiClient);
        var dialogs = new FakeDialogService();

        var sampleReceipt = new InboundReceiptItem
        {
            Id = "in-headless-1",
            Code = "RK2026120088",
            Type = InboundTypes.Purchase,
            FinanceStatus = InboundFinanceStatuses.PendingReview,
            SupplierId = "sup-1",
            SupplierName = "华东精密供应商",
            OperatingEntityName = "昆山正时精密五金有限公司",
            RevisionNo = 2,
            ReceivingDate = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            Materials =
            [
                new InboundMaterialItem
                {
                    Id = "mat-1",
                    Index = 1,
                    Name = "内六角螺钉",
                    Model = "M8×25",
                    Specification = "12.9级",
                    Unit = "千件",
                    Quantity = 50m,
                    Price = 110.5m,
                    TaxMode = TaxModes.Included
                }
            ]
        };

        // 1. InboundQuickWindow
        var quickWin = new InboundQuickWindow(new InboundQuickViewModel(apiClient, dialogs, sampleReceipt));
        quickWin.Show();
        Assert.True(quickWin.IsVisible);
        quickWin.Close();

        // 2. InboundFastWindow
        var fastWin = new InboundFastWindow(new InboundFastViewModel(apiClient, dialogs, canEditSupplier: true, canEditCustomer: true));
        fastWin.Show();
        Assert.True(fastWin.IsVisible);
        fastWin.Close();

        // 3. InboundFinanceApproveWindow (左图右表)
        var approveWin = new InboundFinanceApproveWindow(new InboundFinanceApproveViewModel(apiClient, attachmentService, dialogs, sampleReceipt, true, true));
        approveWin.Show();
        Assert.True(approveWin.IsVisible);
        approveWin.Close();

        // 4. InboundReviseWindow
        var reviseWin = new InboundReviseWindow(new InboundReviseViewModel(apiClient, dialogs, sampleReceipt));
        reviseWin.Show();
        Assert.True(reviseWin.IsVisible);
        reviseWin.Close();

        // 5. InboundCorrectWindow
        var correctWin = new InboundCorrectWindow(new InboundCorrectViewModel(apiClient, dialogs, sampleReceipt));
        correctWin.Show();
        Assert.True(correctWin.IsVisible);
        correctWin.Close();

        // 6. InboundRecordWindow
        var recordWin = new InboundRecordWindow(new InboundRecordViewModel(new StubInboundApiClient(), sampleReceipt, canViewPrice: true));
        recordWin.Show();
        Assert.True(recordWin.IsVisible);
        recordWin.Close();

        // 7. InboundRemoveWindow
        var removeWin = new InboundRemoveWindow(new InboundRemoveViewModel(new StubInboundApiClient
        {
            OnPreview = _ => Task.FromResult(new InboundRemovePreview { Id = sampleReceipt.Id, Code = sampleReceipt.Code, Allowed = false, BlockReason = "已被锁定" })
        }, sampleReceipt.Id, sampleReceipt.Code));
        removeWin.Show();
        Assert.True(removeWin.IsVisible);
        removeWin.Close();
    }
}
