using Avalonia.Controls;
using Avalonia.Interactivity;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Linux.App.Services;

namespace ZhengshiWMS.Linux.App.Views.Dialogs;

public partial class TaxConfirmWindow : Window
{
    private readonly LinuxTaxConfirmRequest? _request;

    public TaxConfirmWindow()
    {
        InitializeComponent();
    }

    public TaxConfirmWindow(LinuxTaxConfirmRequest request) : this()
    {
        _request = request;
        HeaderText.Text = $"核对计税方式 · {request.PartnerName}";

        var modeLabel = TaxModes.Label(request.HeaderTaxMode);
        SummaryText.Text =
            $"{request.PartnerKindLabel}档案默认计税：{TaxModes.PartnerFullLabel(request.PartnerDefaultTaxMode)}\n" +
            $"本单主计税方式：{modeLabel}\n" +
            $"含税行：{request.IncludedLineCount} 项（金额 ¥{request.IncludedAmount:0.00}）\n" +
            $"未税行：{request.ExcludedLineCount} 项（金额 ¥{request.ExcludedAmount:0.00}）";

        if (!string.IsNullOrWhiteSpace(request.ExtraWarning))
        {
            WarningBorder.IsVisible = true;
            WarningText.Text = request.ExtraWarning;
        }

        if (request.CanSavePartnerDefault && string.Equals(request.PartnerDefaultTaxMode, TaxModes.Unset, StringComparison.Ordinal))
        {
            SavePartnerDefaultCheck.IsVisible = true;
            SavePartnerDefaultCheck.Content = $"同时将「{modeLabel}」保存为该{request.PartnerKindLabel}的默认计税方式";
        }

        ConfirmBtn.Content = request.ConfirmButtonText;
    }

    private void Confirm_OnClick(object? sender, RoutedEventArgs e)
    {
        var saveMode = SavePartnerDefaultCheck.IsVisible && SavePartnerDefaultCheck.IsChecked == true
            ? _request?.HeaderTaxMode
            : null;
        Close(new LinuxTaxConfirmResult(true, saveMode));
    }

    private void Cancel_OnClick(object? sender, RoutedEventArgs e)
        => Close(new LinuxTaxConfirmResult(false));
}
