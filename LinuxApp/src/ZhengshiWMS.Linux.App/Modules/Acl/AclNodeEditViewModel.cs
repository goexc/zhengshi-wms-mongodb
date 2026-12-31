using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;

namespace ZhengshiWMS.Linux.App.Modules.Acl;

public enum AclTreeKind
{
    Menu,
    Api,
    Department
}

public sealed partial class AclNodeEditViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    public AclTreeKind Kind { get; }
    private readonly string? _editingId;
    private readonly string _parentId;

    public bool IsMenu => Kind == AclTreeKind.Menu;
    public bool IsApi => Kind == AclTreeKind.Api;
    public bool IsDepartment => Kind == AclTreeKind.Department;
    public bool IsEdit => !string.IsNullOrWhiteSpace(_editingId);

    public IReadOnlyList<string> HttpMethods { get; } = AclHttpMethods.All;
    public IReadOnlyList<long> NodeTypeOptions { get; } = [0, 1, 2];

    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _codeOrPath = string.Empty;
    [ObservableProperty] private string _componentOrMethod = "GET";
    [ObservableProperty] private string _perms = string.Empty;
    [ObservableProperty] private long _nodeType = 1;
    [ObservableProperty] private string _sortIdText = "1";
    [ObservableProperty] private bool _hidden;
    [ObservableProperty] private string _remark = string.Empty;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string KindLabel => Kind switch { AclTreeKind.Menu => "菜单/按钮", AclTreeKind.Api => "接口", _ => "部门" };
    public string WindowTitle => IsEdit ? $"编辑{KindLabel} · {Name}" : $"新增{KindLabel}";
    public string CodeOrPathLabel => Kind switch { AclTreeKind.Menu => "路由 Path", AclTreeKind.Api => "接口 URI（如 /outbound/list）", _ => "部门编码（必填）" };
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public event Action<bool>? RequestClose;

    public AclNodeEditViewModel(IWmsApiClient apiClient, AclTreeKind kind, string parentId, MenuNode? menu = null, AclApiItem? api = null, AclDepartmentItem? dept = null)
    {
        _apiClient = apiClient;
        Kind = kind;
        _parentId = parentId ?? string.Empty;

        if (menu is not null)
        {
            _editingId = menu.Id;
            _parentId = menu.ParentId ?? string.Empty;
            _name = !string.IsNullOrWhiteSpace(menu.Meta?.Title) ? menu.Meta.Title : menu.Name;
            _codeOrPath = menu.Path ?? string.Empty;
            _componentOrMethod = menu.Component ?? string.Empty;
            _perms = menu.Meta?.Perms ?? string.Empty;
            _nodeType = menu.Type;
            _sortIdText = menu.SortId.ToString();
            _hidden = menu.Meta?.Hidden ?? false;
            _remark = menu.Remark ?? string.Empty;
        }
        else if (api is not null)
        {
            _editingId = api.Id;
            _parentId = api.ParentId ?? string.Empty;
            _name = api.Name;
            _codeOrPath = api.Uri;
            _componentOrMethod = string.IsNullOrWhiteSpace(api.Method) ? "GET" : api.Method;
            _nodeType = api.Type;
            _sortIdText = api.SortId.ToString();
            _remark = api.Remark;
        }
        else if (dept is not null)
        {
            _editingId = dept.Id;
            _parentId = dept.ParentId ?? string.Empty;
            _name = dept.Name;
            _codeOrPath = dept.Code;
            _sortIdText = dept.SortId.ToString();
            _remark = dept.Remark;
        }
        else if (kind == AclTreeKind.Menu)
        {
            _componentOrMethod = string.Empty;
        }
    }

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsSaving) return;
        ErrorMessage = string.Empty;
        if (string.IsNullOrWhiteSpace(Name)) { ErrorMessage = "名称不能为空。"; return; }
        _ = long.TryParse(SortIdText?.Trim(), out var sortId);

        IsSaving = true;
        try
        {
            switch (Kind)
            {
                case AclTreeKind.Menu:
                {
                    var node = new MenuNode
                    {
                        Id = _editingId ?? string.Empty,
                        ParentId = _parentId,
                        Type = NodeType,
                        SortId = sortId,
                        Name = Name.Trim(),
                        Path = CodeOrPath?.Trim() ?? string.Empty,
                        Component = ComponentOrMethod?.Trim() ?? string.Empty,
                        Remark = Remark?.Trim() ?? string.Empty,
                        Meta = new MenuMeta { Title = Name.Trim(), Perms = Perms?.Trim() ?? string.Empty, Hidden = Hidden }
                    };
                    if (IsEdit) await _apiClient.UpdateMenuAsync(node);
                    else await _apiClient.AddMenuAsync(node);
                    break;
                }
                case AclTreeKind.Api:
                {
                    var req = new AclApiSaveRequest
                    {
                        Id = _editingId,
                        ParentId = _parentId,
                        Type = NodeType,
                        SortId = sortId,
                        Name = Name.Trim(),
                        Uri = CodeOrPath?.Trim() ?? string.Empty,
                        Method = ComponentOrMethod?.Trim() ?? string.Empty,
                        Remark = Remark?.Trim() ?? string.Empty
                    };
                    if (IsEdit) await _apiClient.UpdateApiAsync(req);
                    else await _apiClient.AddApiAsync(req);
                    break;
                }
                case AclTreeKind.Department:
                {
                    var req = new AclDepartmentSaveRequest
                    {
                        Id = _editingId,
                        ParentId = _parentId,
                        SortId = sortId,
                        Name = Name.Trim(),
                        Code = CodeOrPath?.Trim() ?? string.Empty,
                        Remark = Remark?.Trim() ?? string.Empty
                    };
                    if (IsEdit) await _apiClient.UpdateDepartmentAsync(req);
                    else await _apiClient.AddDepartmentAsync(req);
                    break;
                }
            }
            RequestClose?.Invoke(true);
        }
        catch (Exception ex) { ErrorMessage = $"保存失败：{ApiErrorFormatter.Format(ex)}"; }
        finally { IsSaving = false; }
    }

    [RelayCommand] private void Cancel() { if (!IsSaving) RequestClose?.Invoke(false); }
}
