using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Acl;

public partial class AclMenuEditorWindow : FluentWindow
{
    private sealed record MenuTypeOption(long Value, string Label);

    private readonly IWmsApiClient _apiClient;
    private readonly MenuNode? _editing;
    private bool _saving;

    public AclMenuEditorWindow(
        IWmsApiClient apiClient,
        IReadOnlyList<MenuNode> allMenus,
        MenuNode? editingMenu,
        string? defaultParentId)
    {
        InitializeComponent();
        _apiClient = apiClient;
        _editing = editingMenu;

        var isEdit = editingMenu is not null;
        var editLabel = !string.IsNullOrWhiteSpace(editingMenu?.Meta?.Title) ? editingMenu!.Meta!.Title : editingMenu?.Name;
        Title = isEdit ? $"编辑菜单/按钮 · {editLabel}" : "新增菜单 / 按钮";
        WindowTitleBar.Title = Title;

        TypeCombo.ItemsSource = new[]
        {
            new MenuTypeOption(1, "1 · 菜单（目录 / 页面）"),
            new MenuTypeOption(2, "2 · 按钮权限")
        };
        TypeCombo.DisplayMemberPath = "Label";
        TypeCombo.SelectedValuePath = "Value";
        TypeCombo.SelectedValue = isEdit ? editingMenu!.Type : (string.IsNullOrWhiteSpace(defaultParentId) ? 1L : 1L);
        TypeCombo.IsEnabled = !isEdit;

        var parents = new List<TreeSelectOption> { new(string.Empty, "顶级菜单", "（顶级菜单 · 无上级）", 0) };
        parents.AddRange(AclDomainHelper.BuildMenuParentOptions(allMenus, excludeSubtreeId: editingMenu?.Id));
        ParentCombo.ItemsSource = parents;
        ParentCombo.SelectedValue = isEdit ? (editingMenu!.ParentId ?? string.Empty) : (defaultParentId ?? string.Empty);
        if (ParentCombo.SelectedIndex < 0) ParentCombo.SelectedIndex = 0;
        ParentCombo.IsEnabled = !isEdit;

        if (isEdit)
        {
            TitleBox.Text = editingMenu!.Meta?.Title ?? string.Empty;
            NameBox.Text = editingMenu.Name;
            PathBox.Text = editingMenu.Path;
            ComponentBox.Text = editingMenu.Component;
            PermsBox.Text = editingMenu.Meta?.Perms ?? string.Empty;
            SortBox.Text = editingMenu.SortId.ToString();
            IconBox.Text = string.IsNullOrWhiteSpace(editingMenu.Meta?.Icon) ? "Setting" : editingMenu.Meta!.Icon;
            HiddenCheck.IsChecked = editingMenu.Meta?.Hidden ?? false;
            FixedCheck.IsChecked = editingMenu.Meta?.Fixed ?? false;
            FullCheck.IsChecked = editingMenu.Meta?.IsFull ?? false;
            RemarkBox.Text = editingMenu.Remark;
        }

        ApplyTypeToggle();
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

    private void OnTypeSelectionChanged(object sender, SelectionChangedEventArgs e) => ApplyTypeToggle();

    private void ApplyTypeToggle()
    {
        var isMenu = (TypeCombo.SelectedValue as long? ?? 1L) == 1L;
        PathBox.IsEnabled = isMenu;
        ComponentBox.IsEnabled = isMenu;
        FixedCheck.IsEnabled = isMenu;
        TitleBox.IsEnabled = isMenu;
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

        var type = TypeCombo.SelectedValue as long? ?? 1L;
        var parentId = ParentCombo.SelectedValue as string ?? string.Empty;

        // 注意：go-zero 路由直接绑定 base.api Menu，非 optional 字段必须传非 null 字符串/布尔值
        var payload = new MenuNode
        {
            Id = _editing?.Id ?? string.Empty,
            Type = type,
            SortId = sortId,
            ParentId = parentId,
            Path = type == 1 ? PathBox.Text.Trim() : string.Empty,
            Name = NameBox.Text.Trim(),
            Component = type == 1 ? ComponentBox.Text.Trim() : string.Empty,
            Remark = RemarkBox.Text.Trim(),
            Meta = new MenuMeta
            {
                Title = type == 1
                    ? TitleBox.Text.Trim()
                    : (!string.IsNullOrWhiteSpace(_editing?.Meta?.Title) ? _editing!.Meta!.Title : NameBox.Text.Trim()),
                Icon = IconBox.Text.Trim(),
                Transition = _editing?.Meta?.Transition ?? string.Empty,
                Hidden = HiddenCheck.IsChecked == true,
                Fixed = type == 1 && FixedCheck.IsChecked == true,
                IsFull = FullCheck.IsChecked == true,
                Perms = PermsBox.Text.Trim()
            }
        };

        var err = AclDomainHelper.ValidateMenuSave(payload);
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
                await _apiClient.AddMenuAsync(payload);
            }
            else
            {
                await _apiClient.UpdateMenuAsync(payload);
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
