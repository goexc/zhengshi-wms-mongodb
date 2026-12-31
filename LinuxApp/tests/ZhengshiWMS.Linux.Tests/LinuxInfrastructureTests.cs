using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Linux.Infrastructure.Diagnostics;
using ZhengshiWMS.Linux.Infrastructure.Export;
using ZhengshiWMS.Linux.Infrastructure.Printing;
using ZhengshiWMS.Linux.Infrastructure.Process;
using ZhengshiWMS.Linux.Infrastructure.Storage;
using ZhengshiWMS.Linux.Infrastructure.SystemInfo;

namespace ZhengshiWMS.Linux.Tests;

public sealed class LinuxInfrastructureTests : IDisposable
{
    private readonly string _tempDir;

    public LinuxInfrastructureTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"zhengshi-linux-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // 忽略临时目录清理异常
        }
    }

    [Fact]
    public void SessionStore_RoundTrip_And_CorruptPrimary_RecoversFromBackup()
    {
        var path = Path.Combine(_tempDir, "session.dat");
        var store = new LinuxSessionStore(path, allowSecretService: false);

        var session1 = new CachedSession
        {
            ApiBaseUrl = ClientConstants.DefaultApiBaseUrl,
            Token = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.token-v1",
            Mobile = "13800138000",
            ExpiresAt = 1800000000
        };
        store.Save(session1);

        var session2 = new CachedSession
        {
            ApiBaseUrl = ClientConstants.DefaultApiBaseUrl,
            Token = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIyIn0.token-v2",
            Mobile = "13800138001",
            ExpiresAt = 1800000100
        };
        store.Save(session2);

        var loaded = store.Load();
        Assert.NotNull(loaded);
        Assert.Equal(session2.Token, loaded!.Token);
        Assert.Equal("13800138001", loaded.Mobile);

        // 破坏主文件，应自动从 .bak（session1）自愈恢复
        File.WriteAllBytes(path, [0x01, 0x02, 0x03, 0x04, 0x05]);
        var recovered = store.Load();
        Assert.NotNull(recovered);
        Assert.Equal(session1.Token, recovered!.Token);

        store.Delete();
        Assert.Null(store.Load());
    }

    [Fact]
    public async Task SingleInstanceGuard_BlocksSecondInstance_AndSignalsPrimary()
    {
        var rtDir = Path.Combine(_tempDir, "rt");
        using var primary = LinuxSingleInstanceGuard.Acquire(rtDir);
        Assert.True(primary.IsPrimary);

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        primary.ActivateRequested += () => tcs.TrySetResult(true);

        using var secondary = LinuxSingleInstanceGuard.Acquire(rtDir);
        Assert.False(secondary.IsPrimary);
        Assert.True(secondary.TrySignalPrimary(1500));

        var completed = await Task.WhenAny(tcs.Task, Task.Delay(2000, TestContext.Current.CancellationToken));
        Assert.Same(tcs.Task, completed);
        Assert.True(await tcs.Task);
    }

    [Fact]
    public void RedactedLogger_MasksSensitiveFieldsAndJwt()
    {
        var raw = "login failed password=MySecret123 bearer eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTYifQ.signature123456";
        var redacted = LinuxRedactedLogger.Redact(raw);
        Assert.DoesNotContain("MySecret123", redacted);
        Assert.DoesNotContain("signature123456", redacted);
        Assert.Contains("password=[REDACTED]", redacted);
        Assert.Contains("[REDACTED_JWT]", redacted);
    }

    [Fact]
    public void DisplayBackendResolver_HandlesWaylandFirstAndX11Override()
    {
        var autoWayland = LinuxDesktopEnvironment.ResolveDisplayBackend(
            explicitOverride: null,
            waylandDisplay: "wayland-1",
            x11Display: ":1",
            xdgRuntimeDir: null,
            isLinux: true);
        Assert.Equal(DisplayBackendChoice.Wayland, autoWayland.Selected);

        var forceX11 = LinuxDesktopEnvironment.ResolveDisplayBackend(
            explicitOverride: "x11",
            waylandDisplay: "wayland-1",
            x11Display: ":1",
            xdgRuntimeDir: null,
            isLinux: true);
        Assert.Equal(DisplayBackendChoice.X11, forceX11.Selected);

        var x11Only = LinuxDesktopEnvironment.ResolveDisplayBackend(
            explicitOverride: null,
            waylandDisplay: "",
            x11Display: ":0",
            xdgRuntimeDir: null,
            isLinux: true);
        Assert.Equal(DisplayBackendChoice.X11, x11Only.Selected);
    }

    [Fact]
    public void CupsPrinterDriver_ParsesOutput_AndBuildsA5RLpArguments()
    {
        var printers = CupsPrinterDriver.ParseLpstatPrinters("Xiaomi_K200\nHP_LaserJet_Pro accepting requests\n");
        Assert.Equal(["Xiaomi_K200", "HP_LaserJet_Pro"], printers);

        var def = CupsPrinterDriver.ParseLpstatDefaultPrinter("system default destination: Xiaomi_K200\n");
        Assert.Equal("Xiaomi_K200", def);

        var sizes = CupsPrinterDriver.ParseLpoptionsPageSizes("PageSize/Media Size: Letter *A4 A5 A5Rotated Custom.WIDTHxHEIGHT\n");
        Assert.Contains("A5Rotated", sizes);

        var jobMatched = CupsPrinterDriver.BuildDeliveryPrintJob("Xiaomi_K200", DeliveryPaperPresets.A5LandscapeA5R, "送货单-CK001", sizes);
        Assert.Equal("A5Rotated", jobMatched.MediaOption);
        Assert.False(jobMatched.RotatePdf90Cw);

        var jobCustom = CupsPrinterDriver.BuildDeliveryPrintJob("Generic_Laser", DeliveryPaperPresets.A5LandscapeA5R, "送货单-CK001", ["A4", "A5"]);
        Assert.Equal("Custom.210x148mm", jobCustom.MediaOption);
        var args = CupsPrinterDriver.BuildLpArguments(jobCustom, "/tmp/test.pdf");
        Assert.Contains("media=Custom.210x148mm", args);
        Assert.Contains("print-scaling=none", args);
        Assert.Equal("/tmp/test.pdf", args[^1]);

        var jobRot = CupsPrinterDriver.BuildDeliveryPrintJob("Generic_Laser", DeliveryPaperPresets.A5LandscapeRotated, "送货单-CK001", ["A5"]);
        Assert.True(jobRot.RotatePdf90Cw);
        Assert.Equal("iso_a5_148x210mm", jobRot.MediaOption);
    }

    [Fact]
    public void ExcelExporter_CreatesValidXlsxAndUtf8BomCsv()
    {
        var exporter = new LinuxExcelReportExporter();
        var xlsxPath = Path.Combine(_tempDir, "report.xlsx");
        exporter.ExportWorkbook(xlsxPath,
        [
            new ExcelTableSheet(
                SheetName: "出库报表",
                TitleBanner: "正时 WMS 报表",
                SubtitleBanner: "2026-12-31",
                Headers: ["单号", "客户", "数量", "金额"],
                Rows: [["CK001", "示例客户", 120m, 3456.789m]],
                ColumnNumberFormats: [null, null, "0.###", "#,##0.000"])
        ]);
        Assert.True(File.Exists(xlsxPath));
        Assert.True(new FileInfo(xlsxPath).Length > 2000);

        var csvPath = Path.Combine(_tempDir, "report.csv");
        exporter.ExportCsvUtf8Bom(csvPath, ["名称", "公式测试"], [["螺钉", "=CMD|test"]]);
        var bytes = File.ReadAllBytes(csvPath);
        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);
        var text = File.ReadAllText(csvPath);
        Assert.Contains("'=CMD|test", text);
    }
}
