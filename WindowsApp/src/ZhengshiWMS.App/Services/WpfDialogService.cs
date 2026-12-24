using Microsoft.Win32;
using System.Windows;
using ZhengshiWMS.App.ViewModels;
using ZhengshiWMS.App.Views;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Services;

public sealed class WpfDialogService : IDialogService
{
    private readonly IWmsApiClient _apiClient;
    private readonly SessionManager _sessionManager;

    public WpfDialogService(IWmsApiClient apiClient, SessionManager sessionManager)
    {
        _apiClient = apiClient;
        _sessionManager = sessionManager;
    }

    private static Window? ActiveOwner()
    {
        var app = Application.Current;
        if (app is null) return null;
        return app.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? app.MainWindow;
    }

    public void ShowInfo(string title, string message)
    {
        var owner = ActiveOwner();
        if (owner is not null)
            MessageBox.Show(owner, message, title, MessageBoxButton.OK, MessageBoxImage.Information);
        else
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    public void ShowWarning(string title, string message)
    {
        var owner = ActiveOwner();
        if (owner is not null)
            MessageBox.Show(owner, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        else
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    public void ShowError(string title, string message)
    {
        var owner = ActiveOwner();
        if (owner is not null)
            MessageBox.Show(owner, message, title, MessageBoxButton.OK, MessageBoxImage.Error);
        else
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);
    }

    public bool Confirm(string title, string message, bool warning = false)
    {
        var icon = warning ? MessageBoxImage.Warning : MessageBoxImage.Question;
        var owner = ActiveOwner();
        var result = owner is not null
            ? MessageBox.Show(owner, message, title, MessageBoxButton.YesNo, icon)
            : MessageBox.Show(message, title, MessageBoxButton.YesNo, icon);
        return result == MessageBoxResult.Yes;
    }

    public IReadOnlyList<string>? PickImageFiles(string title = "选择回单图片（支持多选）")
    {
        var dlg = new OpenFileDialog
        {
            Title = title,
            Multiselect = true,
            Filter = "图片文件 (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp|所有文件 (*.*)|*.*"
        };
        return dlg.ShowDialog(ActiveOwner()) == true ? dlg.FileNames : null;
    }

    public IReadOnlyList<MaterialItem>? PickMaterials(IReadOnlySet<string>? existingMaterialIds = null)
    {
        var vm = new MaterialPickerViewModel(_apiClient, existingMaterialIds);
        var win = new MaterialPickerWindow(vm) { Owner = ActiveOwner() };
        return win.ShowDialog() == true ? vm.GetConfirmedSelections() : null;
    }

    public bool ShowConfirmReceiptDialog(OutboundOrderItem order)
    {
        var vm = new ConfirmReceiptViewModel(_apiClient, this, order);
        var win = new ConfirmReceiptWindow(vm) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public void ShowDeliveryPrintPreview(DeliveryPrintDocument document)
    {
        var vm = new DeliveryPrintPreviewViewModel(_sessionManager, this, document);
        var win = new DeliveryPrintPreviewWindow(vm) { Owner = ActiveOwner() };
        win.ShowDialog();
    }

    public void ShowOrderQrCode(OutboundOrderItem order, Action? onPrintRequested = null)
    {
        var win = new OrderQrCodeWindow(order, onPrintRequested) { Owner = ActiveOwner() };
        win.ShowDialog();
    }

    public void ShowMaterialPriceHistory(MaterialItem material, string? customerId)
    {
        var win = new MaterialPriceHistoryWindow(_apiClient, material, customerId) { Owner = ActiveOwner() };
        win.ShowDialog();
    }

    public void ShowAttachments(string title, IReadOnlyList<string> references)
    {
        var win = new AttachmentViewerWindow(_apiClient, title, references) { Owner = ActiveOwner() };
        win.ShowDialog();
    }
}
