using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Linux.App.Modules.Finance;

namespace ZhengshiWMS.Linux.App.Modules.Acl;

public sealed partial class AclOperatingEntityEditViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly OperatingEntityItem? _editing;

    public bool IsEdit => _editing is not null && !string.IsNullOrWhiteSpace(_editing.Id);
    public IReadOnlyList<FilterChoice> TaxpayerOptions { get; } = TaxpayerTypes.All.Select(t => new FilterChoice(t, TaxpayerTypes.Label(t))).ToList();

    [ObservableProperty] private string _code = string.Empty;
    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _shortName = string.Empty;
    [ObservableProperty] private FilterChoice _selectedTaxpayer;
    [ObservableProperty] private string _usci = string.Empty;
    [ObservableProperty] private string _legalRepresentative = string.Empty;
    [ObservableProperty] private string _contact = string.Empty;
    [ObservableProperty] private string _address = string.Empty;
    [ObservableProperty] private string _bankName = string.Empty;
    [ObservableProperty] private string _bankAccount = string.Empty;
    [ObservableProperty] private string _sortIdText = "1";
    [ObservableProperty] private bool _isDefault;
    [ObservableProperty] private string _remark = string.Empty;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string WindowTitle => IsEdit ? $"编辑我方经营主体 · {_editing!.Name}" : "新增我方经营主体";
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public event Action<bool>? RequestClose;

    public AclOperatingEntityEditViewModel(IWmsApiClient apiClient, OperatingEntityItem? editing = null)
    {
        _apiClient = apiClient;
        _editing = editing;
        _selectedTaxpayer = TaxpayerOptions[0];

        if (editing is not null)
        {
            _code = editing.Code;
            _name = editing.Name;
            _shortName = editing.ShortName;
            _selectedTaxpayer = TaxpayerOptions.FirstOrDefault(x => x.Value == editing.TaxpayerType) ?? TaxpayerOptions[0];
            _usci = editing.UnifiedSocialCreditIdentifier;
            _legalRepresentative = editing.LegalRepresentative;
            _contact = editing.Contact;
            _address = editing.Address;
            _bankName = editing.BankName;
            _bankAccount = editing.BankAccount;
            _sortIdText = editing.SortId.ToString();
            _isDefault = editing.IsDefault;
            _remark = editing.Remark;
        }
    }

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsSaving) return;
        ErrorMessage = string.Empty;
        if (string.IsNullOrWhiteSpace(Name)) { ErrorMessage = "主体全称不能为空。"; return; }
        _ = long.TryParse(SortIdText?.Trim(), out var sortId);

        IsSaving = true;
        try
        {
            var req = new OperatingEntitySaveRequest
            {
                Id = _editing?.Id,
                Code = string.IsNullOrWhiteSpace(Code) ? null : Code.Trim(),
                Name = Name.Trim(),
                ShortName = string.IsNullOrWhiteSpace(ShortName) ? null : ShortName.Trim(),
                TaxpayerType = SelectedTaxpayer.Value,
                UnifiedSocialCreditIdentifier = string.IsNullOrWhiteSpace(Usci) ? null : Usci.Trim(),
                LegalRepresentative = string.IsNullOrWhiteSpace(LegalRepresentative) ? null : LegalRepresentative.Trim(),
                Contact = string.IsNullOrWhiteSpace(Contact) ? null : Contact.Trim(),
                Address = string.IsNullOrWhiteSpace(Address) ? null : Address.Trim(),
                BankName = string.IsNullOrWhiteSpace(BankName) ? null : BankName.Trim(),
                BankAccount = string.IsNullOrWhiteSpace(BankAccount) ? null : BankAccount.Trim(),
                SortId = sortId,
                IsDefault = IsDefault,
                Remark = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim()
            };
            if (IsEdit) await _apiClient.UpdateOperatingEntityAsync(req);
            else await _apiClient.AddOperatingEntityAsync(req);
            RequestClose?.Invoke(true);
        }
        catch (Exception ex) { ErrorMessage = $"保存经营主体失败：{ApiErrorFormatter.Format(ex)}"; }
        finally { IsSaving = false; }
    }

    [RelayCommand] private void Cancel() { if (!IsSaving) RequestClose?.Invoke(false); }
}
