using System.Collections.ObjectModel;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Infrastructure.Printing;

namespace ZhengshiWMS.App.Modules.Outbound;

/// <summary>
/// 通用 A4 横向多页报表打印预览 ViewModel（出库报表 / 入库报表共用）。
/// </summary>
public sealed partial class ReportPrintPreviewViewModel : ObservableObject
{
    private readonly SessionManager _sessionManager;
    private readonly IDialogService _dialogs;
    private readonly ReportPrintDocument _document;
    private readonly ReportPrintPlan _plan;

    private IReadOnlyList<PrinterPaperForm> _activeForms = [];
    private byte[]? _activeDevMode;
    private bool _initializing;

    public ObservableCollection<string> Printers { get; } = [];

    [ObservableProperty] private string _selectedPrinter = string.Empty;
    [ObservableProperty] private int _currentPageIndex;
    [ObservableProperty] private BitmapSource? _previewImage;
    [ObservableProperty] private string _pageSummary = string.Empty;
    [ObservableProperty] private string _paperMatchNote = string.Empty;
    [ObservableProperty] private string _statusText = "所见即所得 A4 横向排版预览，确认无误后点击「立即打印」。";
    [ObservableProperty] private bool _isPrinting;
    [ObservableProperty] private bool _hasPrinters;

    public string WindowTitle => $"A4 横向报表打印预览 · {_document.DocumentJobName}";
    public bool CanPreviousPage => !IsPrinting && CurrentPageIndex > 0;
    public bool CanNextPage => !IsPrinting && CurrentPageIndex < _plan.Pages.Count - 1;
    public bool CanPrint => !IsPrinting && HasPrinters;

    public ReportPrintPreviewViewModel(SessionManager sessionManager, IDialogService dialogs, ReportPrintDocument document)
    {
        _sessionManager = sessionManager;
        _dialogs = dialogs;
        _document = document;
        _plan = ReportPrintPlanner.BuildPlan(document);

        _initializing = true;
        var savedPrinter = _sessionManager.Config.ReportPrinterName;
        var (installed, defaultPrinter) = Win32PrinterDriver.ListInstalledPrinters();
        HasPrinters = installed.Count > 0;
        if (HasPrinters)
        {
            foreach (var p in installed) Printers.Add(p);
            SelectedPrinter = installed.FirstOrDefault(p => string.Equals(p, savedPrinter, StringComparison.OrdinalIgnoreCase))
                              ?? installed.FirstOrDefault(p => string.Equals(p, defaultPrinter, StringComparison.OrdinalIgnoreCase))
                              ?? installed[0];
        }
        else
        {
            Printers.Add("（未检测到本机打印机，仅可预览排版）");
            SelectedPrinter = Printers[0];
        }

        _initializing = false;
        RefreshPrinterCapabilities();
        RenderCurrentPage();
    }

    partial void OnSelectedPrinterChanged(string value)
    {
        if (_initializing) return;
        RefreshPrinterCapabilities();
        PersistPrinterPreference();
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
        PersistPrinterPreference();

        var printer = SelectedPrinter;
        var devMode = _activeDevMode;
        IsPrinting = true;
        StatusText = $"正在向「{printer}」发送 {_plan.Pages.Count} 页 A4 横向打印任务……";

        try
        {
            await Task.Run(() => ReportA4LandscapePrintEngine.PrintDirect(_document, printer, _plan, devMode));
            StatusText = $"打印任务已成功提交至「{printer}」（共 {_plan.Pages.Count} 页）。";
        }
        catch (Exception ex)
        {
            StatusText = $"打印失败：{ex.Message}";
            _dialogs.ShowError("打印报表失败", ex.Message);
        }
        finally
        {
            IsPrinting = false;
        }
    }

    private void RefreshPrinterCapabilities()
    {
        if (!HasPrinters)
        {
            _activeForms = [];
            _activeDevMode = null;
            PaperMatchNote = "未检测到已安装的 Windows 打印机，当前处于离线排版预览模式。";
            return;
        }

        _activeForms = Win32PrinterDriver.QueryPrinterPaperForms(SelectedPrinter);
        var matched = ReportPrintPlanner.MatchA4LandscapePaper(_activeForms);
        PaperMatchNote = matched.MatchNote;

        try
        {
            _activeDevMode = Win32PrinterDriver.BuildPrinterDevMode(SelectedPrinter, matched, baseDevMode: null);
        }
        catch (Exception ex)
        {
            _activeDevMode = null;
            PaperMatchNote = $"{matched.MatchNote}（读取驱动配置提示：{ex.Message}）";
        }
    }

    private void RenderCurrentPage()
    {
        var total = _plan.Pages.Count;
        if (total == 0)
        {
            PageSummary = "共 0 页";
            PreviewImage = null;
            return;
        }

        CurrentPageIndex = Math.Clamp(CurrentPageIndex, 0, total - 1);
        PageSummary = _plan.Pages[CurrentPageIndex].SummaryTitle;
        OnPropertyChanged(nameof(CanPreviousPage));
        OnPropertyChanged(nameof(CanNextPage));

        try
        {
            PreviewImage = ReportA4LandscapePrintEngine.RenderPreviewBitmapSource(_document, _plan, CurrentPageIndex, dpi: 140);
        }
        catch (Exception ex)
        {
            PreviewImage = null;
            StatusText = $"渲染预览失败：{ex.Message}";
        }
    }

    private void PersistPrinterPreference()
    {
        try
        {
            if (HasPrinters && !string.IsNullOrWhiteSpace(SelectedPrinter))
            {
                _sessionManager.Config.ReportPrinterName = SelectedPrinter;
                _sessionManager.SaveConfig();
            }
        }
        catch
        {
            // ignore config save errors
        }
    }
}
