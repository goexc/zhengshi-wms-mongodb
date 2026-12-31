using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.Linux.App.Modules.Partners;

public enum PartnerKind
{
    Customer,
    Supplier,
    Carrier
}

public sealed record PartnerLedgerTarget(
    PartnerKind Kind,
    string PartnerId,
    string PartnerName,
    string PartnerCode,
    decimal PrimaryBalance,
    decimal SecondaryBalance,
    bool CanAddTransaction);

public sealed record TaxModeOption(string Value, string Label);

public sealed partial class PartnerEditViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly PartnerKind _kind;
    private readonly string? _editingId;

    public bool IsEdit => !string.IsNullOrWhiteSpace(_editingId);
    public bool IsCustomer => _kind == PartnerKind.Customer;
    public bool IsSupplier => _kind == PartnerKind.Supplier;
    public bool IsCarrier => _kind == PartnerKind.Carrier;
    public bool ShowDefaultTaxMode => IsCustomer || IsSupplier;
    public bool ShowOpeningReceivable => IsCustomer && !IsEdit;

    public IReadOnlyList<string> TypeOptions { get; } = PartnerTypes.All;
    public IReadOnlyList<int> SupplierLevelOptions { get; } = [1, 2, 3, 4, 5];
    public IReadOnlyList<TaxModeOption> TaxModeOptions { get; } =
    [
        new(TaxModes.Unset, "未设置（录单时强制确认）"),
        new(TaxModes.Included, "默认含税（需开票）"),
        new(TaxModes.Excluded, "默认未税（不开票）"),
        new(TaxModes.Mixed, "混合（按单确认）")
    ];
    public ObservableCollection<OperatingEntityOption> OperatingEntities { get; } = [];

    [ObservableProperty] private string _selectedType = PartnerTypes.Enterprise;
    [ObservableProperty] private int _selectedLevel = 1;
    [ObservableProperty] private string _code = string.Empty;
    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _legalRepresentative = string.Empty;
    [ObservableProperty] private string _usci = string.Empty;
    [ObservableProperty] private string _manager = string.Empty;
    [ObservableProperty] private string _contact = string.Empty;
    [ObservableProperty] private string _email = string.Empty;
    [ObservableProperty] private string _address = string.Empty;
    [ObservableProperty] private string _remark = string.Empty;
    [ObservableProperty] private string _openingReceivableText = string.Empty;
    [ObservableProperty] private TaxModeOption _selectedTaxMode;
    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private string _errorMessage = string.Empty;

    private readonly string _initialEntityId;

    public string KindLabel => _kind switch
    {
        PartnerKind.Customer => "客户",
        PartnerKind.Supplier => "供应商",
        _ => "承运商"
    };
    public string WindowTitle => IsEdit ? $"编辑{KindLabel}档案 · {Name}" : $"新增{KindLabel}档案";
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public event Action<bool>? RequestClose;

    public PartnerEditViewModel(IWmsApiClient apiClient, CustomerItem? editing)
        : this(apiClient, PartnerKind.Customer, editing?.Id, editing?.OperatingEntityId ?? string.Empty, editing?.DefaultTaxMode)
    {
        if (editing is not null)
        {
            _selectedType = string.IsNullOrWhiteSpace(editing.Type) ? PartnerTypes.Enterprise : editing.Type;
            _code = editing.Code;
            _name = editing.Name;
            _legalRepresentative = editing.LegalRepresentative;
            _usci = editing.UnifiedSocialCreditIdentifier;
            _manager = editing.Manager;
            _contact = editing.Contact;
            _email = editing.Email;
            _address = editing.Address;
            _remark = editing.Remark;
        }
    }

    public PartnerEditViewModel(IWmsApiClient apiClient, SupplierItem? editing)
        : this(apiClient, PartnerKind.Supplier, editing?.Id, editing?.OperatingEntityId ?? string.Empty, editing?.DefaultTaxMode)
    {
        if (editing is not null)
        {
            _selectedType = string.IsNullOrWhiteSpace(editing.Type) ? PartnerTypes.Enterprise : editing.Type;
            _selectedLevel = Math.Clamp(editing.Level > 0 ? editing.Level : 1, 1, 5);
            _code = editing.Code;
            _name = editing.Name;
            _legalRepresentative = editing.LegalRepresentative;
            _usci = editing.UnifiedSocialCreditIdentifier;
            _manager = editing.Manager;
            _contact = editing.Contact;
            _email = editing.Email;
            _address = editing.Address;
            _remark = editing.Remark;
        }
    }

    public PartnerEditViewModel(IWmsApiClient apiClient, CarrierItem? editing)
        : this(apiClient, PartnerKind.Carrier, editing?.Id, editing?.OperatingEntityId ?? string.Empty, null)
    {
        if (editing is not null)
        {
            _selectedType = string.IsNullOrWhiteSpace(editing.Type) ? PartnerTypes.Enterprise : editing.Type;
            _code = editing.Code;
            _name = editing.Name;
            _legalRepresentative = editing.LegalRepresentative;
            _usci = editing.UnifiedSocialCreditIdentifier;
            _manager = editing.Manager;
            _contact = editing.Contact;
            _email = editing.Email;
            _address = editing.Address;
            _remark = editing.Remark;
        }
    }

    private PartnerEditViewModel(IWmsApiClient apiClient, PartnerKind kind, string? editingId, string initialEntityId, string? defaultTaxMode)
    {
        _apiClient = apiClient;
        _kind = kind;
        _editingId = editingId;
        _initialEntityId = initialEntityId;
        var norm = TaxModes.NormalizePartnerDefault(defaultTaxMode);
        _selectedTaxMode = TaxModeOptions.FirstOrDefault(x => x.Value == norm) ?? TaxModeOptions[0];
    }

    public async Task InitializeAsync()
    {
        IsLoading = true;
        try
        {
            var ents = await _apiClient.GetOperatingEntityOptionsAsync(IsEdit ? "all" : "active");
            OperatingEntities.Clear();
            OperatingEntities.Add(new OperatingEntityOption { Id = string.Empty, Name = "不指定默认主体", ShortName = "不指定默认主体" });
            foreach (var e in ents) OperatingEntities.Add(e);

            if (!string.IsNullOrWhiteSpace(_initialEntityId))
            {
                SelectedOperatingEntity = OperatingEntities.FirstOrDefault(e => string.Equals(e.Id, _initialEntityId, StringComparison.Ordinal))
                                          ?? OperatingEntities[0];
            }
            else
            {
                SelectedOperatingEntity = OperatingEntities.FirstOrDefault(e => e.IsDefault) ?? OperatingEntities[0];
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = $"加载经营主体失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsSaving) return;
        ErrorMessage = string.Empty;

        if (string.IsNullOrWhiteSpace(Name))
        {
            ErrorMessage = $"{KindLabel}名称不能为空。";
            return;
        }
        if (string.IsNullOrWhiteSpace(Code))
        {
            ErrorMessage = $"{KindLabel}编码不能为空。";
            return;
        }

        decimal? openingAr = null;
        if (ShowOpeningReceivable && !string.IsNullOrWhiteSpace(OpeningReceivableText))
        {
            if (!decimal.TryParse(OpeningReceivableText.Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed))
            {
                ErrorMessage = "期初应收余额必须为有效数字。";
                return;
            }
            openingAr = parsed;
        }

        var entityId = string.IsNullOrWhiteSpace(SelectedOperatingEntity?.Id) ? null : SelectedOperatingEntity.Id;
        IsSaving = true;
        try
        {
            switch (_kind)
            {
                case PartnerKind.Customer:
                {
                    var req = new CustomerSaveRequest
                    {
                        Id = _editingId,
                        Type = SelectedType,
                        Code = Code.Trim(),
                        Name = Name.Trim(),
                        LegalRepresentative = LegalRepresentative?.Trim() ?? string.Empty,
                        UnifiedSocialCreditIdentifier = Usci?.Trim() ?? string.Empty,
                        Manager = Manager?.Trim() ?? string.Empty,
                        Contact = Contact?.Trim() ?? string.Empty,
                        Email = string.IsNullOrWhiteSpace(Email) ? null : Email.Trim(),
                        Address = string.IsNullOrWhiteSpace(Address) ? null : Address.Trim(),
                        Remark = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim(),
                        ReceivableBalance = openingAr,
                        DefaultTaxMode = SelectedTaxMode.Value,
                        OperatingEntityId = entityId
                    };
                    if (IsEdit) await _apiClient.UpdateCustomerAsync(req);
                    else await _apiClient.AddCustomerAsync(req);
                    break;
                }
                case PartnerKind.Supplier:
                {
                    var req = new SupplierSaveRequest
                    {
                        Id = _editingId,
                        Type = SelectedType,
                        Level = SelectedLevel,
                        Code = Code.Trim(),
                        Name = Name.Trim(),
                        LegalRepresentative = LegalRepresentative?.Trim() ?? string.Empty,
                        UnifiedSocialCreditIdentifier = Usci?.Trim() ?? string.Empty,
                        Manager = Manager?.Trim() ?? string.Empty,
                        Contact = Contact?.Trim() ?? string.Empty,
                        Email = string.IsNullOrWhiteSpace(Email) ? null : Email.Trim(),
                        Address = string.IsNullOrWhiteSpace(Address) ? null : Address.Trim(),
                        Remark = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim(),
                        DefaultTaxMode = SelectedTaxMode.Value,
                        OperatingEntityId = entityId
                    };
                    if (IsEdit) await _apiClient.UpdateSupplierAsync(req);
                    else await _apiClient.AddSupplierAsync(req);
                    break;
                }
                case PartnerKind.Carrier:
                {
                    var req = new CarrierSaveRequest
                    {
                        Id = _editingId,
                        Type = SelectedType,
                        Code = Code.Trim(),
                        Name = Name.Trim(),
                        LegalRepresentative = LegalRepresentative?.Trim() ?? string.Empty,
                        UnifiedSocialCreditIdentifier = Usci?.Trim() ?? string.Empty,
                        Manager = Manager?.Trim() ?? string.Empty,
                        Contact = Contact?.Trim() ?? string.Empty,
                        Email = string.IsNullOrWhiteSpace(Email) ? null : Email.Trim(),
                        Address = string.IsNullOrWhiteSpace(Address) ? null : Address.Trim(),
                        Remark = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim(),
                        OperatingEntityId = entityId
                    };
                    if (IsEdit) await _apiClient.UpdateCarrierAsync(req);
                    else await _apiClient.AddCarrierAsync(req);
                    break;
                }
            }
            RequestClose?.Invoke(true);
        }
        catch (Exception ex)
        {
            ErrorMessage = $"保存{KindLabel}失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        if (!IsSaving) RequestClose?.Invoke(false);
    }
}
