using System.Collections.ObjectModel;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Infrastructure.Printing;

namespace ZhengshiWMS.App.ViewModels;

public sealed record PaperPresetOption(string Key, string Label);
public sealed record CopyOption(int Copies, string Label);

public sealed partial class DeliveryPrintPreviewViewModel : ObservableObject
{
    private readonly SessionManager _sessionManager;
    private readonly IDialogService _dialogs;
    private readonly DeliveryPrintDocument _document;

    private IReadOnlyList<PrinterPaperForm> _activeForms = [];
    private byte[]? _activeDevMode;
    private DeliveryPrintPlan _plan;
    private bool _initializing;

    public ObservableCollection<string> Printers { get; } = [];
    public IReadOnlyList<PaperPresetOption> PaperOptions { get; }
    public IReadOnlyList<CopyOption> CopyOptions { get; }

    [ObservableProperty] private string _selectedPrinter = string.Empty;
    [ObservableProperty] private PaperPresetOption _selectedPaper;
    [ObservableProperty] private CopyOption _selectedCopy;
    [ObservableProperty] private int _currentPageIndex;
    [ObservableProperty] private BitmapSource? _previewImage;
    [ObservableProperty] private string _pageSummary = string.Empty;
    [ObservableProperty] private string _paperMatchNote = string.Empty;
    [ObservableProperty] private string _guideText = string.Empty;
    [ObservableProperty] private string _statusText = "所见即所得 1:1 渲染预览，确认无误后点击「直接打印」。";
    [ObservableProperty] private bool _isPrinting;
    [ObservableProperty] private bool _hasPrinters;

    public string WindowTitle => $"A5 送货单打印预览 · {_document.Order.Code}（{_document.Order.CustomerName}）";
    public bool CanPreviousPage => !IsPrinting && CurrentPageIndex > 0;
    public bool CanNextPage => !IsPrinting && CurrentPageIndex < _plan.PhysicalPages.Count - 1;
    public bool CanPrint => !IsPrinting && HasPrinters;

    public DeliveryPrintPreviewViewModel(SessionManager sessionManager, IDialogService dialogs, DeliveryPrintDocument document)
    {
        _sessionManager = sessionManager;
        _dialogs = dialogs;
        _document = document;

        PaperOptions = DeliveryPaperPresets.Order
            .Select(k => new PaperPresetOption(k, DeliveryPaperPresets.Specs[k].ShortLabel))
            .ToList();
        CopyOptions = DeliveryPaperPresets.CopyOptionLabels
            .Select((label, idx) => new CopyOption(idx + 1, label))
            .ToList();

        _initializing = true;
        var saved = _sessionManager.Config.DeliveryPrint;
        var presetKey = DeliveryPaperPresets.NormalizePreset(saved.PaperPreset);
        var copies = DeliveryPaperPresets.NormalizeCopies(saved.Copies);

        _selectedPaper = PaperOptions.FirstOrDefault(p => p.Key == presetKey) ?? PaperOptions[0];
        _selectedCopy = CopyOptions.FirstOrDefault(c => c.Copies == copies) ?? CopyOptions[1];
        _plan = DeliveryPrintPlanner.BuildPlan(_document.Materials, _selectedPaper.Key, _selectedCopy.Copies);

        var (installed, defaultPrinter) = Win32PrinterDriver.ListInstalledPrinters();
        HasPrinters = installed.Count > 0;
        if (HasPrinters)
        {
            foreach (var p in installed) Printers.Add(p);
            SelectedPrinter = installed.FirstOrDefault(p => string.Equals(p, saved.PrinterName, StringComparison.OrdinalIgnoreCase))
                              ?? installed.FirstOrDefault(p => string.Equals(p, defaultPrinter, StringComparison.OrdinalIgnoreCase))
                              ?? installed[0];
        }
        else
        {
            Printers.Add("（未检测到本机打印机，仅可预览排版）");
            SelectedPrinter = Printers[0];
        }

        _initializing = false;
        RefreshPrinterCapabilities(resetCustomDevMode: true);
        RebuildPlanAndPreview();
    }

    partial void OnSelectedPrinterChanged(string value)
    {
        if (_initializing) return;
        RefreshPrinterCapabilities(resetCustomDevMode: true);
        PersistPreferences();
    }

    partial void OnSelectedPaperChanged(PaperPresetOption value)
    {
        if (_initializing) return;
        RefreshDevModeForCurrentPreset(resetCustom: true);
        CurrentPageIndex = 0;
        RebuildPlanAndPreview();
        PersistPreferences();
    }

    partial void OnSelectedCopyChanged(CopyOption value)
    {
        if (_initializing) return;
        CurrentPageIndex = 0;
        RebuildPlanAndPreview();
        PersistPreferences();
    }

    partial void OnIsPrintingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanPreviousPage));
        OnPropertyChanged(nameof(CanNextPage));
        OnPropertyChanged(nameof(CanPrint));
    }

    [RelayCommand]
    private void PreviousPage()
    {
        if (!CanPreviousPage) return;
        CurrentPageIndex--;
        RenderCurrentPage();
    }

    [RelayCommand]
    private void NextPage()
    {
        if (!CanNextPage) return;
        CurrentPageIndex++;
        RenderCurrentPage();
    }

    public void OpenPrinterProperties(IntPtr ownerHwnd)
    {
        if (!HasPrinters || IsPrinting) return;
        try
        {
            var (updated, accepted) = Win32PrinterDriver.OpenPrinterPropertiesDialog(ownerHwnd, SelectedPrinter, _activeDevMode);
            if (!accepted || updated is null) return;
            _activeDevMode = updated;
            var metrics = Win32PrinterDriver.InspectPrinterPageMetrics(SelectedPrinter, _activeDevMode);
            PaperMatchNote = metrics is not null
                ? $"已应用手动打印机属性：{metrics.PaperName}（{metrics.WidthMm:0}×{metrics.HeightMm:0}mm · {(metrics.Landscape ? "横向" : "纵向")}）"
                : "已应用手动打印机驱动属性。";
        }
        catch (Exception ex)
        {
            _dialogs.ShowWarning("无法打开打印机属性", ex.Message);
        }
    }

    [RelayCommand]
    private async Task PrintDirectAsync()
    {
        if (!CanPrint) return;
        PersistPreferences();

        var printer = SelectedPrinter;
        var plan = _plan;
        var devMode = _activeDevMode;

        IsPrinting = true;
        StatusText = $"正在向「{printer}」发送 {plan.PhysicalPages.Count} 页打印任务……";
        try
        {
            await Task.Run(() => DeliveryGdiPrintEngine.PrintDirect(_document, printer, plan, devMode));
            StatusText = $"打印任务已成功提交至「{printer}」（共 {plan.PhysicalPages.Count} 页）。";
        }
        catch (Exception ex)
        {
            StatusText = $"打印失败：{ex.Message}";
            _dialogs.ShowError("打印送货单失败", ex.Message);
        }
        finally
        {
            IsPrinting = false;
        }
    }

    private void RefreshPrinterCapabilities(bool resetCustomDevMode)
    {
        if (!HasPrinters)
        {
            _activeForms = [];
            _activeDevMode = null;
            PaperMatchNote = "未检测到已安装的 Windows 打印机，当前处于离线排版预览模式。";
            return;
        }

        _activeForms = Win32PrinterDriver.QueryPrinterPaperForms(SelectedPrinter);
        RefreshDevModeForCurrentPreset(resetCustomDevMode);
    }

    private void RefreshDevModeForCurrentPreset(bool resetCustom)
    {
        var matched = DeliveryPrintPlanner.MatchPrinterPaper(SelectedPaper.Key, _activeForms);
        PaperMatchNote = matched.MatchNote;

        if (!HasPrinters) return;
        try
        {
            _activeDevMode = Win32PrinterDriver.BuildPrinterDevMode(SelectedPrinter, matched, resetCustom ? null : _activeDevMode);
        }
        catch (Exception ex)
        {
            _activeDevMode = null;
            PaperMatchNote = $"{matched.MatchNote}（读取驱动配置提示：{ex.Message}）";
        }
    }

    private void RebuildPlanAndPreview()
    {
        _plan = DeliveryPrintPlanner.BuildPlan(_document.Materials, SelectedPaper.Key, SelectedCopy.Copies);
        GuideText = _plan.Spec.GuideText;
        RenderCurrentPage();
    }

    private void RenderCurrentPage()
    {
        var total = _plan.PhysicalPages.Count;
        if (total == 0)
        {
            PageSummary = "共 0 页";
            PreviewImage = null;
            return;
        }

        CurrentPageIndex = Math.Clamp(CurrentPageIndex, 0, total - 1);
        PageSummary = _plan.PhysicalPages[CurrentPageIndex].SummaryTitle;
        OnPropertyChanged(nameof(CanPreviousPage));
        OnPropertyChanged(nameof(CanNextPage));

        try
        {
            PreviewImage = DeliveryGdiPrintEngine.RenderPreviewBitmapSource(_document, _plan, CurrentPageIndex, dpi: 150);
        }
        catch (Exception ex)
        {
            PreviewImage = null;
            StatusText = $"渲染预览失败：{ex.Message}";
        }
    }

    private void PersistPreferences()
    {
        try
        {
            if (HasPrinters && !string.IsNullOrWhiteSpace(SelectedPrinter))
            {
                _sessionManager.Config.DeliveryPrint.PrinterName = SelectedPrinter;
            }
            _sessionManager.Config.DeliveryPrint.PaperPreset = SelectedPaper.Key;
            _sessionManager.Config.DeliveryPrint.Copies = SelectedCopy.Copies;
            _sessionManager.SaveConfig();
        }
        catch
        {
            // ignore config save errors during print preview
        }
    }
}
