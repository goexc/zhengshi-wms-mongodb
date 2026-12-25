using System.Windows;
using CommunityToolkit.Mvvm.Input;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Controls;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Finance;

public sealed record DetailFieldRow(string Label, string Value);
public sealed record HistoryDisplayRow(string TimeText, string ActionLabel, string OperatorName, string Remark);

public partial class FinanceDocumentDetailWindow : FluentWindow
{
    private readonly IDialogService _dialogs;

    public FinanceDocumentDetailWindow(IDialogService dialogs, CustomerAcceptanceItem item)
    {
        InitializeComponent();
        _dialogs = dialogs;
        Title = $"承兑详情 · {item.BillNumber}";
        TitleBarCtrl.Title = Title;
        HeaderTitleText.Text = $"客户承兑汇票 · {item.BillNumber}";
        HeaderSubText.Text = $"{item.CustomerName}   |   我方主体：{FinanceDomainHelper.FormatOperatingEntityDisplay(item.OperatingEntityShortName, item.OperatingEntityName)}";
        StatusBadgeText.Text = FinanceDomainHelper.AcceptanceStatusLabel(item.Status);

        var dueAlert = FinanceDomainHelper.EvaluateAcceptanceDueAlert(item.Status, item.DueDate);
        FieldsItemsControl.ItemsSource = new List<DetailFieldRow>
        {
            new("票面金额", FinanceDomainHelper.FormatMoney2(item.Amount)),
            new("到期提醒", FinanceDomainHelper.AcceptanceDueAlertLabel(dueAlert)),
            new("出票日期", BeijingTime.FormatDate(item.IssueDate)),
            new("收票日期", BeijingTime.FormatDate(item.ReceivedDate)),
            new("到期日期", BeijingTime.FormatDate(item.DueDate)),
            new("到账日期", item.RedemptionDate > 0 ? BeijingTime.FormatDate(item.RedemptionDate) : "—"),
            new("关联回款流水 ID", string.IsNullOrWhiteSpace(item.TransactionId) ? "—" : item.TransactionId),
            new("登记人 / 版本号", $"{(string.IsNullOrWhiteSpace(item.CreatorName) ? "-" : item.CreatorName)} / v{item.Version}"),
            new("登记时间", BeijingTime.FormatDateTime(item.CreatedAt)),
            new("最后更新", BeijingTime.FormatDateTime(item.UpdatedAt)),
            new("备注", string.IsNullOrWhiteSpace(item.Remark) ? "—" : item.Remark)
        };

        BindAttachments(PrimaryAttachCtrl, item.Annex);
        if (item.RedemptionAnnex.Count > 0)
        {
            RedemptionAttachCtrl.Visibility = Visibility.Visible;
            BindAttachments(RedemptionAttachCtrl, item.RedemptionAnnex);
        }
        BindHistory(item.History);
    }

    public FinanceDocumentDetailWindow(IDialogService dialogs, CustomerInvoiceItem item)
    {
        InitializeComponent();
        _dialogs = dialogs;
        Title = $"销售开票详情 · {item.InvoiceNumber}";
        TitleBarCtrl.Title = Title;
        HeaderTitleText.Text = $"销项发票凭证 · {item.InvoiceNumber}";
        HeaderSubText.Text = $"{item.CustomerName}   |   我方主体：{FinanceDomainHelper.FormatOperatingEntityDisplay(item.OperatingEntityShortName, item.OperatingEntityName)}";
        StatusBadgeText.Text = FinanceDomainHelper.InvoiceStatusLabel(item.Status);

        FieldsItemsControl.ItemsSource = new List<DetailFieldRow>
        {
            new("价税合计", FinanceDomainHelper.FormatMoney2(item.TotalAmount)),
            new("税率", $"{item.TaxRate:0.##}%"),
            new("不含税金额", FinanceDomainHelper.FormatMoney2(item.AmountExcludingTax)),
            new("税额", FinanceDomainHelper.FormatMoney2(item.TaxAmount)),
            new("开票日期", BeijingTime.FormatDate(item.InvoiceDate)),
            new("关联出库单号", item.RelatedCodes.Count > 0 ? string.Join("、", item.RelatedCodes) : "—"),
            new("登记人 / 版本号", $"{(string.IsNullOrWhiteSpace(item.CreatorName) ? "-" : item.CreatorName)} / v{item.Version}"),
            new("登记 / 更新时间", $"{BeijingTime.FormatDateTime(item.CreatedAt)} / {BeijingTime.FormatDateTime(item.UpdatedAt)}"),
            new("备注", string.IsNullOrWhiteSpace(item.Remark) ? "—" : item.Remark)
        };

        BindAttachments(PrimaryAttachCtrl, item.Annex);
        BindHistory(item.History);
    }

    public FinanceDocumentDetailWindow(IDialogService dialogs, SupplierInvoiceItem item)
    {
        InitializeComponent();
        _dialogs = dialogs;
        Title = $"进项发票详情 · {item.InvoiceNumber}";
        TitleBarCtrl.Title = Title;
        HeaderTitleText.Text = $"进项发票凭证 · {item.InvoiceNumber}";
        HeaderSubText.Text = $"{item.SupplierName}   |   我方主体：{FinanceDomainHelper.FormatOperatingEntityDisplay(item.OperatingEntityShortName, item.OperatingEntityName)}";
        StatusBadgeText.Text = FinanceDomainHelper.InvoiceStatusLabel(item.Status);

        FieldsItemsControl.ItemsSource = new List<DetailFieldRow>
        {
            new("价税合计", FinanceDomainHelper.FormatMoney2(item.TotalAmount)),
            new("税率", $"{item.TaxRate:0.##}%"),
            new("不含税金额", FinanceDomainHelper.FormatMoney2(item.AmountExcludingTax)),
            new("税额", FinanceDomainHelper.FormatMoney2(item.TaxAmount)),
            new("开票日期", BeijingTime.FormatDate(item.InvoiceDate)),
            new("关联入库单号", item.RelatedCodes.Count > 0 ? string.Join("、", item.RelatedCodes) : "—"),
            new("登记人 / 版本号", $"{(string.IsNullOrWhiteSpace(item.CreatorName) ? "-" : item.CreatorName)} / v{item.Version}"),
            new("登记 / 更新时间", $"{BeijingTime.FormatDateTime(item.CreatedAt)} / {BeijingTime.FormatDateTime(item.UpdatedAt)}"),
            new("备注", string.IsNullOrWhiteSpace(item.Remark) ? "—" : item.Remark)
        };

        BindAttachments(PrimaryAttachCtrl, item.Annex);
        BindHistory(item.History);
    }

    private void BindAttachments(AttachmentManagerControl ctrl, IReadOnlyList<string> refs)
    {
        var models = refs.Where(r => !string.IsNullOrWhiteSpace(r)).Select(AttachmentItemModel.FromReference).ToList();
        ctrl.ItemsSource = models;
        ctrl.PreviewCommand = new AsyncRelayCommand<AttachmentItemModel>(async item =>
        {
            if (item is not null)
            {
                await _dialogs.OpenAttachmentAsync(item.Reference, refs);
            }
        });
    }

    private void BindHistory(IReadOnlyList<CustomerDocumentHistory> history)
    {
        HistoryListCtrl.ItemsSource = history.Select(h => new HistoryDisplayRow(
            BeijingTime.FormatDateTime(h.Time),
            FinanceDomainHelper.DocumentHistoryActionLabel(h.Action),
            string.IsNullOrWhiteSpace(h.OperatorName) ? h.Operator : h.OperatorName,
            string.IsNullOrWhiteSpace(h.Remark) ? "—" : h.Remark)).ToList();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
