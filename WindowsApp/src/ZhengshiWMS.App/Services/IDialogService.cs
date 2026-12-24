using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Printing;

namespace ZhengshiWMS.App.Services;

public interface IDialogService
{
    void ShowInfo(string title, string message);
    void ShowWarning(string title, string message);
    void ShowError(string title, string message);
    bool Confirm(string title, string message, bool warning = false);

    IReadOnlyList<string>? PickImageFiles(string title = "选择回单图片（支持多选）");
    IReadOnlyList<MaterialItem>? PickMaterials(IReadOnlySet<string>? existingMaterialIds = null);
    bool ShowConfirmReceiptDialog(OutboundOrderItem order);
    void ShowDeliveryPrintPreview(DeliveryPrintDocument document);
    void ShowOrderQrCode(OutboundOrderItem order, Action? onPrintRequested = null);
    void ShowMaterialPriceHistory(MaterialItem material, string? customerId);
    void ShowAttachments(string title, IReadOnlyList<string> references);
}
