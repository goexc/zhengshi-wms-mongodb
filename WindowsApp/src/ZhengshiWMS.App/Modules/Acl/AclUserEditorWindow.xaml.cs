using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Acl;

public sealed partial class RoleCheckOptionVm : ObservableObject
{
    [ObservableProperty] private bool _isSelected;

    public RoleCheckOptionVm(AclRoleItem role, bool selected)
    {
        Id = role.Id;
        Name = role.Name;
        IsEnabled = string.Equals(role.Status, AclStatuses.Enabled, StringComparison.Ordinal);
        DisplayLabel = IsEnabled ? role.Name : $"{role.Name}（{role.Status}）";
        _isSelected = selected;
    }

    public string Id { get; }
    public string Name { get; }
    public bool IsEnabled { get; }
    public bool IsSelectable => IsEnabled || IsSelected;
    public string DisplayLabel { get; }

    partial void OnIsSelectedChanged(bool value) => OnPropertyChanged(nameof(IsSelectable));
}

public partial class AclUserEditorWindow : FluentWindow
{
    private readonly IWmsApiClient _apiClient;
    private readonly AclUserItem? _editing;
    private readonly ObservableCollection<RoleCheckOptionVm> _roleOptions = [];
    private bool _loading;
    private bool _saving;
    private bool _isClosed;

    public AclUserEditorWindow(IWmsApiClient apiClient, AclUserItem? editingUser)
    {
        InitializeComponent();
        _apiClient = apiClient;
        _editing = editingUser;

        var isEdit = editingUser is not null;
        var title = isEdit ? $"编辑用户 · {editingUser!.Name}" : "新增用户账号";
        Title = title;
        WindowTitleBar.Title = title;

        SexCombo.ItemsSource = AclStatuses.Sexes;
        SexCombo.SelectedItem = isEdit && AclStatuses.Sexes.Contains(editingUser!.Sex) ? editingUser.Sex : "男";

        StatusCombo.ItemsSource = AclStatuses.Editable;
        StatusCombo.SelectedItem = isEdit && AclStatuses.Editable.Contains(editingUser!.Status) ? editingUser.Status : AclStatuses.Enabled;

        PasswordPanel.Visibility = isEdit ? Visibility.Collapsed : Visibility.Visible;
        StatusPanel.Visibility = isEdit ? Visibility.Visible : Visibility.Collapsed;

        RolesItems.ItemsSource = _roleOptions;

        if (isEdit)
        {
            NameBox.Text = editingUser!.Name;
            MobileBox.Text = editingUser.Mobile;
            EmailBox.Text = editingUser.Email;
            RemarkBox.Text = editingUser.Remark;
        }

        Closed += (_, _) => _isClosed = true;
        Loaded += async (_, _) =>
        {
            try
            {
                await LoadLookupsAsync();
            }
            catch (Exception ex)
            {
                if (!_isClosed) ShowError($"加载部门或角色列表失败：{ApiErrorFormatter.Format(ex)}");
            }
        };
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

    private async Task LoadLookupsAsync()
    {
        _loading = true;
        SaveButton.IsEnabled = false;
        try
        {
            var deptTask = _apiClient.GetAllDepartmentsAsync();
            var roleTask = _apiClient.GetRolesListAsync();
            await Task.WhenAll(deptTask, roleTask);
            if (_isClosed) return;

            var deptOptions = AclDomainHelper.BuildDepartmentOptions(await deptTask);
            DepartmentCombo.ItemsSource = deptOptions;
            if (_editing is not null && !string.IsNullOrWhiteSpace(_editing.DepartmentId))
            {
                DepartmentCombo.SelectedValue = _editing.DepartmentId;
            }
            else if (deptOptions.Count > 0)
            {
                DepartmentCombo.SelectedIndex = 0;
            }

            var existingSet = (_editing?.RolesId ?? []).ToHashSet(StringComparer.Ordinal);
            _roleOptions.Clear();
            foreach (var r in await roleTask)
            {
                _roleOptions.Add(new RoleCheckOptionVm(r, existingSet.Contains(r.Id)));
            }
        }
        catch (Exception ex)
        {
            if (!_isClosed) ShowError($"加载部门或角色列表失败：{ApiErrorFormatter.Format(ex)}");
        }
        finally
        {
            _loading = false;
            if (!_isClosed) SaveButton.IsEnabled = !_saving;
        }
    }

    private void OnSelectAllEnabledRolesClick(object sender, RoutedEventArgs e)
    {
        foreach (var opt in _roleOptions.Where(x => x.IsEnabled))
        {
            opt.IsSelected = true;
        }
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (_saving || _loading) return;
        HideError();

        var selectedRoles = _roleOptions
            .Where(x => x.IsSelected)
            .Select(x => x.Id)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var deptId = DepartmentCombo.SelectedValue as string ?? string.Empty;
        var email = EmailBox.Text.Trim();
        var remark = RemarkBox.Text.Trim();

        _saving = true;
        SaveButton.IsEnabled = false;
        try
        {
            if (_editing is null)
            {
                var req = new AclUserAddRequest
                {
                    Name = NameBox.Text.Trim(),
                    Password = PasswordBox.Password,
                    Sex = SexCombo.SelectedItem as string ?? "男",
                    DepartmentId = deptId,
                    RolesId = selectedRoles,
                    Mobile = MobileBox.Text.Trim(),
                    Email = string.IsNullOrWhiteSpace(email) ? null : email,
                    Status = AclStatuses.Enabled, // 后端 validate:"oneof=启用"
                    Remark = string.IsNullOrWhiteSpace(remark) ? null : remark
                };
                var err = AclDomainHelper.ValidateUserAdd(req);
                if (err is not null)
                {
                    ShowError(err);
                    return;
                }
                await _apiClient.AddUserAsync(req);
            }
            else
            {
                var req = new AclUserUpdateRequest
                {
                    Id = _editing.Id,
                    Name = NameBox.Text.Trim(),
                    Sex = SexCombo.SelectedItem as string ?? "男",
                    DepartmentId = deptId,
                    RolesId = selectedRoles,
                    Mobile = MobileBox.Text.Trim(),
                    Email = string.IsNullOrWhiteSpace(email) ? null : email,
                    Status = StatusCombo.SelectedItem as string ?? AclStatuses.Enabled,
                    Remark = string.IsNullOrWhiteSpace(remark) ? null : remark
                };
                var err = AclDomainHelper.ValidateUserUpdate(req);
                if (err is not null)
                {
                    ShowError(err);
                    return;
                }
                await _apiClient.UpdateUserAsync(req);
            }

            _saving = false;
            DialogWindowHelper.SafeClose(this, true);
        }
        catch (Exception ex)
        {
            if (!_isClosed) ShowError(ApiErrorFormatter.Format(ex));
        }
        finally
        {
            _saving = false;
            if (!_isClosed) SaveButton.IsEnabled = !_loading;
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

    private void HideError()
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        ErrorText.Text = string.Empty;
    }
}
