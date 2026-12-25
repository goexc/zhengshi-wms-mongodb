using System.ComponentModel;
using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Acl;

public partial class AclDepartmentEditorWindow : FluentWindow
{
    private readonly IWmsApiClient _apiClient;
    private readonly AclDepartmentItem? _editing;
    private bool _saving;

    public AclDepartmentEditorWindow(
        IWmsApiClient apiClient,
        IReadOnlyList<AclDepartmentItem> allDepartments,
        AclDepartmentItem? editingDepartment,
        string? defaultParentId)
    {
        InitializeComponent();
        _apiClient = apiClient;
        _editing = editingDepartment;

        var isEdit = editingDepartment is not null;
        Title = isEdit ? $"编辑部门 · {editingDepartment!.Name}" : "新增组织部门";
        WindowTitleBar.Title = Title;

        var parents = new List<TreeSelectOption> { new(string.Empty, "顶级部门", "（顶级部门 · 无上级）", 0) };
        parents.AddRange(AclDomainHelper.BuildDepartmentOptions(allDepartments, excludeSubtreeId: editingDepartment?.Id));
        ParentCombo.ItemsSource = parents;
        ParentCombo.SelectedValue = isEdit ? (editingDepartment!.ParentId ?? string.Empty) : (defaultParentId ?? string.Empty);
        if (ParentCombo.SelectedIndex < 0) ParentCombo.SelectedIndex = 0;

        if (isEdit)
        {
            NameBox.Text = editingDepartment!.Name;
            CodeBox.Text = editingDepartment.Code;
            SortBox.Text = editingDepartment.SortId.ToString();
            RemarkBox.Text = editingDepartment.Remark;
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

        if (!long.TryParse(SortBox.Text.Trim(), out var sortId))
        {
            ShowError("排序号必须为整数");
            return;
        }

        // 注意：DepartmentRequest 的 sort_id / name / code / remark 无 optional，必须全部序列化
        var req = new AclDepartmentSaveRequest
        {
            Id = _editing?.Id,
            ParentId = ParentCombo.SelectedValue as string ?? string.Empty,
            SortId = sortId,
            Name = NameBox.Text.Trim(),
            Code = CodeBox.Text.Trim(),
            Remark = RemarkBox.Text.Trim()
        };

        var err = AclDomainHelper.ValidateDepartmentSave(req);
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
                await _apiClient.AddDepartmentAsync(req);
            }
            else
            {
                await _apiClient.UpdateDepartmentAsync(req);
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
