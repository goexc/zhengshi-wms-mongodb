using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Acl;

public partial class AclUserRolesWindow : FluentWindow
{
    private readonly IWmsApiClient _apiClient;
    private readonly AclUserItem _user;
    private readonly ObservableCollection<RoleCheckOptionVm> _roleOptions = [];
    private bool _loading;
    private bool _saving;
    private bool _isClosed;

    public AclUserRolesWindow(IWmsApiClient apiClient, AclUserItem user)
    {
        InitializeComponent();
        _apiClient = apiClient;
        _user = user;
        Title = $"分配角色 · {user.Name}";
        WindowTitleBar.Title = Title;
        HeaderText.Text = $"目标账号：{user.Name}（{user.Mobile}）";
        RolesItems.ItemsSource = _roleOptions;
        Closed += (_, _) => _isClosed = true;
        Loaded += async (_, _) =>
        {
            try
            {
                await LoadAsync();
            }
            catch (Exception ex)
            {
                if (!_isClosed) ShowError($"加载角色列表失败：{ApiErrorFormatter.Format(ex)}");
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

    private async Task LoadAsync()
    {
        _loading = true;
        SaveButton.IsEnabled = false;
        try
        {
            var roles = await _apiClient.GetRolesListAsync();
            if (_isClosed) return;
            var assigned = (_user.RolesId ?? []).ToHashSet(StringComparer.Ordinal);
            _roleOptions.Clear();
            foreach (var r in roles)
            {
                _roleOptions.Add(new RoleCheckOptionVm(r, assigned.Contains(r.Id)));
            }
        }
        catch (Exception ex)
        {
            if (!_isClosed) ShowError($"加载角色列表失败：{ApiErrorFormatter.Format(ex)}");
        }
        finally
        {
            _loading = false;
            if (!_isClosed) SaveButton.IsEnabled = !_saving;
        }
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (_saving || _loading) return;
        ErrorBanner.Visibility = Visibility.Collapsed;

        var selectedIds = _roleOptions
            .Where(x => x.IsSelected)
            .Select(x => x.Id)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (selectedIds.Count == 0)
        {
            ShowError("请至少勾选 1 个角色");
            return;
        }

        _saving = true;
        SaveButton.IsEnabled = false;
        try
        {
            await _apiClient.UpdateUserRolesAsync(_user.Id, selectedIds);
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
}
