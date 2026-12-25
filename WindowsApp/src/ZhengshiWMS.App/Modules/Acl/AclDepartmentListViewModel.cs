using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Navigation;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Acl;

public sealed class AclDepartmentRowVm
{
    public AclDepartmentRowVm(TreeRowNode<AclDepartmentItem> node)
    {
        Node = node;
        Item = node.Data;
        IndentMargin = new Thickness(node.Depth * 22, 0, 6, 0);
        ExpanderText = node.HasChildren ? (node.IsExpanded ? "▾" : "▸") : "·";
        CreatedAtText = BeijingTime.FormatDateTime(Item.CreatedAt);
        UpdatedAtText = BeijingTime.FormatDateTime(Item.UpdatedAt);
    }

    public TreeRowNode<AclDepartmentItem> Node { get; }
    public AclDepartmentItem Item { get; }
    public string Id => Item.Id;
    public Thickness IndentMargin { get; }
    public bool HasChildren => Node.HasChildren;
    public string ExpanderText { get; }
    public string Name => Item.Name;
    public string Code => string.IsNullOrWhiteSpace(Item.Code) ? "—" : Item.Code;
    public long SortId => Item.SortId;
    public string Remark => string.IsNullOrWhiteSpace(Item.Remark) ? "—" : Item.Remark;
    public string CreatedAtText { get; }
    public string UpdatedAtText { get; }
}

public sealed partial class AclDepartmentListViewModel : ObservableObject, INavigationAware, IRefreshablePage
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly Action<string, bool> _notify;
    private readonly TreeTableAdapter<AclDepartmentItem> _tree = new();
    private List<AclDepartmentItem> _rawRoots = [];
    private bool _initialized;

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _summaryText = "尚未加载部门树";

    public ObservableCollection<AclDepartmentRowVm> Rows { get; } = [];

    public bool CanAdd { get; }
    public bool CanEdit { get; }
    public bool CanDelete { get; }

    public AclDepartmentListViewModel(
        IWmsApiClient apiClient,
        UserSession session,
        IDialogService dialogs,
        Action<string, bool> notify)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _notify = notify;

        var buttons = session.Permissions.Buttons;
        CanAdd = PermissionChecker.CanAddDepartment(buttons);
        CanEdit = PermissionChecker.CanEditDepartment(buttons);
        CanDelete = PermissionChecker.CanDeleteDepartment(buttons);
    }

    public async Task OnNavigatedToAsync(NavigationRequest request)
    {
        if (!_initialized)
        {
            _initialized = true;
            await LoadAsync();
        }
    }

    public Task RefreshPageAsync() => LoadAsync();

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (IsLoading) return;
        IsLoading = true;
        try
        {
            var list = await _apiClient.GetAllDepartmentsAsync();
            _rawRoots = list.ToList();
            _tree.Load(_rawRoots, x => x.Id, x => x.Children, expandAllByDefault: true);
            RebuildVisibleRows();
            SummaryText = $"共 {CountNodes(_rawRoots)} 个部门（顶级 {_rawRoots.Count} 个）";
            _notify($"部门树已刷新：{SummaryText}", false);
        }
        catch (Exception ex)
        {
            SummaryText = $"加载失败：{ApiErrorFormatter.Format(ex)}";
            _notify(SummaryText, true);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void ExpandAll()
    {
        _tree.SetExpandAll(true);
        RebuildVisibleRows();
    }

    [RelayCommand]
    private void CollapseAll()
    {
        _tree.SetExpandAll(false);
        RebuildVisibleRows();
    }

    [RelayCommand]
    private void ToggleExpand(AclDepartmentRowVm? row)
    {
        if (row is null || !row.HasChildren) return;
        if (_tree.ToggleExpand(row.Id))
        {
            RebuildVisibleRows();
        }
    }

    [RelayCommand]
    private async Task AddRootAsync()
    {
        if (!CanAdd) return;
        if (_dialogs.ShowAclDepartmentEditorDialog(_rawRoots, editingDepartment: null, defaultParentId: string.Empty))
        {
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task AddChildAsync(AclDepartmentRowVm? row)
    {
        if (!CanAdd || row is null) return;
        if (_dialogs.ShowAclDepartmentEditorDialog(_rawRoots, editingDepartment: null, defaultParentId: row.Id))
        {
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task EditAsync(AclDepartmentRowVm? row)
    {
        if (!CanEdit || row is null) return;
        if (_dialogs.ShowAclDepartmentEditorDialog(_rawRoots, editingDepartment: row.Item, defaultParentId: row.Item.ParentId))
        {
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task DeleteAsync(AclDepartmentRowVm? row)
    {
        if (!CanDelete || row is null) return;
        if (!_dialogs.Confirm("删除部门", $"确定删除部门「{row.Name}」吗？\r\n若部门下仍有子部门或关联用户，服务端将拦截删除。", warning: true))
        {
            return;
        }
        try
        {
            await _apiClient.RemoveDepartmentAsync(row.Id);
            _notify($"已删除部门「{row.Name}」", false);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("删除失败", ApiErrorFormatter.Format(ex));
        }
    }

    private void RebuildVisibleRows()
    {
        Rows.Clear();
        foreach (var node in _tree.GetVisibleRows())
        {
            Rows.Add(new AclDepartmentRowVm(node));
        }
    }

    private static int CountNodes(IEnumerable<AclDepartmentItem> nodes)
    {
        var count = 0;
        foreach (var n in nodes)
        {
            count++;
            if (n.Children is { Count: > 0 }) count += CountNodes(n.Children);
        }
        return count;
    }
}
