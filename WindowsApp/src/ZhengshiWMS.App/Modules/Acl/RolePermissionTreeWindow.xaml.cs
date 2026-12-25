using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Acl;

public enum RolePermissionTreeKind
{
    Menus,
    Apis
}

public partial class RolePermissionTreeWindow : FluentWindow
{
    private sealed class DisplayNodeRow : ObservableObject
    {
        private bool? _checkState;
        private string _expanderText = "·";

        public required TriStateNode<object> Node { get; init; }
        public string Key => Node.Key;
        public string Label => Node.Label;
        public string SecondaryText => Node.SecondaryText;
        public Thickness IndentMargin => new(Node.Depth * 22, 0, 0, 0);
        public bool HasChildren => Node.HasChildren;
        public bool CanCheck => !Node.IsEmptyContainer;
        public FontWeight LabelFontWeight => HasChildren ? FontWeights.Bold : FontWeights.Normal;

        public string ExpanderText
        {
            get => _expanderText;
            set => SetProperty(ref _expanderText, value);
        }

        public bool? CheckState
        {
            get => _checkState;
            set => SetProperty(ref _checkState, value);
        }

        public void SyncFromNode()
        {
            CheckState = Node.CheckState;
            ExpanderText = Node.HasChildren ? (Node.IsExpanded ? "▾" : "▸") : "·";
        }
    }

    private readonly IWmsApiClient _apiClient;
    private readonly AclRoleItem _role;
    private readonly RolePermissionTreeKind _kind;
    private readonly TriStateCheckTree<object> _tree = new();
    private readonly ObservableCollection<DisplayNodeRow> _visibleRows = [];
    private bool _saving;
    private bool _isClosed;

    public RolePermissionTreeWindow(IWmsApiClient apiClient, AclRoleItem role, RolePermissionTreeKind kind)
    {
        InitializeComponent();
        _apiClient = apiClient;
        _role = role;
        _kind = kind;
        TreeListBox.ItemsSource = _visibleRows;

        var modeTitle = kind == RolePermissionTreeKind.Menus ? "分配菜单与按钮权限" : "分配后端 API 权限";
        Title = $"{modeTitle} · {role.Name}";
        WindowTitleBar.Title = Title;
        SummaryText.Text = "正在加载权限树……";

        Closed += (_, _) => _isClosed = true;
        Loaded += async (_, _) =>
        {
            try
            {
                await LoadAsync();
            }
            catch (Exception ex)
            {
                if (!_isClosed) ShowError($"加载权限树失败：{ApiErrorFormatter.Format(ex)}");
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
        SaveButton.IsEnabled = false;
        try
        {
            if (_kind == RolePermissionTreeKind.Menus)
            {
                var treeTask = _apiClient.GetAllMenusAsync();
                var assignedTask = _apiClient.GetRoleMenusAsync(_role.Id);
                await Task.WhenAll(treeTask, assignedTask);
                if (_isClosed) return;

                _tree.Load(
                    (await treeTask).Cast<object>(),
                    obj => ((MenuNode)obj).Id,
                    obj =>
                    {
                        var m = (MenuNode)obj;
                        var title = !string.IsNullOrWhiteSpace(m.Meta?.Title) ? m.Meta.Title : m.Name;
                        var tag = m.Type == 2 ? "[按钮] " : "[菜单] ";
                        return tag + title;
                    },
                    obj => ((MenuNode)obj).Children.Cast<object>(),
                    await assignedTask,
                    obj =>
                    {
                        var m = (MenuNode)obj;
                        return m.Type == 2
                            ? (m.Meta?.Perms ?? string.Empty)
                            : (string.IsNullOrWhiteSpace(m.Path) ? (m.Meta?.Perms ?? string.Empty) : m.Path);
                    },
                    expandAllByDefault: true,
                    isContainerSelector: null,
                    preserveSelectedParentWithoutCheckedChildren: true);
            }
            else
            {
                var treeTask = _apiClient.GetAllApisAsync();
                var assignedTask = _apiClient.GetRoleApisAsync(_role.Id);
                await Task.WhenAll(treeTask, assignedTask);
                if (_isClosed) return;

                _tree.Load(
                    (await treeTask).Cast<object>(),
                    obj => ((AclApiItem)obj).Id,
                    obj =>
                    {
                        var a = (AclApiItem)obj;
                        return a.Type == 1 ? $"[模块] {a.Name}" : $"{a.Name}";
                    },
                    obj => ((AclApiItem)obj).Children.Cast<object>(),
                    await assignedTask,
                    obj =>
                    {
                        var a = (AclApiItem)obj;
                        return a.Type == 2 ? $"{a.Method} {a.Uri}" : $"共 {a.Children.Count} 项";
                    },
                    expandAllByDefault: true,
                    isContainerSelector: obj => ((AclApiItem)obj).Type == 1,
                    preserveSelectedParentWithoutCheckedChildren: false);
            }

            RebuildRows();
            SaveButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            if (!_isClosed) ShowError($"加载权限树失败：{ApiErrorFormatter.Format(ex)}");
        }
    }

    private void RebuildRows()
    {
        var isSearching = !string.IsNullOrWhiteSpace(SearchBox.Text);
        ExpandAllBtn.IsEnabled = !isSearching;
        CollapseAllBtn.IsEnabled = !isSearching;

        var nodes = _tree.GetVisibleNodes(SearchBox.Text);
        _visibleRows.Clear();
        foreach (var n in nodes)
        {
            var row = new DisplayNodeRow { Node = n };
            row.SyncFromNode();
            _visibleRows.Add(row);
        }
        RefreshSummary();
    }

    private void SyncVisibleRowsInPlace()
    {
        foreach (var row in _visibleRows)
        {
            row.SyncFromNode();
        }
        RefreshSummary();
    }

    private void RefreshSummary()
    {
        var totalSubmit = _tree.GetCheckedAndIndeterminateKeys().Count;
        var leafChecked = _tree.CountCheckedLeaves();
        SummaryText.Text = $"角色「{_role.Name}」：已选叶子 {leafChecked} 项（含半选父节点共提交 {totalSubmit} 项 / 总计 {_tree.TotalNodeCount} 项）";
    }

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e) => RebuildRows();

    private void OnExpandAllClick(object sender, RoutedEventArgs e)
    {
        _tree.SetExpandAll(true);
        RebuildRows();
    }

    private void OnCollapseAllClick(object sender, RoutedEventArgs e)
    {
        _tree.SetExpandAll(false);
        RebuildRows();
    }

    private void OnSelectAllClick(object sender, RoutedEventArgs e)
    {
        _tree.SetAllChecked(true);
        SyncVisibleRowsInPlace();
    }

    private void OnClearAllClick(object sender, RoutedEventArgs e)
    {
        _tree.SetAllChecked(false);
        SyncVisibleRowsInPlace();
    }

    private void OnRowToggleExpandClick(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { DataContext: DisplayNodeRow row } && _tree.ToggleExpand(row.Key))
        {
            RebuildRows();
        }
    }

    private void OnRowCheckClick(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: DisplayNodeRow row } && _tree.ToggleCheck(row.Key))
        {
            // 原地同步 CheckState，避免重建 ItemsSource 丢失滚动条位置与键盘焦点
            SyncVisibleRowsInPlace();
        }
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (_saving) return;
        ErrorBanner.Visibility = Visibility.Collapsed;

        var submitIds = _tree.GetCheckedAndIndeterminateKeys();
        if (submitIds.Count == 0)
        {
            ShowError("请至少勾选 1 项有效权限后再保存（后端接口要求权限列表非空）。");
            return;
        }

        _saving = true;
        SaveButton.IsEnabled = false;
        try
        {
            if (_kind == RolePermissionTreeKind.Menus)
            {
                await _apiClient.AssignRoleMenusAsync(_role.Id, submitIds);
            }
            else
            {
                await _apiClient.AssignRoleApisAsync(_role.Id, submitIds);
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
            if (!_isClosed) SaveButton.IsEnabled = true;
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
