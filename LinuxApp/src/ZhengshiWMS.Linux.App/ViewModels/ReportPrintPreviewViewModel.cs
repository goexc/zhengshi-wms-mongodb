using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Services;
using ZhengshiWMS.Linux.Infrastructure.Printing;

namespace ZhengshiWMS.Linux.App.ViewModels;

public sealed partial class ReportPrintPreviewViewModel : ObservableObject, IDisposable
{
    private readonly ReportPrintDocument _document;
    private readonly ReportPrintPlan _plan;
    private readonly SessionManager _sessionManager;
    private readonly ILinuxDialogService _dialogs;

    [ObservableProperty] private string? _selectedPrinter;
    [ObservableProperty] private int _currentPageIndex;
    [ObservableProperty] private Bitmap? _previewBitmap;
    [ObservableProperty] private string _pageSummary = string.Empty;
    [ObservableProperty] private string _printerStatus = string.Empty;
    [ObservableProperty] private string _statusMessage = "A4 横向（297×210mm）多页预览已就绪，支持 CUPS 直接打印或导出矢量 PDF。";
    [ObservableProperty] private bool _isBusy;

    public ObservableCollection<string> InstalledPrinters { get; } = [];
    public string WindowTitle => $"A4 横向报表打印预览 · {_document.DocumentJobName}";
    public bool CanGoPrev => CurrentPageIndex > 0;
    public bool CanGoNext => CurrentPageIndex + 1 < _plan.Pages.Count;
    public bool CanPrintDirect => !IsBusy && !string.IsNullOrWhiteSpace(SelectedPrinter);

    public ReportPrintPreviewViewModel(
        ReportPrintDocument document,
        SessionManager sessionManager,
        ILinuxDialogService dialogs)
    {
        _document = document;
        _plan = ReportPrintPlanner.BuildPlan(document);
        _sessionManager = sessionManager;
        _dialogs = dialogs;

        var discovery = CupsPrinterDriver.ListInstalledPrinters();
        PrinterStatus = discovery.DiagnosticMessage;
        foreach (var p in discovery.Printers) InstalledPrinters.Add(p);

        var saved = sessionManager.Config.ReportPrinterName;
        _selectedPrinter = !string.IsNullOrWhiteSpace(saved) && InstalledPrinters.Contains(saved)
            ? saved
            : (!string.IsNullOrWhiteSpace(discovery.DefaultPrinter) ? discovery.DefaultPrinter : InstalledPrinters.FirstOrDefault());

        RenderCurrentPage();
    }

    partial void OnSelectedPrinterChanged(string? value)
    {
        OnPropertyChanged(nameof(CanPrintDirect));
        if (!string.IsNullOrWhiteSpace(value))
        {
            try
            {
                _sessionManager.Config.ReportPrinterName = value.Trim();
                _sessionManager.SaveConfig();
            }
            catch { }
        }
    }

    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(CanPrintDirect));

    private void RenderCurrentPage()
    {
        try
        {
            var png = SkiaReportPrintEngine.RenderPreviewPng(_document, _plan, CurrentPageIndex, dpi: 150);
            var old = PreviewBitmap;
            using var ms = new MemoryStream(png);
            PreviewBitmap = new Bitmap(ms);
            old?.Dispose();

            PageSummary = _plan.Pages[CurrentPageIndex].SummaryTitle;
            OnPropertyChanged(nameof(CanGoPrev));
            OnPropertyChanged(nameof(CanGoNext));
        }
        catch (Exception ex)
        {
            StatusMessage = $"渲染报表预览失败：{ex.Message}";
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
    private async Task PrintDirectAsync()
    {
        if (!CanPrintDirect)
        {
            await _dialogs.ShowWarningAsync("暂无可用打印机", PrinterStatus);
            return;
        }
        IsBusy = true;
        StatusMessage = $"正在提交 A4 横向报表至 CUPS 打印机「{SelectedPrinter}」……";
        try
        {
            var printer = SelectedPrinter!;
            var result = await Task.Run(() => CupsPrinterDriver.PrintReportDirect(_document, printer, _plan));
            StatusMessage = $"已提交打印：{result}";
            await _dialogs.ShowInfoAsync("报表打印已提交", $"已发送至 CUPS 打印机「{printer}」\n\n{result}");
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
        var defaultName = $"{_document.DocumentJobName}.pdf";
        var path = await _dialogs.PickSaveFileAsync("导出 A4 横向报表 PDF", defaultName, "pdf", "PDF 文档");
        if (string.IsNullOrWhiteSpace(path)) return;

        IsBusy = true;
        try
        {
            await Task.Run(() => SkiaReportPrintEngine.ExportPdf(path, _document, _plan));
            StatusMessage = $"已导出报表 PDF：{path}";
            await _dialogs.ShowInfoAsync("导出成功", $"A4 横向报表 PDF 已保存至：\n{path}");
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
