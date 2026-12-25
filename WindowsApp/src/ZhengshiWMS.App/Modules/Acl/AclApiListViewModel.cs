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

public sealed class AclApiRowVm
{
    public AclApiRowVm(TreeRowNode<AclApiItem> node)
    {
        Node = node;
        Item = node.Data;
        IndentMargin = new Thickness(node.Depth * 20, 0, 6, 0);
        ExpanderText = node.HasChildren ? (node.IsExpanded ? "▾" : "▸") : "·";
        IsModule = Item.Type == 1;
        TypeLabel = IsModule ? "模块" : "API";
        MethodText = string.IsNullOrWhiteSpace(Item.Method) ? "—" : Item.Method;
        UriText = string.IsNullOrWhiteSpace(Item.Uri) ? "—" : Item.Uri;
        RemarkText = string.IsNullOrWhiteSpace(Item.Remark) ? "—" : Item.Remark;
    }

    public TreeRowNode<AclApiItem> Node { get; }
    public AclApiItem Item { get; }
    public string Id => Item.Id;
    public Thickness IndentMargin { get; }
    public bool HasChildren => Node.HasChildren;
    public string ExpanderText { get; }
    public bool IsModule { get; }
    public string TypeLabel { get; }
    public string Name => Item.Name;
    public long SortId => Item.SortId;
    public string MethodText { get; }
    public string UriText { get; }
    public string RemarkText { get; }
}

public sealed partial class AclApiListViewModel : ObservableObject, INavigationAware, IRefreshablePage
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly Action<string, bool> _notify;
    private readonly TreeTableAdapter<AclApiItem> _tree = new();
    private List<AclApiItem> _rawRoots = [];
    private bool _initialized;

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _summaryText = "尚未加载 API 目录";

    public ObservableCollection<AclApiRowVm> Rows { get; } = [];

    public bool CanAdd { get; }
    public bool CanEdit { get; }
    public bool CanDelete { get; }

    public AclApiListViewModel(
        IWmsApiClient apiClient,
        UserSession session,
        IDialogService dialogs,
        Action<string, bool> notify)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _notify = notify;

        var buttons = session.Permissions.Buttons;
        CanAdd = PermissionChecker.CanAddApi(buttons);
        CanEdit = PermissionChecker.CanEditApi(buttons);
        CanDelete = PermissionChecker.CanDeleteApi(buttons);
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
            var list = await _apiClient.GetAllApisAsync();
            _rawRoots = list.ToList();
            _tree.Load(_rawRoots, x => x.Id, x => x.Children, expandAllByDefault: false);
            RebuildVisibleRows();
            SummaryText = $"共 {CountNodes(_rawRoots)} 项（顶级模块 {_rawRoots.Count} 个，已按排序号升序）";
            _notify($"API 目录已刷新：{SummaryText}", false);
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
    private void ToggleExpand(AclApiRowVm? row)
    {
        if (row is null || !row.HasChildren) return;
        if (_tree.ToggleExpand(row.Id))
        {
            RebuildVisibleRows();
        }
    }

    [RelayCommand]
    private async Task AddModuleAsync()
    {
        if (!CanAdd) return;
        if (_dialogs.ShowAclApiEditorDialog(_rawRoots, editingApi: null, defaultParentId: string.Empty, defaultType: 1))
        {
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task AddChildAsync(AclApiRowVm? row)
    {
        if (!CanAdd || row is null || !row.IsModule) return;
        if (_dialogs.ShowAclApiEditorDialog(_rawRoots, editingApi: null, defaultParentId: row.Id, defaultType: 2))
        {
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task EditAsync(AclApiRowVm? row)
    {
        if (!CanEdit || row is null) return;
        if (_dialogs.ShowAclApiEditorDialog(_rawRoots, editingApi: row.Item, defaultParentId: row.Item.ParentId, defaultType: row.Item.Type))
        {
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task DeleteAsync(AclApiRowVm? row)
    {
        if (!CanDelete || row is null) return;
        if (row.HasChildren)
        {
            _dialogs.ShowWarning("请先删除子接口", $"模块「{row.Name}」下仍包含子接口，为避免产生孤立节点，请先删除其下全部子项。");
            return;
        }
        if (!_dialogs.Confirm("删除接口节点", $"确定永久删除「{row.Name}」（{row.MethodText} {row.UriText}）吗？", warning: true))
        {
            return;
        }
        try
        {
            await _apiClient.RemoveApiAsync(row.Id);
            _notify($"已删除接口节点「{row.Name}」", false);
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
            Rows.Add(new AclApiRowVm(node));
        }
    }

    private static int CountNodes(IEnumerable<AclApiItem> nodes)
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
