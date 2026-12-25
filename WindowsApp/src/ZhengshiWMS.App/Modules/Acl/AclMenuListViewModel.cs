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

public sealed class AclMenuRowVm
{
    public AclMenuRowVm(TreeRowNode<MenuNode> node)
    {
        Node = node;
        Item = node.Data;
        IndentMargin = new Thickness(node.Depth * 20, 0, 6, 0);
        ExpanderText = node.HasChildren ? (node.IsExpanded ? "▾" : "▸") : "·";
        IsMenuType = Item.Type == 1;
        TypeLabel = IsMenuType ? "菜单" : "按钮";
        DisplayTitle = !string.IsNullOrWhiteSpace(Item.Meta?.Title) ? Item.Meta.Title : Item.Name;
        FlagsText = IsMenuType
            ? string.Join(" ", new[]
              {
                  Item.Meta?.Hidden == true ? "隐藏" : null,
                  Item.Meta?.Fixed == true ? "固定" : null,
                  Item.Meta?.IsFull == true ? "全屏" : null
              }.Where(x => x is not null))
            : "—";
        if (string.IsNullOrEmpty(FlagsText)) FlagsText = "正常";
    }

    public TreeRowNode<MenuNode> Node { get; }
    public MenuNode Item { get; }
    public string Id => Item.Id;
    public Thickness IndentMargin { get; }
    public bool HasChildren => Node.HasChildren;
    public string ExpanderText { get; }
    public bool IsMenuType { get; }
    public string TypeLabel { get; }
    public string DisplayTitle { get; }
    public string RouteName => string.IsNullOrWhiteSpace(Item.Name) ? "—" : Item.Name;
    public long SortId => Item.SortId;
    public string Path => string.IsNullOrWhiteSpace(Item.Path) ? "—" : Item.Path;
    public string Component => string.IsNullOrWhiteSpace(Item.Component) ? "—" : Item.Component;
    public string Perms => string.IsNullOrWhiteSpace(Item.Meta?.Perms) ? "—" : Item.Meta!.Perms;
    public string Icon => string.IsNullOrWhiteSpace(Item.Meta?.Icon) ? "—" : Item.Meta!.Icon;
    public string FlagsText { get; }
}

public sealed partial class AclMenuListViewModel : ObservableObject, INavigationAware, IRefreshablePage
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly Action<string, bool> _notify;
    private readonly TreeTableAdapter<MenuNode> _tree = new();
    private List<MenuNode> _rawRoots = [];
    private bool _initialized;

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _summaryText = "尚未加载菜单树";

    public ObservableCollection<AclMenuRowVm> Rows { get; } = [];

    public bool CanAdd { get; }
    public bool CanEdit { get; }
    public bool CanDelete { get; }

    public AclMenuListViewModel(
        IWmsApiClient apiClient,
        UserSession session,
        IDialogService dialogs,
        Action<string, bool> notify)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _notify = notify;

        var buttons = session.Permissions.Buttons;
        CanAdd = PermissionChecker.CanAddMenu(buttons);
        CanEdit = PermissionChecker.CanEditMenu(buttons);
        CanDelete = PermissionChecker.CanDeleteMenu(buttons);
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
            var list = await _apiClient.GetAllMenusAsync();
            _rawRoots = list.ToList();
            _tree.Load(_rawRoots, x => x.Id, x => x.Children, expandAllByDefault: false);
            RebuildVisibleRows();
            SummaryText = $"共 {CountNodes(_rawRoots)} 项（顶级菜单 {_rawRoots.Count} 个）";
            _notify($"菜单树已刷新：{SummaryText}", false);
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
    private void ToggleExpand(AclMenuRowVm? row)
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
        if (_dialogs.ShowAclMenuEditorDialog(_rawRoots, editingMenu: null, defaultParentId: string.Empty))
        {
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task AddChildAsync(AclMenuRowVm? row)
    {
        if (!CanAdd || row is null || !row.IsMenuType) return;
        if (_dialogs.ShowAclMenuEditorDialog(_rawRoots, editingMenu: null, defaultParentId: row.Id))
        {
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task EditAsync(AclMenuRowVm? row)
    {
        if (!CanEdit || row is null) return;
        if (_dialogs.ShowAclMenuEditorDialog(_rawRoots, editingMenu: row.Item, defaultParentId: row.Item.ParentId))
        {
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task DeleteAsync(AclMenuRowVm? row)
    {
        if (!CanDelete || row is null) return;
        if (!_dialogs.Confirm("删除菜单/按钮", $"确定删除「{row.DisplayTitle}」吗？\r\n若节点下仍有子菜单或按钮，服务端将拦截删除。", warning: true))
        {
            return;
        }
        try
        {
            await _apiClient.RemoveMenuAsync(row.Id);
            _notify($"已删除「{row.DisplayTitle}」", false);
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
            Rows.Add(new AclMenuRowVm(node));
        }
    }

    private static int CountNodes(IEnumerable<MenuNode> nodes)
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
