using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Acl;

public partial class AclApiEditorWindow : FluentWindow
{
    private sealed record ApiTypeOption(long Value, string Label);

    private readonly IWmsApiClient _apiClient;
    private readonly AclApiItem? _editing;
    private bool _saving;

    public AclApiEditorWindow(
        IWmsApiClient apiClient,
        IReadOnlyList<AclApiItem> allApis,
        AclApiItem? editingApi,
        string? defaultParentId,
        long defaultType)
    {
        InitializeComponent();
        _apiClient = apiClient;
        _editing = editingApi;

        var isEdit = editingApi is not null;
        Title = isEdit ? $"编辑接口 · {editingApi!.Name}" : (defaultType == 1 ? "新增 API 模块" : "新增子接口");
        WindowTitleBar.Title = Title;

        TypeCombo.ItemsSource = new[]
        {
            new ApiTypeOption(1, "1 · 模块分组"),
            new ApiTypeOption(2, "2 · 具体 API")
        };
        TypeCombo.DisplayMemberPath = "Label";
        TypeCombo.SelectedValuePath = "Value";
        TypeCombo.SelectedValue = isEdit ? editingApi!.Type : defaultType;
        TypeCombo.IsEnabled = !isEdit; // 后端禁止修改 api 类型

        var parents = new List<TreeSelectOption> { new(string.Empty, "顶级模块", "（顶级模块 · 无上级）", 0) };
        parents.AddRange(AclDomainHelper.BuildApiModuleOptions(allApis, excludeSubtreeId: editingApi?.Id));
        ParentCombo.ItemsSource = parents;
        ParentCombo.SelectedValue = isEdit ? (editingApi!.ParentId ?? string.Empty) : (defaultParentId ?? string.Empty);
        if (ParentCombo.SelectedIndex < 0) ParentCombo.SelectedIndex = 0;

        MethodCombo.ItemsSource = AclHttpMethods.All;
        MethodCombo.SelectedItem = isEdit && AclHttpMethods.All.Contains(editingApi!.Method)
            ? editingApi.Method
            : "GET";

        if (isEdit)
        {
            NameBox.Text = editingApi!.Name;
            SortBox.Text = editingApi.SortId.ToString();
            UriBox.Text = editingApi.Uri;
            RemarkBox.Text = editingApi.Remark;
        }

        ApplyTypeState();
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

    private void OnTypeSelectionChanged(object sender, SelectionChangedEventArgs e) => ApplyTypeState();

    private void ApplyTypeState()
    {
        var isApi = (TypeCombo.SelectedValue as long? ?? 1L) == 2L;
        EndpointPanel.Visibility = isApi ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (_saving) return;
        ErrorBanner.Visibility = Visibility.Collapsed;

        if (!long.TryParse(SortBox.Text.Trim(), out var sortId) || sortId < 0)
        {
            ShowError("排序号必须为大于等于 0 的整数");
            return;
        }

        var type = TypeCombo.SelectedValue as long? ?? 1L;
        var req = new AclApiSaveRequest
        {
            Id = _editing?.Id,
            ParentId = ParentCombo.SelectedValue as string ?? string.Empty,
            Type = type,
            SortId = sortId,
            Name = NameBox.Text.Trim(),
            Method = type == 2 ? (MethodCombo.SelectedItem as string ?? "GET") : string.Empty,
            Uri = type == 2 ? UriBox.Text.Trim() : string.Empty,
            Remark = RemarkBox.Text.Trim()
        };

        var err = AclDomainHelper.ValidateApiSave(req);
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
                await _apiClient.AddApiAsync(req);
            }
            else
            {
                await _apiClient.UpdateApiAsync(req);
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
