using System.ComponentModel;
using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Acl;

public partial class AclRoleEditorWindow : FluentWindow
{
    private readonly IWmsApiClient _apiClient;
    private readonly AclRoleItem? _editing;
    private bool _saving;

    public AclRoleEditorWindow(IWmsApiClient apiClient, AclRoleItem? editingRole)
    {
        InitializeComponent();
        _apiClient = apiClient;
        _editing = editingRole;

        var isEdit = editingRole is not null;
        Title = isEdit ? $"编辑角色 · {editingRole!.Name}" : "新增角色";
        WindowTitleBar.Title = Title;

        StatusCombo.ItemsSource = AclStatuses.Editable;
        StatusCombo.SelectedItem = isEdit && AclStatuses.Editable.Contains(editingRole!.Status)
            ? editingRole.Status
            : AclStatuses.Enabled;

        if (isEdit)
        {
            NameBox.Text = editingRole!.Name;
            RemarkBox.Text = editingRole.Remark;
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

        var remark = RemarkBox.Text.Trim();
        var req = new AclRoleSaveRequest
        {
            Id = _editing?.Id,
            ParentId = string.IsNullOrWhiteSpace(_editing?.ParentId) ? null : _editing!.ParentId,
            Name = NameBox.Text.Trim(),
            Status = StatusCombo.SelectedItem as string ?? AclStatuses.Enabled,
            Remark = string.IsNullOrWhiteSpace(remark) ? null : remark
        };

        var err = AclDomainHelper.ValidateRoleSave(req);
        if (err is not null)
        {
            ErrorText.Text = err;
            ErrorBanner.Visibility = Visibility.Visible;
            return;
        }

        _saving = true;
        SaveButton.IsEnabled = false;
        try
        {
            if (_editing is null)
            {
                await _apiClient.AddRoleAsync(req);
            }
            else
            {
                await _apiClient.UpdateRoleAsync(req);
            }
            _saving = false;
            DialogWindowHelper.SafeClose(this, true);
        }
        catch (Exception ex)
        {
            ErrorText.Text = ApiErrorFormatter.Format(ex);
            ErrorBanner.Visibility = Visibility.Visible;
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
}
