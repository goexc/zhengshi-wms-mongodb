using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Core.Storage;
using ZhengshiWMS.Linux.Infrastructure.Configuration;
using ZhengshiWMS.Linux.Infrastructure.Printing;
using ZhengshiWMS.Linux.Infrastructure.Storage;
using ZhengshiWMS.Linux.Infrastructure.SystemInfo;

namespace ZhengshiWMS.Linux.App.ViewModels;

public sealed record PaperPresetOption(string Key, string Label);

public partial class Phase0DiagnosticsViewModel : ObservableObject
{
    private readonly HttpClient _httpClient;
    private readonly LinuxSessionStore _sessionStore;
    private readonly IExcelReportExporter _excelExporter;
    private readonly IRedactedLogger _logger;
    private readonly DeliveryPrintDocument _sampleDoc;

    [ObservableProperty] private string _osInfo;
    [ObservableProperty] private string _sessionSummary;
    [ObservableProperty] private string _backendSummary;
    [ObservableProperty] private string _traySummary;
    [ObservableProperty] private string _sessionStoreSummary;
    [ObservableProperty] private string _inputMethodSummary;
    [ObservableProperty] private string _fontSummary;
    [ObservableProperty] private string _cupsSummary;

    [ObservableProperty] private string _apiStatusText = "尚未检测（点击下方按钮测试线上 /healthz）";
    [ObservableProperty] private string _actionFeedback = "就绪：可测试 IBus 中文输入、扫码枪回车、切换纸型预览、导出 PDF/Excel 或 CUPS 直打。";

    [ObservableProperty] private string _chineseInputText = "正时精密五金 · 中文输入法 (IBus) 测试";
    [ObservableProperty] private string _scanInputText = string.Empty;
    [ObservableProperty] private string _lastScanResult = "等待扫码枪输入（回车触发查单）…";

    [ObservableProperty] private PaperPresetOption _selectedPreset;
    [ObservableProperty] private string? _selectedPrinter;
    [ObservableProperty] private Bitmap? _previewImage;
    [ObservableProperty] private string _previewCaption = string.Empty;

    public ObservableCollection<PaperPresetOption> PaperPresets { get; } = [];
    public ObservableCollection<string> InstalledPrinters { get; } = [];

    public string AppTitle => $"正时 WMS Linux 客户端 · Phase 0 真机验收台（v{LinuxClientConstants.AppVersion}）";

    public Phase0DiagnosticsViewModel(
        LinuxEnvironmentSnapshot env,
        DisplayBackendDecision activeBackend,
        HttpClient httpClient,
        LinuxSessionStore sessionStore,
        IExcelReportExporter excelExporter,
        IRedactedLogger logger)
    {
        _httpClient = httpClient;
        _sessionStore = sessionStore;
        _excelExporter = excelExporter;
        _logger = logger;
        _sampleDoc = SkiaDeliveryPrintEngine.CreateSampleDocument();

        _osInfo = $"{env.OsPrettyName} | {env.Architecture}";
        _sessionSummary = $"Session={env.SessionType} | Desktop={env.CurrentDesktop} | Wayland={env.WaylandDisplay} | X11={env.X11Display}";
        _backendSummary = $"当前后端：{activeBackend.Selected}（{activeBackend.Reason}）";
        _traySummary = env.HasStatusNotifierWatcher
            ? "已检测到 org.kde.StatusNotifierWatcher（支持点击 × 收起到托盘）"
            : "未检测到系统托盘宿主（安全降级：点击 × 直接关闭窗口，防程序隐身）";
        _sessionStoreSummary = _sessionStore.StorageBackendName;
        _inputMethodSummary = env.InputMethodSummary;
        _fontSummary = $"SkiaSharp 解析中文字体：{env.ResolvedCjkFontFamily}";
        _cupsSummary = env.CupsAvailable
            ? (env.InstalledPrinters.Count > 0
                ? $"CUPS 已就绪（{env.InstalledPrinters.Count} 台打印机，默认：{(string.IsNullOrEmpty(env.DefaultPrinter) ? "无" : env.DefaultPrinter)}）"
                : "CUPS 可用，当前暂无打印机队列（可先导出 PDF 验证）")
            : "未安装 CUPS 客户端（支持 1:1 导出 PDF 验证；直打需安装 cups）";

        foreach (var key in DeliveryPaperPresets.Order)
        {
            var spec = DeliveryPaperPresets.Specs[key];
            PaperPresets.Add(new PaperPresetOption(key, spec.ShortLabel));
        }
        _selectedPreset = PaperPresets[0];

        foreach (var p in env.InstalledPrinters)
        {
            InstalledPrinters.Add(p);
        }
        _selectedPrinter = string.IsNullOrEmpty(env.DefaultPrinter)
            ? InstalledPrinters.FirstOrDefault()
            : env.DefaultPrinter;

        RefreshPreview();
    }

    partial void OnSelectedPresetChanged(PaperPresetOption value)
    {
        RefreshPreview();
    }

    [RelayCommand]
    private void RefreshPreview()
    {
        try
        {
            var presetKey = SelectedPreset?.Key ?? DeliveryPaperPresets.A5LandscapeA5R;
            var plan = DeliveryPrintPlanner.BuildPlan(_sampleDoc.Materials, presetKey, copies: 2);
            var png = SkiaDeliveryPrintEngine.RenderPreviewPng(_sampleDoc, plan, pageIndex: 0, dpi: 150);

            var old = PreviewImage;
            using var ms = new MemoryStream(png);
            PreviewImage = new Bitmap(ms);
            old?.Dispose();

            PreviewCaption = $"{plan.Spec.Label} — {plan.PhysicalPages[0].SummaryTitle}（共 {plan.PhysicalPages.Count} 页）";
        }
        catch (Exception ex)
        {
            ActionFeedback = $"渲染预览失败：{ex.Message}";
            _logger.Error("Phase 0 渲染送货单预览失败", ex);
        }
    }

    [RelayCommand]
    private async Task CheckApiHealthAsync()
    {
        var apiBase = (Environment.GetEnvironmentVariable(ClientConstants.ApiBaseUrlEnv) ?? ClientConstants.DefaultApiBaseUrl).TrimEnd('/');
        ApiStatusText = $"正在连接 {apiBase}/healthz …";
        try
        {
            var sw = Stopwatch.StartNew();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var resp = await _httpClient.GetAsync($"{apiBase}/healthz", cts.Token);
            var body = await resp.Content.ReadAsStringAsync(cts.Token);
            sw.Stop();
            ApiStatusText = $"HTTP {(int)resp.StatusCode} ({sw.ElapsedMilliseconds} ms) — {body.Trim()}";
            ActionFeedback = "线上 API 连通性验证通过。";
        }
        catch (Exception ex)
        {
            ApiStatusText = $"连接失败：{ex.Message}";
            ActionFeedback = $"API 探测异常：{ex.Message}";
        }
    }

    [RelayCommand]
    private void TriggerScanLookup()
    {
        var code = (ScanInputText ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(code))
        {
            LastScanResult = "扫码内容为空，请扫描二维码或输入单号后按回车。";
            return;
        }
        LastScanResult = $"[{DateTime.Now:HH:mm:ss}] 已捕获扫码单号：{code}（长度 {code.Length}）";
        ActionFeedback = $"USB 扫码回车捕获成功：{code}";
    }

    [RelayCommand]
    private void ExportSamplePdf()
    {
        try
        {
            var presetKey = SelectedPreset?.Key ?? DeliveryPaperPresets.A5LandscapeA5R;
            var plan = DeliveryPrintPlanner.BuildPlan(_sampleDoc.Materials, presetKey, copies: 2);
            var outDir = Path.Combine(LinuxAtomicFileStore.GetUserCacheDirectory(), "exports");
            Directory.CreateDirectory(outDir);
            var filePath = Path.Combine(outDir, $"delivery-{presetKey}-{DateTime.Now:yyyyMMdd-HHmmss}.pdf");
            SkiaDeliveryPrintEngine.ExportPdf(filePath, _sampleDoc, plan);
            ActionFeedback = $"已导出矢量 PDF（{new FileInfo(filePath).Length} 字节）：{filePath}";
        }
        catch (Exception ex)
        {
            ActionFeedback = $"导出 PDF 失败：{ex.Message}";
        }
    }

    [RelayCommand]
    private void ExportSampleExcel()
    {
        try
        {
            var outDir = Path.Combine(LinuxAtomicFileStore.GetUserCacheDirectory(), "exports");
            Directory.CreateDirectory(outDir);
            var filePath = Path.Combine(outDir, $"wms-report-{DateTime.Now:yyyyMMdd-HHmmss}.xlsx");
            _excelExporter.ExportWorkbook(filePath,
            [
                new ExcelTableSheet(
                    SheetName: "出库明细样表",
                    TitleBanner: "正时 WMS Linux 客户端报表导出测试",
                    SubtitleBanner: $"导出时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}",
                    Headers: ["序号", "物料名称", "型号", "规格", "单位", "发货数量"],
                    Rows: _sampleDoc.Materials.Select((m, i) => (IReadOnlyList<object?>)[i + 1, m.Name, m.Model, m.Specification, m.Unit, m.Quantity]).ToList())
            ]);
            ActionFeedback = $"已导出 Excel（{new FileInfo(filePath).Length} 字节）：{filePath}";
        }
        catch (Exception ex)
        {
            ActionFeedback = $"导出 Excel 失败：{ex.Message}";
        }
    }

    [RelayCommand]
    private void PrintDirectViaCups()
    {
        if (string.IsNullOrWhiteSpace(SelectedPrinter))
        {
            ActionFeedback = "未检测到可用 CUPS 打印机，请先安装配置 CUPS 或使用「导出矢量 PDF」。";
            return;
        }
        try
        {
            var presetKey = SelectedPreset?.Key ?? DeliveryPaperPresets.A5LandscapeA5R;
            var plan = DeliveryPrintPlanner.BuildPlan(_sampleDoc.Materials, presetKey, copies: 1);
            var result = CupsPrinterDriver.PrintDeliveryDirect(_sampleDoc, SelectedPrinter, plan);
            ActionFeedback = $"CUPS 打印已提交：{result}";
        }
        catch (Exception ex)
        {
            ActionFeedback = $"CUPS 打印失败：{ex.Message}";
        }
    }
}
