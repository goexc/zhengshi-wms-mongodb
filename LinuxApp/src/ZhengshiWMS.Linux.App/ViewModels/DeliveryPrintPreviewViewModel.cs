using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Services;
using ZhengshiWMS.Linux.Infrastructure.Printing;

namespace ZhengshiWMS.Linux.App.ViewModels;

public sealed record DeliveryCopyOption(int Copies, string Label);

public sealed partial class DeliveryPrintPreviewViewModel : ObservableObject, IDisposable
{
    private readonly DeliveryPrintDocument _document;
    private readonly SessionManager _sessionManager;
    private readonly ILinuxDialogService _dialogs;

    private DeliveryPrintPlan _plan;

    [ObservableProperty] private PaperPresetOption _selectedPreset;
    [ObservableProperty] private DeliveryCopyOption _selectedCopies;
    [ObservableProperty] private string? _selectedPrinter;
    [ObservableProperty] private int _currentPageIndex;
    [ObservableProperty] private Bitmap? _previewBitmap;
    [ObservableProperty] private string _pageSummary = string.Empty;
    [ObservableProperty] private string _paperGuide = string.Empty;
    [ObservableProperty] private string _printerStatus = string.Empty;
    [ObservableProperty] private string _statusMessage = "1:1 预览已就绪，可直接点击「CUPS 直接打印」或「导出矢量 PDF」。";
    [ObservableProperty] private bool _isBusy;

    public ObservableCollection<PaperPresetOption> PaperPresets { get; } = [];
    public ObservableCollection<DeliveryCopyOption> CopyOptions { get; } = [];
    public ObservableCollection<string> InstalledPrinters { get; } = [];

    public string WindowTitle => $"送货单 A5R / A4 打印预览 · {_document.Order.Code}";
    public bool CanGoPrev => CurrentPageIndex > 0;
    public bool CanGoNext => CurrentPageIndex + 1 < _plan.PhysicalPages.Count;
    public bool CanPrintDirect => !IsBusy && !string.IsNullOrWhiteSpace(SelectedPrinter);

    public DeliveryPrintPreviewViewModel(
        DeliveryPrintDocument document,
        SessionManager sessionManager,
        ILinuxDialogService dialogs)
    {
        _document = document;
        _sessionManager = sessionManager;
        _dialogs = dialogs;

        foreach (var key in DeliveryPaperPresets.Order)
        {
            var spec = DeliveryPaperPresets.Specs[key];
            PaperPresets.Add(new PaperPresetOption(key, spec.Label));
        }

        CopyOptions.Add(new DeliveryCopyOption(1, DeliveryPaperPresets.CopyOptionLabels[0]));
        CopyOptions.Add(new DeliveryCopyOption(2, DeliveryPaperPresets.CopyOptionLabels[1]));
        CopyOptions.Add(new DeliveryCopyOption(3, DeliveryPaperPresets.CopyOptionLabels[2]));

        var savedCfg = sessionManager.Config.DeliveryPrint;
        var presetKey = DeliveryPaperPresets.NormalizePreset(savedCfg.PaperPreset);
        _selectedPreset = PaperPresets.First(p => p.Key == presetKey);
        var copies = DeliveryPaperPresets.NormalizeCopies(savedCfg.Copies);
        _selectedCopies = CopyOptions.First(c => c.Copies == copies);

        var discovery = CupsPrinterDriver.ListInstalledPrinters();
        PrinterStatus = discovery.DiagnosticMessage;
        foreach (var p in discovery.Printers)
        {
            InstalledPrinters.Add(p);
        }

        if (!string.IsNullOrWhiteSpace(savedCfg.PrinterName) && InstalledPrinters.Contains(savedCfg.PrinterName))
        {
            _selectedPrinter = savedCfg.PrinterName;
        }
        else if (!string.IsNullOrWhiteSpace(discovery.DefaultPrinter))
        {
            _selectedPrinter = discovery.DefaultPrinter;
        }
        else
        {
            _selectedPrinter = InstalledPrinters.FirstOrDefault();
        }

        _plan = DeliveryPrintPlanner.BuildPlan(_document.Materials, _selectedPreset.Key, _selectedCopies.Copies);
        RebuildPlanAndRender();
    }

    partial void OnSelectedPresetChanged(PaperPresetOption value) => RebuildPlanAndRender();
    partial void OnSelectedCopiesChanged(DeliveryCopyOption value) => RebuildPlanAndRender();

    partial void OnSelectedPrinterChanged(string? value)
    {
        OnPropertyChanged(nameof(CanPrintDirect));
        SavePrintPreferences();
    }

    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(CanPrintDirect));

    private void RebuildPlanAndRender()
    {
        var key = SelectedPreset?.Key ?? DeliveryPaperPresets.A5LandscapeA5R;
        var copies = SelectedCopies?.Copies ?? 2;
        _plan = DeliveryPrintPlanner.BuildPlan(_document.Materials, key, copies);
        PaperGuide = _plan.Spec.GuideText;
        CurrentPageIndex = 0;
        SavePrintPreferences();
        RenderCurrentPage();
    }

    private void RenderCurrentPage()
    {
        try
        {
            var png = SkiaDeliveryPrintEngine.RenderPreviewPng(_document, _plan, CurrentPageIndex, dpi: 150);
            var old = PreviewBitmap;
            using var ms = new MemoryStream(png);
            PreviewBitmap = new Bitmap(ms);
            old?.Dispose();

            PageSummary = _plan.PhysicalPages[CurrentPageIndex].SummaryTitle;
            OnPropertyChanged(nameof(CanGoPrev));
            OnPropertyChanged(nameof(CanGoNext));
        }
        catch (Exception ex)
        {
            StatusMessage = $"渲染预览失败：{ex.Message}";
        }
    }

    private void SavePrintPreferences()
    {
        try
        {
            var cfg = _sessionManager.Config.DeliveryPrint;
            cfg.PaperPreset = SelectedPreset?.Key ?? DeliveryPaperPresets.A5LandscapeA5R;
            cfg.Copies = SelectedCopies?.Copies ?? 2;
            if (!string.IsNullOrWhiteSpace(SelectedPrinter))
            {
                cfg.PrinterName = SelectedPrinter.Trim();
            }
            _sessionManager.SaveConfig();
        }
        catch
        {
            // 保存偏好失败不阻断打印
        }
    }

    [RelayCommand]
    private void PrevPage()
    {
        if (!CanGoPrev) return;
        CurrentPageIndex--;
        RenderCurrentPage();
    }

    [RelayCommand]
    private void NextPage()
    {
        if (!CanGoNext) return;
        CurrentPageIndex++;
        RenderCurrentPage();
    }

    [RelayCommand]
    private void RefreshPrinters()
    {
        var prev = SelectedPrinter;
        var discovery = CupsPrinterDriver.ListInstalledPrinters();
        PrinterStatus = discovery.DiagnosticMessage;
        InstalledPrinters.Clear();
        foreach (var p in discovery.Printers)
        {
            InstalledPrinters.Add(p);
        }
        SelectedPrinter = !string.IsNullOrWhiteSpace(prev) && InstalledPrinters.Contains(prev)
            ? prev
            : (!string.IsNullOrWhiteSpace(discovery.DefaultPrinter) ? discovery.DefaultPrinter : InstalledPrinters.FirstOrDefault());
    }

    [RelayCommand]
    private async Task PrintDirectAsync()
    {
        if (!CanPrintDirect)
        {
            await _dialogs.ShowWarningAsync("暂无可用打印机", PrinterStatus);
            return;
        }
        IsBusy = true;
        StatusMessage = $"正在提交至 CUPS 打印机「{SelectedPrinter}」……";
        try
        {
            var printer = SelectedPrinter!;
            var result = await Task.Run(() => CupsPrinterDriver.PrintDeliveryDirect(_document, printer, _plan));
            StatusMessage = $"打印任务已提交：{result}";
            await _dialogs.ShowInfoAsync("打印已提交", $"已发送至 CUPS 打印机「{printer}」\n\n{result}");
        }
        catch (Exception ex)
        {
            StatusMessage = $"打印失败：{ex.Message}";
            await _dialogs.ShowErrorAsync("CUPS 打印失败", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ExportPdfAsync()
    {
        var defaultName = $"送货单-{_document.Order.Code}-{_plan.Spec.Key}.pdf";
        var path = await _dialogs.PickSaveFileAsync("导出送货单矢量 PDF", defaultName, "pdf", "PDF 文档");
        if (string.IsNullOrWhiteSpace(path)) return;

        IsBusy = true;
        try
        {
            var rotate = _plan.Spec.Key == DeliveryPaperPresets.A5LandscapeRotated;
            await Task.Run(() => SkiaDeliveryPrintEngine.ExportPdf(path, _document, _plan, rotateLandscape90Cw: rotate));
            StatusMessage = $"已导出矢量 PDF：{path}";
            await _dialogs.ShowInfoAsync("导出成功", $"矢量 PDF 已保存至：\n{path}");
        }
        catch (Exception ex)
        {
            StatusMessage = $"导出 PDF 失败：{ex.Message}";
            await _dialogs.ShowErrorAsync("导出 PDF 失败", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void Dispose()
    {
        PreviewBitmap?.Dispose();
        PreviewBitmap = null;
    }
}
