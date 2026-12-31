using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Linux.Infrastructure.Configuration;
using ZhengshiWMS.Linux.Infrastructure.Export;
using ZhengshiWMS.Linux.Infrastructure.Printing;
using ZhengshiWMS.Linux.Infrastructure.Process;
using ZhengshiWMS.Linux.Infrastructure.Storage;
using ZhengshiWMS.Linux.Infrastructure.SystemInfo;

namespace ZhengshiWMS.Linux.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Any(a => string.Equals(a, "--self-test", StringComparison.OrdinalIgnoreCase)))
        {
            var outDir = ParseArgValue(args, "--out-dir")
                         ?? Path.Combine(Path.GetTempPath(), "zhengshi-wms-p0-selftest");
            return RunSelfTestAsync(outDir).GetAwaiter().GetResult();
        }

        var backendOverride = ParseArgValue(args, "--backend");
        var diagnosticsMode = args.Any(a => string.Equals(a, "--diagnostics", StringComparison.OrdinalIgnoreCase));
        var smokeSecondsRaw = ParseArgValue(args, "--smoke-seconds");
        int? smokeSeconds = int.TryParse(smokeSecondsRaw, out var sec) && sec > 0 ? sec : null;
        var screenshotPath = ParseArgValue(args, "--screenshot");

        var decision = LinuxDesktopEnvironment.ResolveDisplayBackend(
            explicitOverride: backendOverride,
            isLinux: OperatingSystem.IsLinux());

        App.LaunchOptions = new AppLaunchOptions(decision, diagnosticsMode, smokeSeconds, screenshotPath);
        BuildAvaloniaApp(decision).StartWithClassicDesktopLifetime(args);
        return 0;
    }

    // Avalonia 设计器与 Headless 测试约定入口
    public static AppBuilder BuildAvaloniaApp()
        => BuildAvaloniaApp(LinuxDesktopEnvironment.ResolveDisplayBackend(isLinux: OperatingSystem.IsLinux()));

    public static AppBuilder BuildAvaloniaApp(DisplayBackendDecision decision)
    {
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();

        if (OperatingSystem.IsLinux())
        {
            if (decision.Selected == DisplayBackendChoice.Wayland)
            {
                builder = builder.UseWayland();
            }
            else
            {
                builder = builder.With(new X11PlatformOptions
                {
                    EnableIme = true,
                    EnableMultiTouch = true
                });
            }
        }

        return builder;
    }

    private static async Task<int> RunSelfTestAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var checks = new List<(string Name, bool Passed, string Detail)>();

        Console.WriteLine("============================================================");
        Console.WriteLine($"正时 WMS Linux 原生客户端全模块自动化体检 v{LinuxClientConstants.AppVersion}");
        Console.WriteLine("============================================================");

        // 1. 环境探测
        var env = LinuxDesktopEnvironment.Probe();
        checks.Add(("OS & Arch", true, $"{env.OsPrettyName} ({env.Architecture})"));
        checks.Add(("Display Backend Decision", true, $"{env.BackendDecision.Selected} — {env.BackendDecision.Reason}"));
        checks.Add(("Tray Watcher (StatusNotifierWatcher)", true, env.HasStatusNotifierWatcher ? "已检测到托盘宿主（支持收起到托盘）" : "未检测到托盘宿主（已启用安全关闭降级）"));
        checks.Add(("CJK Font (SkiaSharp/Fontconfig)", !string.IsNullOrWhiteSpace(env.ResolvedCjkFontFamily), $"解析中文字体：{env.ResolvedCjkFontFamily}"));
        checks.Add(("CUPS Printer Discovery", true, env.CupsAvailable ? $"可用，发现 {env.InstalledPrinters.Count} 台打印机（默认：{(string.IsNullOrEmpty(env.DefaultPrinter) ? "无" : env.DefaultPrinter)}）" : "未安装 cups/lpstat（支持 PDF 导出）"));

        // 2. A5R (210x148mm) PDF & PNG 渲染测试
        try
        {
            var doc = SkiaDeliveryPrintEngine.CreateSampleDocument();
            var plan = DeliveryPrintPlanner.BuildPlan(doc.Materials, DeliveryPaperPresets.A5LandscapeA5R, copies: 2);
            var pdfPath = Path.Combine(outDir, "sample-a5r-delivery.pdf");
            var pngPath = Path.Combine(outDir, "sample-a5r-preview.png");
            SkiaDeliveryPrintEngine.ExportPdf(pdfPath, doc, plan);
            var png = SkiaDeliveryPrintEngine.RenderPreviewPng(doc, plan, pageIndex: 0, dpi: 150);
            await File.WriteAllBytesAsync(pngPath, png);

            var pdfLen = new FileInfo(pdfPath).Length;
            checks.Add(("SkiaSharp A5R PDF & PNG", pdfLen > 2000 && png.Length > 5000, $"PDF={pdfLen} bytes ({pdfPath}), PNG={png.Length} bytes ({pngPath})"));
        }
        catch (Exception ex)
        {
            checks.Add(("SkiaSharp A5R PDF & PNG", false, ex.Message));
        }

        // 2b. A4 横向 (297x210mm) 多页报表 PDF & PNG 渲染测试
        try
        {
            var rptDoc = SkiaReportPrintEngine.CreateSampleDocument(canViewPrice: true, rowCount: 34);
            var rptPlan = ReportPrintPlanner.BuildPlan(rptDoc);
            var rptPdfPath = Path.Combine(outDir, "sample-a4-report.pdf");
            var rptPngPath = Path.Combine(outDir, "sample-a4-report-p1.png");
            var rptPng2Path = Path.Combine(outDir, "sample-a4-report-p2.png");
            SkiaReportPrintEngine.ExportPdf(rptPdfPath, rptDoc, rptPlan);
            var rptPng = SkiaReportPrintEngine.RenderPreviewPng(rptDoc, rptPlan, pageIndex: 0, dpi: 150);
            await File.WriteAllBytesAsync(rptPngPath, rptPng);
            if (rptPlan.Pages.Count >= 2)
            {
                var rptPng2 = SkiaReportPrintEngine.RenderPreviewPng(rptDoc, rptPlan, pageIndex: 1, dpi: 150);
                await File.WriteAllBytesAsync(rptPng2Path, rptPng2);
            }

            var rptPdfLen = new FileInfo(rptPdfPath).Length;
            checks.Add(("SkiaSharp A4 Landscape Report PDF & PNG", rptPlan.Pages.Count >= 2 && rptPdfLen > 4000 && rptPng.Length > 10000,
                $"Pages={rptPlan.Pages.Count}, PDF={rptPdfLen} bytes ({rptPdfPath}), PNG={rptPng.Length} bytes ({rptPngPath})"));
        }
        catch (Exception ex)
        {
            checks.Add(("SkiaSharp A4 Landscape Report PDF & PNG", false, ex.Message));
        }

        // 3. 加密会话存储往返 + 0600 权限校验
        try
        {
            var sessPath = Path.Combine(outDir, "selftest-session.dat");
            var store = new LinuxSessionStore(sessPath, allowSecretService: false);
            var sample = new CachedSession
            {
                ApiBaseUrl = ClientConstants.DefaultApiBaseUrl,
                Token = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMDAxIn0.selftest-sig",
                Mobile = "13800138000",
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(7).ToUnixTimeSeconds()
            };
            store.Save(sample);
            var loaded = store.Load();
            var modeOk = true;
            var modeText = "Windows";
            if (!OperatingSystem.IsWindows())
            {
                var mode = File.GetUnixFileMode(sessPath);
                modeText = Convert.ToString((int)mode, 8).PadLeft(4, '0');
                modeOk = mode == (UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            var ok = loaded is not null && loaded.Token == sample.Token && modeOk;
            store.Delete();
            checks.Add(("Session AES-256-GCM + 0600", ok, $"backend={store.StorageBackendName}, mode={modeText}"));
        }
        catch (Exception ex)
        {
            checks.Add(("Session AES-256-GCM + 0600", false, ex.Message));
        }

        // 4. 单实例锁 + Unix Domain Socket 唤醒
        try
        {
            var rtDir = Path.Combine(outDir, "single-instance-rt");
            using var primary = LinuxSingleInstanceGuard.Acquire(rtDir);
            var activated = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            primary.ActivateRequested += () => activated.TrySetResult(true);

            using var secondary = LinuxSingleInstanceGuard.Acquire(rtDir);
            var signaled = !secondary.IsPrimary && secondary.TrySignalPrimary(1500);
            var received = signaled && await Task.WhenAny(activated.Task, Task.Delay(1500)) == activated.Task;
            checks.Add(("SingleInstance Lock + UnixSocket", primary.IsPrimary && !secondary.IsPrimary && received, $"socket={primary.SocketPath}"));
        }
        catch (Exception ex)
        {
            checks.Add(("SingleInstance Lock + UnixSocket", false, ex.Message));
        }

        // 5. ClosedXML Excel 导出验证
        try
        {
            var xlsxPath = Path.Combine(outDir, "selftest-report.xlsx");
            var exporter = new LinuxExcelReportExporter();
            exporter.ExportWorkbook(xlsxPath,
            [
                new ExcelTableSheet(
                    SheetName: "出库测试",
                    TitleBanner: "正时 WMS Linux Phase 0 导出测试",
                    SubtitleBanner: "AlmaLinux 10 跨平台 ClosedXML 验证",
                    Headers: ["单号", "物料名称", "规格", "数量"],
                    Rows:
                    [
                        ["CK20261231001", "内六角螺钉", "M8×25 12.9级", 500m],
                        ["CK20261231001", "304平垫圈", "Φ8.4×16×1.6", 1000m]
                    ])
            ]);
            var len = new FileInfo(xlsxPath).Length;
            checks.Add(("ClosedXML Excel Export", len > 2000, $"XLSX={len} bytes ({xlsxPath})"));
        }
        catch (Exception ex)
        {
            checks.Add(("ClosedXML Excel Export", false, ex.Message));
        }

        // 6. 线上 API /healthz 连通性
        try
        {
            var apiBase = (Environment.GetEnvironmentVariable(ClientConstants.ApiBaseUrlEnv) ?? ClientConstants.DefaultApiBaseUrl).TrimEnd('/');
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            var sw = Stopwatch.StartNew();
            var resp = await http.GetAsync($"{apiBase}/healthz");
            var body = await resp.Content.ReadAsStringAsync();
            sw.Stop();
            var alive = resp.IsSuccessStatusCode && body.Contains("alive", StringComparison.OrdinalIgnoreCase);
            checks.Add(("API /healthz Reachability", alive, $"HTTP {(int)resp.StatusCode} ({sw.ElapsedMilliseconds}ms) {body.Trim()}"));
        }
        catch (Exception ex)
        {
            checks.Add(("API /healthz Reachability", false, ex.Message));
        }

        var failed = 0;
        foreach (var (name, passed, detail) in checks)
        {
            Console.WriteLine($"[{(passed ? "PASS" : "FAIL")}] {name}: {detail}");
            if (!passed) failed++;
        }

        var summaryPath = Path.Combine(outDir, "selftest-summary.json");
        var json = JsonSerializer.Serialize(new
        {
            version = LinuxClientConstants.AppVersion,
            failed,
            passed = checks.Count - failed,
            checks = checks.Select(c => new { name = c.Name, passed = c.Passed, detail = c.Detail })
        }, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(summaryPath, json);

        Console.WriteLine("------------------------------------------------------------");
        Console.WriteLine($"体检结果：{checks.Count - failed}/{checks.Count} 通过（报告：{summaryPath}）");
        return failed == 0 ? 0 : 1;
    }

    private static string? ParseArgValue(string[] args, string flag)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                return args[i + 1];
            }
            if (args[i].StartsWith(flag + "=", StringComparison.OrdinalIgnoreCase))
            {
                return args[i][(flag.Length + 1)..];
            }
        }
        return null;
    }
}
