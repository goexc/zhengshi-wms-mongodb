using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;

namespace ZhengshiWMS.Linux.App.Modules.Acl;

public sealed partial class AclUserEditViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly AclUserItem? _editing;

    public bool IsEdit => _editing is not null && !string.IsNullOrWhiteSpace(_editing.Id);
    public IReadOnlyList<string> SexOptions { get; } = AclStatuses.Sexes;
    public IReadOnlyList<string> StatusOptions { get; } = AclStatuses.Editable;
    public ObservableCollection<AclDepartmentItem> Departments { get; } = [];
    public ObservableCollection<AclCheckOptionVm> RoleChoices { get; } = [];

    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _mobile = string.Empty;
    [ObservableProperty] private string _password = string.Empty;
    [ObservableProperty] private string _selectedSex = "男";
    [ObservableProperty] private string _selectedStatus = AclStatuses.Enabled;
    [ObservableProperty] private AclDepartmentItem? _selectedDepartment;
    [ObservableProperty] private string _email = string.Empty;
    [ObservableProperty] private string _remark = string.Empty;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string WindowTitle => IsEdit ? $"编辑用户 · {_editing!.Name}" : "新增系统用户";
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public event Action<bool>? RequestClose;

    public AclUserEditViewModel(IWmsApiClient apiClient, AclUserItem? editing = null)
    {
        _apiClient = apiClient;
        _editing = editing;
        if (editing is not null)
        {
            _name = editing.Name;
            _mobile = editing.Mobile;
            _selectedSex = string.IsNullOrWhiteSpace(editing.Sex) ? "男" : editing.Sex;
            _selectedStatus = string.IsNullOrWhiteSpace(editing.Status) ? AclStatuses.Enabled : editing.Status;
            _email = editing.Email;
            _remark = editing.Remark;
        }
    }

    public async Task InitializeAsync()
    {
        try
        {
            var depTask = _apiClient.GetAllDepartmentsAsync();
            var roleTask = _apiClient.GetRolesListAsync();
            await Task.WhenAll(depTask, roleTask);

            Departments.Clear();
            FlattenDepts(await depTask, 0);
            if (_editing is not null)
                SelectedDepartment = Departments.FirstOrDefault(d => string.Equals(d.Id, _editing.DepartmentId, StringComparison.Ordinal));
            SelectedDepartment ??= Departments.FirstOrDefault();

            var existingRoles = (_editing?.RolesId ?? []).ToHashSet(StringComparer.Ordinal);
            RoleChoices.Clear();
            foreach (var r in await roleTask)
            {
                RoleChoices.Add(new AclCheckOptionVm(r.Id, r.Name, r.Status, 0, existingRoles.Contains(r.Id)));
            }
        }
        catch (Exception ex) { ErrorMessage = $"加载部门或角色失败：{ApiErrorFormatter.Format(ex)}"; }
    }

    private void FlattenDepts(IEnumerable<AclDepartmentItem> nodes, int depth)
    {
        foreach (var n in nodes)
        {
            Departments.Add(new AclDepartmentItem { Id = n.Id, Name = depth > 0 ? $"{new string('　', depth)}├ {n.Name}" : n.Name, Code = n.Code });
            if (n.Children is { Count: > 0 }) FlattenDepts(n.Children, depth + 1);
        }
    }

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsSaving) return;
        ErrorMessage = string.Empty;

        if (string.IsNullOrWhiteSpace(Name)) { ErrorMessage = "姓名不能为空。"; return; }
        if (string.IsNullOrWhiteSpace(Mobile)) { ErrorMessage = "手机号不能为空。"; return; }
        if (!IsEdit && string.IsNullOrWhiteSpace(Password)) { ErrorMessage = "新增用户必须填写初始登录密码。"; return; }
        if (SelectedDepartment is null) { ErrorMessage = "请选择所属部门。"; return; }
        var roleIds = RoleChoices.Where(r => r.IsSelected).Select(r => r.Id).ToList();

        IsSaving = true;
        try
        {
            if (IsEdit && _editing is not null)
            {
                await _apiClient.UpdateUserAsync(new AclUserUpdateRequest
                {
                    Id = _editing.Id,
                    Name = Name.Trim(),
                    Sex = SelectedSex,
                    DepartmentId = SelectedDepartment.Id,
                    RolesId = roleIds,
                    Mobile = Mobile.Trim(),
                    Email = string.IsNullOrWhiteSpace(Email) ? null : Email.Trim(),
                    Status = SelectedStatus,
                    Remark = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim()
                });
            }
            else
            {
                await _apiClient.AddUserAsync(new AclUserAddRequest
                {
                    Name = Name.Trim(),
                    Password = Password.Trim(),
                    Sex = SelectedSex,
                    DepartmentId = SelectedDepartment.Id,
                    RolesId = roleIds,
                    Mobile = Mobile.Trim(),
                    Email = string.IsNullOrWhiteSpace(Email) ? null : Email.Trim(),
                    Status = AclStatuses.Enabled,
                    Remark = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim()
                });
            }
            RequestClose?.Invoke(true);
        }
        catch (Exception ex) { ErrorMessage = $"保存用户失败：{ApiErrorFormatter.Format(ex)}"; }
        finally { IsSaving = false; }
    }

    [RelayCommand] private void Cancel() { if (!IsSaving) RequestClose?.Invoke(false); }
}
