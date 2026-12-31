using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Navigation;
using ZhengshiWMS.Linux.App.Services;

namespace ZhengshiWMS.Linux.App.Modules.Acl;

public sealed class AclTreeRowVm
{
    public string Id { get; }
    public string Name { get; }
    public string IndentedName { get; }
    public string SecondaryText { get; }
    public string BadgeText { get; }
    public long SortId { get; }
    public string Remark { get; }
    public MenuNode? RawMenu { get; }
    public AclApiItem? RawApi { get; }
    public AclDepartmentItem? RawDept { get; }

    public AclTreeRowVm(string id, string name, int depth, string secondary, string badge, long sortId, string remark, MenuNode? menu = null, AclApiItem? api = null, AclDepartmentItem? dept = null)
    {
        Id = id;
        Name = name;
        IndentedName = depth > 0 ? $"{new string('　', depth)}├ {name}" : name;
        SecondaryText = secondary;
        BadgeText = badge;
        SortId = sortId;
        Remark = remark;
        RawMenu = menu;
        RawApi = api;
        RawDept = dept;
    }
}

public abstract partial class AclTreeDirectoryViewModelBase : ObservableObject, INavigationAware, IRefreshablePage
{
    protected readonly IWmsApiClient ApiClient;
    protected readonly ILinuxDialogService Dialogs;
    protected readonly Action<string, bool> OnNotify;

    public AclTreeKind Kind { get; }
    public ObservableCollection<AclTreeRowVm> Rows { get; } = [];
    [ObservableProperty] private string _keyword = string.Empty;
    [ObservableProperty] private bool _isLoading;

    private List<AclTreeRowVm> _allRows = [];

    public string KindLabel => Kind switch { AclTreeKind.Menu => "菜单", AclTreeKind.Api => "接口", _ => "部门" };
    public string AddRootText => $"+ 新增顶级{KindLabel}";
    public string SecondaryHeader => Kind switch { AclTreeKind.Menu => "路由 / 权限标识", AclTreeKind.Api => "接口 URI", _ => "部门编码" };
    public string BadgeHeader => Kind switch { AclTreeKind.Menu => "类型", AclTreeKind.Api => "方法", _ => "排序" };

    public bool CanAdd { get; }
    public bool CanEdit { get; }
    public bool CanDelete { get; }

    protected AclTreeDirectoryViewModelBase(AclTreeKind kind, IWmsApiClient apiClient, UserSession session, ILinuxDialogService dialogs, Action<string, bool> onNotify)
    {
        Kind = kind;
        ApiClient = apiClient;
        Dialogs = dialogs;
        OnNotify = onNotify;
        var btns = session.Permissions.Buttons;
        switch (kind)
        {
            case AclTreeKind.Menu:
                CanAdd = PermissionChecker.CanAddMenu(btns);
                CanEdit = PermissionChecker.CanEditMenu(btns);
                CanDelete = PermissionChecker.CanDeleteMenu(btns);
                break;
            case AclTreeKind.Api:
                CanAdd = PermissionChecker.CanAddApi(btns);
                CanEdit = PermissionChecker.CanEditApi(btns);
                CanDelete = PermissionChecker.CanDeleteApi(btns);
                break;
            default:
                CanAdd = PermissionChecker.CanAddDepartment(btns);
                CanEdit = PermissionChecker.CanEditDepartment(btns);
                CanDelete = PermissionChecker.CanDeleteDepartment(btns);
                break;
        }
    }

    partial void OnKeywordChanged(string value) => ApplyFilter();

    public async Task OnNavigatedToAsync(NavigationRequest request) { if (_allRows.Count == 0) await LoadAsync(); }
    public Task RefreshPageAsync() => LoadAsync();

    [RelayCommand] private Task RefreshAsync() => LoadAsync();
    [RelayCommand] private async Task AddRootAsync() { if (CanAdd && await Dialogs.ShowAclNodeEditDialogAsync(Kind, string.Empty, null, null, null)) { OnNotify($"已新增{KindLabel}", false); await LoadAsync(); } }
    [RelayCommand] private async Task AddChildAsync(AclTreeRowVm? row) { if (row is not null && CanAdd && await Dialogs.ShowAclNodeEditDialogAsync(Kind, row.Id, null, null, null)) { OnNotify($"已新增下级{KindLabel}", false); await LoadAsync(); } }
    [RelayCommand] private async Task EditRowAsync(AclTreeRowVm? row) { if (row is not null && CanEdit && await Dialogs.ShowAclNodeEditDialogAsync(Kind, string.Empty, row.RawMenu, row.RawApi, row.RawDept)) { OnNotify($"{KindLabel}「{row.Name}」已更新", false); await LoadAsync(); } }

    [RelayCommand]
    private async Task DeleteRowAsync(AclTreeRowVm? row)
    {
        if (row is null || !CanDelete) return;
        if (!await Dialogs.ConfirmAsync($"删除{KindLabel}", $"确定删除{KindLabel}「{row.Name}」吗？", warning: true)) return;
        try
        {
            switch (Kind)
            {
                case AclTreeKind.Menu: await ApiClient.RemoveMenuAsync(row.Id); break;
                case AclTreeKind.Api: await ApiClient.RemoveApiAsync(row.Id); break;
                default: await ApiClient.RemoveDepartmentAsync(row.Id); break;
            }
            OnNotify($"已删除{KindLabel}「{row.Name}」", false);
            await LoadAsync();
        }
        catch (Exception ex) { await Dialogs.ShowErrorAsync("删除失败", ApiErrorFormatter.Format(ex)); }
    }

    private async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var list = new List<AclTreeRowVm>();
            switch (Kind)
            {
                case AclTreeKind.Menu:
                    FlattenMenus(await ApiClient.GetAllMenusAsync(), 0, list);
                    break;
                case AclTreeKind.Api:
                    FlattenApis(await ApiClient.GetAllApisAsync(), 0, list);
                    break;
                default:
                    FlattenDepts(await ApiClient.GetAllDepartmentsAsync(), 0, list);
                    break;
            }
            _allRows = list;
            ApplyFilter();
        }
        catch (Exception ex) { OnNotify($"加载{KindLabel}树失败：{ApiErrorFormatter.Format(ex)}", true); }
        finally { IsLoading = false; }
    }

    private void ApplyFilter()
    {
        var kw = Keyword?.Trim() ?? string.Empty;
        Rows.Clear();
        foreach (var r in _allRows)
        {
            if (string.IsNullOrEmpty(kw)
                || r.Name.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || r.SecondaryText.Contains(kw, StringComparison.OrdinalIgnoreCase))
            {
                Rows.Add(r);
            }
        }
    }

    private static void FlattenMenus(IEnumerable<MenuNode> nodes, int depth, List<AclTreeRowVm> dst)
    {
        foreach (var n in nodes)
        {
            var title = !string.IsNullOrWhiteSpace(n.Meta?.Title) ? n.Meta.Title : n.Name;
            var sec = !string.IsNullOrWhiteSpace(n.Meta?.Perms) ? $"{n.Path} [{n.Meta.Perms}]".Trim() : n.Path;
            var badge = n.Type switch { 0 => "目录", 2 => "按钮", _ => "菜单" };
            dst.Add(new AclTreeRowVm(n.Id, title, depth, sec ?? string.Empty, badge, n.SortId, n.Remark ?? string.Empty, menu: n));
            if (n.Children is { Count: > 0 }) FlattenMenus(n.Children, depth + 1, dst);
        }
    }

    private static void FlattenApis(IEnumerable<AclApiItem> nodes, int depth, List<AclTreeRowVm> dst)
    {
        foreach (var n in nodes)
        {
            dst.Add(new AclTreeRowVm(n.Id, n.Name, depth, n.Uri, string.IsNullOrWhiteSpace(n.Method) ? "分组" : n.Method, n.SortId, n.Remark, api: n));
            if (n.Children is { Count: > 0 }) FlattenApis(n.Children, depth + 1, dst);
        }
    }

    private static void FlattenDepts(IEnumerable<AclDepartmentItem> nodes, int depth, List<AclTreeRowVm> dst)
    {
        foreach (var n in nodes)
        {
            dst.Add(new AclTreeRowVm(n.Id, n.Name, depth, n.Code, n.SortId.ToString(), n.SortId, n.Remark, dept: n));
            if (n.Children is { Count: > 0 }) FlattenDepts(n.Children, depth + 1, dst);
        }
    }
}

public sealed class AclMenuViewModel(IWmsApiClient apiClient, UserSession session, ILinuxDialogService dialogs, Action<string, bool> onNotify)
    : AclTreeDirectoryViewModelBase(AclTreeKind.Menu, apiClient, session, dialogs, onNotify);

public sealed class AclApiViewModel(IWmsApiClient apiClient, UserSession session, ILinuxDialogService dialogs, Action<string, bool> onNotify)
    : AclTreeDirectoryViewModelBase(AclTreeKind.Api, apiClient, session, dialogs, onNotify);

public sealed class AclDepartmentViewModel(IWmsApiClient apiClient, UserSession session, ILinuxDialogService dialogs, Action<string, bool> onNotify)
    : AclTreeDirectoryViewModelBase(AclTreeKind.Department, apiClient, session, dialogs, onNotify);
