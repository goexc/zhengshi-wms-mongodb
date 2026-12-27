using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Partners;

public enum PartnerKind
{
    Customer,
    Supplier,
    Carrier
}

public sealed record TaxModeOption(string Value, string Label);
public sealed record SupplierLevelOption(int Value, string Label);

public sealed partial class PartnerEditorViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;

    public PartnerKind Kind { get; }
    public string? EditingId { get; }
    public bool IsEditMode => !string.IsNullOrWhiteSpace(EditingId);

    public string WindowTitle => (Kind, IsEditMode) switch
    {
        (PartnerKind.Customer, false) => "新增客户",
        (PartnerKind.Customer, true) => "编辑客户档案",
        (PartnerKind.Supplier, false) => "新增供应商",
        (PartnerKind.Supplier, true) => "编辑供应商档案",
        (PartnerKind.Carrier, false) => "新增承运商",
        _ => "编辑承运商档案"
    };

    public string KindLabel => Kind switch
    {
        PartnerKind.Customer => "客户",
        PartnerKind.Supplier => "供应商",
        _ => "承运商"
    };

    public bool ShowLevelField => Kind == PartnerKind.Supplier;
    public bool ShowTaxModeField => Kind is PartnerKind.Customer or PartnerKind.Supplier;
    public bool ShowOpeningReceivableField => Kind == PartnerKind.Customer && !IsEditMode;
    public string CreditIdLabel => Kind == PartnerKind.Customer && string.Equals(PartnerType, PartnerTypes.Personal, StringComparison.Ordinal)
        ? "身份证号码"
        : "统一社会信用代码";

    public IReadOnlyList<string> TypeOptions => PartnerTypes.All;
    public IReadOnlyList<SupplierLevelOption> LevelOptions { get; } =
    [
        new(1, "一级供应商"),
        new(2, "二级供应商"),
        new(3, "三级供应商")
    ];

    public IReadOnlyList<TaxModeOption> TaxModeOptions { get; } =
    [
        new(TaxModes.Unset, "未设置（录单/核价时需显性选择并二次确认）"),
        new(TaxModes.Included, "默认含税（需开票，单张可随时切换）"),
        new(TaxModes.Excluded, "默认未税（不开票，单张可随时切换）"),
        new(TaxModes.Mixed, "混合（按单确认，既有含税又有未税）")
    ];

    public ObservableCollection<OperatingEntityOption> OperatingEntities { get; } = [];

    [ObservableProperty] private string _partnerType = PartnerTypes.Enterprise;
    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _code = string.Empty;
    [ObservableProperty] private string _legalRepresentative = string.Empty;
    [ObservableProperty] private string _unifiedSocialCreditIdentifier = string.Empty;
    [ObservableProperty] private string _manager = string.Empty;
    [ObservableProperty] private string _contact = string.Empty;
    [ObservableProperty] private string _email = string.Empty;
    [ObservableProperty] private string _address = string.Empty;
    [ObservableProperty] private string _image = string.Empty;
    [ObservableProperty] private string _remark = string.Empty;
    [ObservableProperty] private int _supplierLevel = 1;
    [ObservableProperty] private string _defaultTaxMode = TaxModes.Unset;
    [ObservableProperty] private string _openingReceivableText = "0";
    [ObservableProperty] private string _selectedOperatingEntityId = string.Empty;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _errorMessage = string.Empty;

    private readonly string _initialEntityId;
    private readonly string _initialEntityName;
    private readonly string _initialEntityShortName;

    public event Action? Saved;

    public PartnerEditorViewModel(
        IWmsApiClient apiClient,
        IDialogService dialogs,
        PartnerKind kind,
        CustomerItem? editingCustomer = null,
        SupplierItem? editingSupplier = null,
        CarrierItem? editingCarrier = null)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        Kind = kind;

        if (kind == PartnerKind.Customer && editingCustomer is not null)
        {
            EditingId = editingCustomer.Id;
            PartnerType = string.IsNullOrWhiteSpace(editingCustomer.Type) ? PartnerTypes.Enterprise : editingCustomer.Type;
            Name = editingCustomer.Name;
            Code = editingCustomer.Code;
            LegalRepresentative = editingCustomer.LegalRepresentative;
            UnifiedSocialCreditIdentifier = editingCustomer.UnifiedSocialCreditIdentifier;
            Manager = editingCustomer.Manager;
            Contact = editingCustomer.Contact;
            Email = editingCustomer.Email;
            Address = editingCustomer.Address;
            Image = editingCustomer.Image;
            Remark = editingCustomer.Remark;
            DefaultTaxMode = TaxModes.NormalizePartnerDefault(editingCustomer.DefaultTaxMode);
            _initialEntityId = editingCustomer.OperatingEntityId;
            _initialEntityName = editingCustomer.OperatingEntityName;
            _initialEntityShortName = editingCustomer.OperatingEntityShortName;
        }
        else if (kind == PartnerKind.Supplier && editingSupplier is not null)
        {
            EditingId = editingSupplier.Id;
            PartnerType = string.IsNullOrWhiteSpace(editingSupplier.Type) ? PartnerTypes.Enterprise : editingSupplier.Type;
            Name = editingSupplier.Name;
            Code = editingSupplier.Code;
            LegalRepresentative = editingSupplier.LegalRepresentative;
            UnifiedSocialCreditIdentifier = editingSupplier.UnifiedSocialCreditIdentifier;
            Manager = editingSupplier.Manager;
            Contact = editingSupplier.Contact;
            Email = editingSupplier.Email;
            Address = editingSupplier.Address;
            Image = editingSupplier.Image;
            Remark = editingSupplier.Remark;
            SupplierLevel = editingSupplier.Level is >= 1 and <= 3 ? editingSupplier.Level : 1;
            DefaultTaxMode = TaxModes.NormalizePartnerDefault(editingSupplier.DefaultTaxMode);
            _initialEntityId = editingSupplier.OperatingEntityId;
            _initialEntityName = editingSupplier.OperatingEntityName;
            _initialEntityShortName = editingSupplier.OperatingEntityShortName;
        }
        else if (kind == PartnerKind.Carrier && editingCarrier is not null)
        {
            EditingId = editingCarrier.Id;
            PartnerType = string.IsNullOrWhiteSpace(editingCarrier.Type) ? PartnerTypes.Enterprise : editingCarrier.Type;
            Name = editingCarrier.Name;
            Code = editingCarrier.Code;
            LegalRepresentative = editingCarrier.LegalRepresentative;
            UnifiedSocialCreditIdentifier = editingCarrier.UnifiedSocialCreditIdentifier;
            Manager = editingCarrier.Manager;
            Contact = editingCarrier.Contact;
            Email = editingCarrier.Email;
            Address = editingCarrier.Address;
            Image = editingCarrier.Image;
            Remark = editingCarrier.Remark;
            _initialEntityId = editingCarrier.OperatingEntityId;
            _initialEntityName = editingCarrier.OperatingEntityName;
            _initialEntityShortName = editingCarrier.OperatingEntityShortName;
        }
        else
        {
            _initialEntityId = string.Empty;
            _initialEntityName = string.Empty;
            _initialEntityShortName = string.Empty;
        }

        SelectedOperatingEntityId = _initialEntityId;
    }

    partial void OnPartnerTypeChanged(string value)
    {
        OnPropertyChanged(nameof(CreditIdLabel));
    }

    public async Task InitializeAsync()
    {
        try
        {
            var options = await _apiClient.GetOperatingEntityOptionsAsync("active");
            OperatingEntities.Clear();
            OperatingEntities.Add(new OperatingEntityOption { Id = string.Empty, Name = "不指定（跟随系统默认主体）" });
            foreach (var opt in options)
            {
                OperatingEntities.Add(opt);
            }

            if (IsEditMode && !string.IsNullOrWhiteSpace(_initialEntityId)
                && OperatingEntities.All(x => !string.Equals(x.Id, _initialEntityId, StringComparison.Ordinal)))
            {
                OperatingEntities.Add(new OperatingEntityOption
                {
                    Id = _initialEntityId,
                    Name = string.IsNullOrWhiteSpace(_initialEntityName) ? _initialEntityId : _initialEntityName,
                    ShortName = _initialEntityShortName,
                    Status = "disabled"
                });
            }

            if (!IsEditMode && string.IsNullOrWhiteSpace(SelectedOperatingEntityId))
            {
                var def = options.FirstOrDefault(x => x.IsDefault) ?? options.FirstOrDefault();
                if (def is not null)
                {
                    SelectedOperatingEntityId = def.Id;
                }
            }
            else
            {
                SelectedOperatingEntityId = _initialEntityId;
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = $"加载我方经营主体失败：{ApiErrorFormatter.Format(ex)}";
        }
    }

    [RelayCommand]
    private async Task UploadLogoAsync()
    {
        var files = _dialogs.PickImageFiles($"选择{KindLabel}Logo/证照图片");
        if (files is null || files.Count == 0) return;

        IsBusy = true;
        ErrorMessage = string.Empty;
        try
        {
            Image = await _apiClient.UploadScopedImageAsync(files[0], string.Empty);
        }
        catch (Exception ex)
        {
            ErrorMessage = $"图片上传失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ClearLogo()
    {
        Image = string.Empty;
    }

    [RelayCommand]
    private void PreviewLogo()
    {
        if (!string.IsNullOrWhiteSpace(Image))
        {
            _dialogs.ShowAttachments($"{KindLabel}图片预览", [Image]);
        }
    }

    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(PartnerType) || !PartnerTypes.All.Contains(PartnerType.Trim(), StringComparer.Ordinal))
        {
            return $"请选择有效的{KindLabel}类型。";
        }
        if (string.IsNullOrWhiteSpace(Name))
        {
            return $"请输入{KindLabel}名称。";
        }
        var codeTrim = (Code ?? string.Empty).Trim();
        if (codeTrim.Length is < 6 or > 32)
        {
            return $"{KindLabel}编号长度须为 6 ～ 32 位字符。";
        }
        if (string.IsNullOrWhiteSpace(LegalRepresentative))
        {
            return "请输入法定代表人。";
        }
        var creditTrim = (UnifiedSocialCreditIdentifier ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(creditTrim) || creditTrim.Length > 18)
        {
            return $"请输入有效的{CreditIdLabel}（不超过 18 位）。";
        }
        if (!FinanceDomainHelper.IsValidMobileOrEmpty(Contact))
        {
            return "请输入有效的 11 位中国大陆手机号。";
        }
        if (!FinanceDomainHelper.IsValidEmailOrEmpty(Email))
        {
            return "Email 格式不正确。";
        }
        if ((Remark ?? string.Empty).Trim().Length > 125)
        {
            return "备注不能超过 125 个字符。";
        }
        if (ShowLevelField && SupplierLevel is < 1 or > 10)
        {
            return "请选择供应商等级。";
        }
        if (ShowOpeningReceivableField)
        {
            if (!MoneyPrecision.TryParseStrictDecimal(OpeningReceivableText, out var opening)
                || opening > FinanceDomainHelper.MaxFinanceDocumentAmount
                || !FinanceDomainHelper.HasAtMostDecimals(opening, 4))
            {
                return $"期初应收账款必须是大于或等于 0、最多 4 位小数的合法数字（禁止千分位逗号，上限 {FinanceDomainHelper.MaxFinanceDocumentAmount:N2}）。";
            }
        }
        return null;
    }

    [RelayCommand]
    public async Task SubmitAsync()
    {
        if (IsBusy) return;
        ErrorMessage = string.Empty;

        var err = Validate();
        if (!string.IsNullOrEmpty(err))
        {
            ErrorMessage = err;
            return;
        }

        IsBusy = true;
        try
        {
            var entityId = string.IsNullOrWhiteSpace(SelectedOperatingEntityId) ? null : SelectedOperatingEntityId.Trim();
            var image = string.IsNullOrWhiteSpace(Image) ? null : Image.Trim();
            var email = string.IsNullOrWhiteSpace(Email) ? null : Email.Trim();
            var address = string.IsNullOrWhiteSpace(Address) ? null : Address.Trim();
            var remark = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim();

            if (Kind == PartnerKind.Customer)
            {
                decimal? openingAr = null;
                if (!IsEditMode && MoneyPrecision.TryParseStrictDecimal(OpeningReceivableText, out var parsedAr))
                {
                    openingAr = Math.Round(parsedAr, 4, MidpointRounding.AwayFromZero);
                }

                var req = new CustomerSaveRequest
                {
                    Id = IsEditMode ? EditingId : null,
                    Type = PartnerType.Trim(),
                    Code = Code.Trim(),
                    Name = Name.Trim(),
                    Image = image,
                    LegalRepresentative = LegalRepresentative.Trim(),
                    UnifiedSocialCreditIdentifier = UnifiedSocialCreditIdentifier.Trim(),
                    Address = address,
                    Contact = (Contact ?? string.Empty).Trim(),
                    Manager = (Manager ?? string.Empty).Trim(),
                    Email = email,
                    Remark = remark,
                    ReceivableBalance = openingAr,
                    DefaultTaxMode = TaxModes.Normalize(DefaultTaxMode),
                    OperatingEntityId = entityId
                };

                if (IsEditMode)
                {
                    await _apiClient.UpdateCustomerAsync(req);
                }
                else
                {
                    await _apiClient.AddCustomerAsync(req);
                }
            }
            else if (Kind == PartnerKind.Supplier)
            {
                var req = new SupplierSaveRequest
                {
                    Id = IsEditMode ? EditingId : null,
                    Type = PartnerType.Trim(),
                    Level = SupplierLevel,
                    Code = Code.Trim(),
                    Name = Name.Trim(),
                    Image = image,
                    LegalRepresentative = LegalRepresentative.Trim(),
                    UnifiedSocialCreditIdentifier = UnifiedSocialCreditIdentifier.Trim(),
                    Address = address,
                    Contact = (Contact ?? string.Empty).Trim(),
                    Manager = (Manager ?? string.Empty).Trim(),
                    Email = email,
                    Remark = remark,
                    DefaultTaxMode = TaxModes.Normalize(DefaultTaxMode),
                    OperatingEntityId = entityId
                };

                if (IsEditMode)
                {
                    await _apiClient.UpdateSupplierAsync(req);
                }
                else
                {
                    await _apiClient.AddSupplierAsync(req);
                }
            }
            else
            {
                var req = new CarrierSaveRequest
                {
                    Id = IsEditMode ? EditingId : null,
                    Type = PartnerType.Trim(),
                    Code = Code.Trim(),
                    Name = Name.Trim(),
                    Image = image,
                    LegalRepresentative = LegalRepresentative.Trim(),
                    UnifiedSocialCreditIdentifier = UnifiedSocialCreditIdentifier.Trim(),
                    Address = address,
                    Contact = (Contact ?? string.Empty).Trim(),
                    Manager = (Manager ?? string.Empty).Trim(),
                    Email = email,
                    Remark = remark,
                    OperatingEntityId = entityId
                };

                if (IsEditMode)
                {
                    await _apiClient.UpdateCarrierAsync(req);
                }
                else
                {
                    await _apiClient.AddCarrierAsync(req);
                }
            }

            Saved?.Invoke();
        }
        catch (Exception ex)
        {
            ErrorMessage = ApiErrorFormatter.Format(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
