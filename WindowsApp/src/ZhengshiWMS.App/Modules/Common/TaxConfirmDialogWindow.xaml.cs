using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Common;

public partial class TaxConfirmDialogWindow : FluentWindow
{
    private readonly bool _showQuickSave;

    public TaxConfirmResult Result { get; private set; } = TaxConfirmResult.Cancel;

    public TaxConfirmDialogWindow(TaxConfirmRequest request)
    {
        InitializeComponent();

        var isUnset = string.Equals(
            TaxModes.NormalizePartnerDefault(request.PartnerDefaultTaxMode),
            TaxModes.Unset,
            StringComparison.Ordinal);

        AlertTextBlock.Text = isUnset
            ? $"{request.PartnerKindLabel}「{request.PartnerName}」尚未设置默认计税方式，请再次核对本单含税/未税口径后再提交。"
            : $"{request.PartnerKindLabel}「{request.PartnerName}」为「混合（按单确认）」往来单位，请再次核对本单含税/未税金额后再提交。";

        PartnerLabelText.Text = request.PartnerKindLabel;
        PartnerNameText.Text = request.PartnerName;
        PartnerTagText.Text = TaxModes.PartnerLabel(request.PartnerDefaultTaxMode);

        IncludedSummaryText.Text = $"{request.IncludedLineCount} 行 · ¥{OutboundDomainHelper.FormatMoney3(request.IncludedAmount)}";
        ExcludedSummaryText.Text = $"{request.ExcludedLineCount} 行 · ¥{OutboundDomainHelper.FormatMoney3(request.ExcludedAmount)}";

        if (!string.IsNullOrWhiteSpace(request.ExtraWarning))
        {
            ExtraWarningBorder.Visibility = Visibility.Visible;
            ExtraWarningText.Text = request.ExtraWarning;
        }

        _showQuickSave = isUnset && request.CanSavePartnerDefault;
        if (_showQuickSave)
        {
            QuickSaveBorder.Visibility = Visibility.Visible;
            QuickSaveTitleText.Text = $"顺手补全该{request.PartnerKindLabel}的默认计税方式（可选）：";
        }

        ConfirmButton.Content = string.IsNullOrWhiteSpace(request.ConfirmButtonText)
            ? "确认提交"
            : request.ConfirmButtonText;
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        string? saveMode = null;
        if (_showQuickSave)
        {
            if (RadioSaveIncluded.IsChecked == true) saveMode = TaxModes.Included;
            else if (RadioSaveExcluded.IsChecked == true) saveMode = TaxModes.Excluded;
            else if (RadioSaveMixed.IsChecked == true) saveMode = TaxModes.Mixed;
        }
        Result = TaxConfirmResult.Ok(saveMode);
        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        Result = TaxConfirmResult.Cancel;
        DialogResult = false;
        Close();
    }
}
