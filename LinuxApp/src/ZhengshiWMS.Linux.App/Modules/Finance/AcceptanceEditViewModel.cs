using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Modules.Outbound;
using ZhengshiWMS.Linux.App.Services;

namespace ZhengshiWMS.Linux.App.Modules.Finance;

public sealed partial class AcceptanceEditViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly ILinuxDialogService _dialogs;
    private readonly CustomerAcceptanceItem? _editing;
    private readonly string _idempotencyKey = Guid.NewGuid().ToString("N");

    public bool IsEdit => _editing is not null && !string.IsNullOrWhiteSpace(_editing.Id);
    public ObservableCollection<CustomerItem> Customers { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntities { get; } = [];
    public ObservableCollection<VoucherAnnexItemVm> Attachments { get; } = [];

    [ObservableProperty] private CustomerItem? _selectedCustomer;
    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private string _billNumber = string.Empty;
    [ObservableProperty] private string _amountText = string.Empty;
    [ObservableProperty] private string _receivedDateText = BeijingTime.FormatDate(BeijingTime.Today);
    [ObservableProperty] private string _issueDateText = string.Empty;
    [ObservableProperty] private string _dueDateText = string.Empty;
    [ObservableProperty] private string _remark = string.Empty;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isUploading;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string WindowTitle => IsEdit ? $"编辑客户承兑 · {_editing!.BillNumber}" : "新增客户承兑票据";
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public string AnnexSummaryText => Attachments.Count > 0 ? $"已传 {Attachments.Count} 份票据凭证" : "暂未上传票据照片";

    public event Action<bool>? RequestClose;

    public AcceptanceEditViewModel(IWmsApiClient apiClient, ILinuxDialogService dialogs, CustomerAcceptanceItem? editing = null)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _editing = editing;

        if (editing is not null)
        {
            _billNumber = editing.BillNumber;
            _amountText = editing.Amount > 0m ? editing.Amount.ToString("0.###", CultureInfo.InvariantCulture) : string.Empty;
            _receivedDateText = editing.ReceivedDate > 0 ? BeijingTime.FormatDate(editing.ReceivedDate) : BeijingTime.FormatDate(BeijingTime.Today);
            _issueDateText = editing.IssueDate > 0 ? BeijingTime.FormatDate(editing.IssueDate) : string.Empty;
            _dueDateText = editing.DueDate > 0 ? BeijingTime.FormatDate(editing.DueDate) : string.Empty;
            _remark = editing.Remark ?? string.Empty;
            RebuildAttachments(editing.Annex);
        }
    }

    public async Task InitializeAsync()
    {
        IsLoading = true;
        try
        {
            var cusTask = _apiClient.GetCustomersAsync();
            var entTask = _apiClient.GetOperatingEntityOptionsAsync(IsEdit ? "all" : "active");
            await Task.WhenAll(cusTask, entTask);

            Customers.Clear();
            foreach (var c in await cusTask) Customers.Add(c);
            if (_editing is not null)
            {
                SelectedCustomer = Customers.FirstOrDefault(c => string.Equals(c.Id, _editing.CustomerId, StringComparison.Ordinal));
            }

            OperatingEntities.Clear();
            foreach (var e in await entTask) OperatingEntities.Add(e);
            if (_editing is not null && !string.IsNullOrWhiteSpace(_editing.OperatingEntityId))
            {
                SelectedOperatingEntity = OperatingEntities.FirstOrDefault(e => string.Equals(e.Id, _editing.OperatingEntityId, StringComparison.Ordinal));
            }
            SelectedOperatingEntity ??= OperatingEntities.FirstOrDefault(e => e.IsDefault) ?? OperatingEntities.FirstOrDefault();
        }
        catch (Exception ex)
        {
            ErrorMessage = $"加载基础资料失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    partial void OnSelectedCustomerChanged(CustomerItem? value)
    {
        if (!IsEdit && value is not null && !string.IsNullOrWhiteSpace(value.OperatingEntityId))
        {
            var ent = OperatingEntities.FirstOrDefault(e => string.Equals(e.Id, value.OperatingEntityId, StringComparison.Ordinal));
            if (ent is not null) SelectedOperatingEntity = ent;
        }
    }

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    [RelayCommand]
    private async Task UploadAnnexAsync()
    {
        if (IsUploading) return;
        var paths = await _dialogs.PickImageFilesAsync("选择承兑汇票扫描件 / 照片");
        if (paths is null || paths.Count == 0) return;

        IsUploading = true;
        try
        {
            var keys = Attachments.Select(a => a.Key).ToList();
            foreach (var p in paths)
            {
                var k = await _apiClient.UploadScopedImageAsync(p, ClientConstants.AcceptanceImageScope);
                if (!string.IsNullOrWhiteSpace(k)) keys.Add(k);
            }
            RebuildAttachments(keys);
        }
        catch (Exception ex)
        {
            ErrorMessage = $"上传凭证失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsUploading = false;
        }
    }

    [RelayCommand]
    private Task PreviewAnnexAsync(VoucherAnnexItemVm? annex)
        => annex is null ? Task.CompletedTask : _dialogs.ShowAttachmentsAsync("承兑汇票凭证预览", annex.AllKeys, annex.Index);

    [RelayCommand]
    private void RemoveAnnex(VoucherAnnexItemVm? annex)
    {
        if (annex is null) return;
        RebuildAttachments(Attachments.Where(a => !string.Equals(a.Key, annex.Key, StringComparison.Ordinal)).Select(a => a.Key));
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsSaving) return;
        ErrorMessage = string.Empty;

        if (SelectedCustomer is null) { ErrorMessage = "请选择客户。"; return; }
        if (string.IsNullOrWhiteSpace(BillNumber)) { ErrorMessage = "请输入票据号码。"; return; }
        if (!MoneyPrecision.TryParseStrictDecimal(AmountText?.Trim() ?? string.Empty, out var amount) || amount <= 0m)
        {
            ErrorMessage = "票面金额必须为大于 0 的有效数字。";
            return;
        }
        if (!TryFormatOptionalDate(ReceivedDateText, required: true, out var recDate, out var err)
            || !TryFormatOptionalDate(IssueDateText, required: false, out var issueDate, out err)
            || !TryFormatOptionalDate(DueDateText, required: true, out var dueDate, out err))
        {
            ErrorMessage = err;
            return;
        }

        IsSaving = true;
        try
        {
            var req = new CustomerAcceptanceSaveRequest
            {
                Id = _editing?.Id,
                Version = _editing?.Version,
                IdempotencyKey = _idempotencyKey,
                CustomerId = SelectedCustomer.Id,
                OperatingEntityId = SelectedOperatingEntity?.Id,
                BillNumber = BillNumber.Trim(),
                Amount = amount,
                ReceivedDate = recDate,
                IssueDate = issueDate,
                DueDate = dueDate,
                Annex = Attachments.Select(a => a.Key).ToList(),
                Remark = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim()
            };
            if (IsEdit) await _apiClient.UpdateCustomerAcceptanceAsync(req);
            else await _apiClient.AddCustomerAcceptanceAsync(req);
            RequestClose?.Invoke(true);
        }
        catch (ApiBusinessException ex)
        {
            ErrorMessage = ex.Code == 409 ? "承兑单据版本冲突（已被他人修改），请关闭后刷新列表重进。" : ApiErrorFormatter.Format(ex);
        }
        catch (Exception ex)
        {
            ErrorMessage = $"保存失败：{ApiErrorFormatter.Format(ex)}";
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

    private void RebuildAttachments(IEnumerable<string>? keys)
    {
        var list = (keys ?? []).Where(k => !string.IsNullOrWhiteSpace(k)).ToList();
        Attachments.Clear();
        for (var i = 0; i < list.Count; i++)
        {
            var fn = Path.GetFileName(list[i].Split('?', '#')[0]);
            Attachments.Add(new VoucherAnnexItemVm(i, list[i], string.IsNullOrWhiteSpace(fn) ? $"凭证{i + 1}" : fn, list, BillNumber));
        }
        OnPropertyChanged(nameof(AnnexSummaryText));
    }

    private static bool TryFormatOptionalDate(string? text, bool required, out string? formatted, out string error)
    {
        formatted = null;
        error = string.Empty;
        var t = (text ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(t))
        {
            if (required) { error = "请填写收票日期与到期日期（YYYY-MM-DD）。"; return false; }
            return true;
        }
        if (!BeijingTime.TryParseDate(t, out var d))
        {
            error = $"日期「{t}」格式不正确，请使用 YYYY-MM-DD。";
            return false;
        }
        formatted = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return true;
    }
}
