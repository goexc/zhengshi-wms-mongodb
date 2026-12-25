using System.ComponentModel;
using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Acl;

public partial class OperatingEntityEditorWindow : FluentWindow
{
    private readonly IWmsApiClient _apiClient;
    private readonly OperatingEntityItem? _editing;
    private bool _saving;

    public OperatingEntityEditorWindow(IWmsApiClient apiClient, OperatingEntityItem? editingEntity)
    {
        InitializeComponent();
        _apiClient = apiClient;
        _editing = editingEntity;

        var isEdit = editingEntity is not null;
        var entityTitle = !string.IsNullOrWhiteSpace(editingEntity?.ShortName) ? editingEntity!.ShortName : editingEntity?.Name;
        Title = isEdit ? $"编辑经营主体 · {entityTitle}" : "新增经营主体";
        WindowTitleBar.Title = Title;

        TaxpayerCombo.ItemsSource = new[]
        {
            new AclFilterOption(TaxpayerTypes.GeneralTaxpayer, "一般纳税人"),
            new AclFilterOption(TaxpayerTypes.SmallScale, "小规模纳税人"),
            new AclFilterOption(TaxpayerTypes.Individual, "个体工商户"),
            new AclFilterOption(TaxpayerTypes.Other, "其他")
        };
        TaxpayerCombo.SelectedValue = isEdit && TaxpayerTypes.All.Contains(editingEntity!.TaxpayerType)
            ? editingEntity.TaxpayerType
            : TaxpayerTypes.GeneralTaxpayer;

        if (isEdit)
        {
            NameBox.Text = editingEntity!.Name;
            ShortNameBox.Text = editingEntity.ShortName;
            CodeBox.Text = editingEntity.Code;
            CreditBox.Text = editingEntity.UnifiedSocialCreditIdentifier;
            LegalRepBox.Text = editingEntity.LegalRepresentative;
            ContactBox.Text = editingEntity.Contact;
            SortBox.Text = editingEntity.SortId.ToString();
            BankNameBox.Text = editingEntity.BankName;
            BankAccountBox.Text = editingEntity.BankAccount;
            AddressBox.Text = editingEntity.Address;
            RemarkBox.Text = editingEntity.Remark;
            DefaultCheck.IsChecked = editingEntity.IsDefault;
            // 已是默认主体或已停用主体不允许在表单直接切换默认开关
            DefaultCheck.IsEnabled = !editingEntity.IsDefault
                && string.Equals(editingEntity.Status, OperatingEntityStatuses.Active, StringComparison.Ordinal);
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_saving)
        {
            e.Cancel = true;
            return;
        }
        base.OnClosing(e);
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (_saving) return;
        ErrorBanner.Visibility = Visibility.Collapsed;

        long sortId = 0;
        var sortRaw = SortBox.Text.Trim();
        if (!string.IsNullOrEmpty(sortRaw) && (!long.TryParse(sortRaw, out sortId) || sortId < 0 || sortId > 99999))
        {
            ShowError("排序号必须为 0 ~ 99999 之间的整数");
            return;
        }

        static string? Clean(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        var req = new OperatingEntitySaveRequest
        {
            Id = _editing?.Id,
            Code = Clean(CodeBox.Text),
            Name = NameBox.Text.Trim(),
            ShortName = Clean(ShortNameBox.Text),
            TaxpayerType = TaxpayerCombo.SelectedValue as string ?? TaxpayerTypes.GeneralTaxpayer,
            UnifiedSocialCreditIdentifier = Clean(CreditBox.Text),
            LegalRepresentative = Clean(LegalRepBox.Text),
            Address = Clean(AddressBox.Text),
            Contact = Clean(ContactBox.Text),
            BankName = Clean(BankNameBox.Text),
            BankAccount = Clean(BankAccountBox.Text),
            IsDefault = DefaultCheck.IsChecked == true,
            SortId = sortId,
            Remark = Clean(RemarkBox.Text)
        };

        var err = AclDomainHelper.ValidateOperatingEntitySave(req);
        if (err is not null)
        {
            ShowError(err);
            return;
        }

        _saving = true;
        SaveButton.IsEnabled = false;
        try
        {
            if (_editing is null)
            {
                await _apiClient.AddOperatingEntityAsync(req);
            }
            else
            {
                await _apiClient.UpdateOperatingEntityAsync(req);
            }
            _saving = false;
            DialogWindowHelper.SafeClose(this, true);
        }
        catch (Exception ex)
        {
            ShowError(ApiErrorFormatter.Format(ex));
        }
        finally
        {
            _saving = false;
            SaveButton.IsEnabled = true;
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (_saving) return;
        DialogWindowHelper.SafeClose(this, false);
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorBanner.Visibility = Visibility.Visible;
    }
}
