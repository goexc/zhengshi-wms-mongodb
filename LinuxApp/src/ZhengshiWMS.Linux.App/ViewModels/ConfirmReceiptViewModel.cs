using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Services;

namespace ZhengshiWMS.Linux.App.ViewModels;

public sealed record LocalAttachmentItem(string FullPath, string FileName);

public sealed partial class ConfirmReceiptLineItem : ObservableObject
{
    private bool _syncingQuantity;

    public string MaterialId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Model { get; init; } = string.Empty;
    public string Specification { get; init; } = string.Empty;
    public string Unit { get; init; } = string.Empty;
    public decimal PlannedQuantity { get; init; }
    public bool IsAddedOnSite => PlannedQuantity <= 0;

    [ObservableProperty] private int _index;
    [ObservableProperty] private decimal? _actualQuantity;
    [ObservableProperty] private string _actualQuantityText = string.Empty;

    public string PrimaryDisplay => string.IsNullOrWhiteSpace(Model) ? Name : Model;
    public string SecondaryDisplay => string.IsNullOrWhiteSpace(Specification) ? Name : $"{Name} · {Specification}";
    public string PlannedDisplay => IsAddedOnSite ? "现场新增" : $"{PlannedQuantity:0.###} {Unit}";
    public string DiffBadge => IsAddedOnSite
        ? "现场新增"
        : (!ActualQuantity.HasValue || Math.Abs(PlannedQuantity - ActualQuantity.Value) > 0.0001m ? "实交改量" : "一致");

    partial void OnActualQuantityChanged(decimal? value)
    {
        if (!_syncingQuantity)
        {
            _syncingQuantity = true;
            try
            {
                ActualQuantityText = value.HasValue
                    ? value.Value.ToString("0.###", CultureInfo.InvariantCulture)
                    : string.Empty;
            }
            finally
            {
                _syncingQuantity = false;
            }
        }
        OnPropertyChanged(nameof(DiffBadge));
    }

    partial void OnActualQuantityTextChanged(string value)
    {
        if (_syncingQuantity) return;
        _syncingQuantity = true;
        try
        {
            var trimmed = value?.Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                ActualQuantity = null;
            }
            else if (MoneyPrecision.TryParseStrictDecimal(trimmed, out var parsed) && parsed > 0m)
            {
                ActualQuantity = Math.Round(parsed, 3, MidpointRounding.AwayFromZero);
            }
            else
            {
                ActualQuantity = null;
            }
        }
        finally
        {
            _syncingQuantity = false;
        }
    }
}

public sealed partial class ConfirmReceiptViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly ILinuxDialogService _dialogs;

    public OutboundOrderItem Order { get; }
    public ObservableCollection<ConfirmReceiptLineItem> Lines { get; } = [];
    public ObservableCollection<LocalAttachmentItem> Attachments { get; } = [];

    [ObservableProperty] private string _receiptTimeText = BeijingTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    [ObservableProperty] private bool _deliveryHasMark;
    [ObservableProperty] private string _deliveryRemark;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusMessage = "正在加载原发物料明细……";
    [ObservableProperty] private bool _hasError;

    public string WindowTitle => $"确认签收 · {Order.Code}（{Order.CustomerName}）";
    public bool HasRejectReason => !string.IsNullOrWhiteSpace(Order.RejectReason);
    public string BannerText => HasRejectReason
        ? $"【财务退回重签原因】{Order.RejectReason}"
        : "核对现场实交数量并上传客户签字回单照片；确认签收后自动流转至财务【待核价】。";

    public event Action<bool>? RequestClose;

    public ConfirmReceiptViewModel(IWmsApiClient apiClient, ILinuxDialogService dialogs, OutboundOrderItem order)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        Order = order;
        _deliveryRemark = order.DeliveryRemark ?? string.Empty;
        _deliveryHasMark = order.DeliveryHasMark;
        Lines.CollectionChanged += (_, _) => Renumber();
    }

    public async Task InitializeAsync()
    {
        IsBusy = true;
        try
        {
            var mats = await _apiClient.GetOutboundMaterialsAsync(Order.Code);
            var plannedMap = Order.DispatchMaterials.ToDictionary(x => x.MaterialId, x => x.Quantity, StringComparer.Ordinal);
            Lines.Clear();
            foreach (var m in mats)
            {
                var planned = Order.DispatchMaterials.Count > 0 && plannedMap.TryGetValue(m.MaterialId, out var pq)
                    ? pq
                    : m.Quantity;
                Lines.Add(new ConfirmReceiptLineItem
                {
                    MaterialId = m.MaterialId,
                    Name = m.Name,
                    Model = m.Model,
                    Specification = m.Specification,
                    Unit = m.Unit,
                    PlannedQuantity = planned,
                    ActualQuantity = m.Quantity > 0m ? m.Quantity : null
                });
            }
            StatusMessage = $"已加载 {Lines.Count} 项物料，可直接核对实交数量或添加客户签字回单照片。";
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusMessage = $"加载物料明细失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task PickAttachmentsAsync()
    {
        if (IsBusy) return;
        var files = await _dialogs.PickImageFilesAsync("选择客户签字回单照片（支持多选）");
        if (files is null) return;
        var existing = Attachments.Select(a => a.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var p in files)
        {
            if (string.IsNullOrWhiteSpace(p) || !File.Exists(p)) continue;
            var ext = Path.GetExtension(p).ToLowerInvariant();
            if (ext is not (".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".webp")) continue;
            if (existing.Add(p))
            {
                Attachments.Add(new LocalAttachmentItem(p, Path.GetFileName(p)));
            }
        }
    }

    [RelayCommand]
    private void RemoveAttachment(LocalAttachmentItem? item)
    {
        if (item is not null && !IsBusy) Attachments.Remove(item);
    }

    [RelayCommand]
    private async Task AddMaterialOnSiteAsync()
    {
        if (IsBusy) return;
        var existing = Lines.Select(x => x.MaterialId).ToHashSet(StringComparer.Ordinal);
        var picked = await _dialogs.PickMaterialsAsync(existing);
        if (picked is null || picked.Count == 0) return;

        foreach (var m in picked)
        {
            if (Lines.Any(x => x.MaterialId == m.Id)) continue;
            Lines.Add(new ConfirmReceiptLineItem
            {
                MaterialId = m.Id,
                Name = m.Name,
                Model = m.Model,
                Specification = m.Specification,
                Unit = m.Unit,
                PlannedQuantity = 0,
                ActualQuantity = null // 现场新增行数量不默认填 1，必须显式填写
            });
        }
    }

    [RelayCommand]
    private void IncrementQuantity(ConfirmReceiptLineItem? line)
    {
        if (line is null || IsBusy) return;
        line.ActualQuantity = line.ActualQuantity is > 0m ? Math.Round(line.ActualQuantity.Value + 1m, 3) : 1m;
    }

    [RelayCommand]
    private void DecrementQuantity(ConfirmReceiptLineItem? line)
    {
        if (line is null || IsBusy) return;
        if (line.ActualQuantity is > 1m) line.ActualQuantity = Math.Round(line.ActualQuantity.Value - 1m, 3);
    }

    [RelayCommand]
    private void RemoveLine(ConfirmReceiptLineItem? line)
    {
        if (line is not null && !IsBusy) Lines.Remove(line);
    }

    [RelayCommand]
    private void Cancel()
    {
        if (!IsBusy) RequestClose?.Invoke(false);
    }

    [RelayCommand]
    private async Task SubmitAsync()
    {
        if (IsBusy) return;
        if (!DateTime.TryParseExact(ReceiptTimeText?.Trim(), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedTime))
        {
            HasError = true;
            StatusMessage = "签收时间格式应为 yyyy-MM-dd HH:mm:ss";
            await _dialogs.ShowWarningAsync("签收时间格式不正确", "请按「年-月-日 时:分:秒」填写签收时间，例如 2026-12-31 10:30:00。");
            return;
        }
        var receiptUnix = BeijingTime.LocalDateTimeToUnix(parsedTime);
        if (receiptUnix > BeijingTime.Now.ToUnixTimeSeconds())
        {
            HasError = true;
            StatusMessage = "签收时间不能晚于当前时间";
            await _dialogs.ShowWarningAsync("签收时间无效", "签收时间不能晚于当前时间，请核对修改后再提交。");
            return;
        }
        if (Lines.Count == 0)
        {
            HasError = true;
            StatusMessage = "请至少保留一项实交货物";
            await _dialogs.ShowWarningAsync("实交货物不能为空", "请至少保留一项实交货物，不能提交空单。");
            return;
        }
        for (var i = 0; i < Lines.Count; i++)
        {
            if (Lines[i].ActualQuantity is not > 0m)
            {
                var msg = string.IsNullOrWhiteSpace(Lines[i].ActualQuantityText)
                    ? $"请填写第 {i + 1} 行「{Lines[i].PrimaryDisplay}（{Lines[i].Name}）」的实交数量。"
                    : $"第 {i + 1} 行「{Lines[i].PrimaryDisplay}（{Lines[i].Name}）」的实交数量必须大于 0。";
                HasError = true;
                StatusMessage = msg;
                await _dialogs.ShowWarningAsync("实交数量不正确", msg);
                return;
            }
        }

        IsBusy = true;
        HasError = false;
        try
        {
            List<string>? uploadedAnnex = null;
            if (Attachments.Count > 0)
            {
                uploadedAnnex = new List<string>(Attachments.Count);
                for (var i = 0; i < Attachments.Count; i++)
                {
                    StatusMessage = $"正在上传签字回单 ({i + 1}/{Attachments.Count})……";
                    var url = await _apiClient.UploadScopedImageAsync(Attachments[i].FullPath, ClientConstants.OutboundReceiptImageScope);
                    uploadedAnnex.Add(url);
                }
            }

            StatusMessage = "正在提交签收结果……";
            await _apiClient.ReceiptOutboundAsync(new OutboundOrderReceiptRequest
            {
                Code = Order.Code,
                RevisionNo = Order.RevisionNo > 0 ? Order.RevisionNo : null,
                ReceiptTime = receiptUnix,
                Annex = uploadedAnnex is { Count: > 0 } ? uploadedAnnex : null,
                Materials = Lines.Select(l => new OutboundDispatchMaterial
                {
                    MaterialId = l.MaterialId,
                    Quantity = l.ActualQuantity!.Value
                }).ToList(),
                DeliveryHasMark = DeliveryHasMark,
                DeliveryRemark = string.IsNullOrWhiteSpace(DeliveryRemark) ? null : DeliveryRemark.Trim()
            });

            RequestClose?.Invoke(true);
        }
        catch (Exception ex)
        {
            HasError = true;
            var msg = ApiErrorFormatter.Format(ex);
            StatusMessage = $"签收失败：{msg}";
            await _dialogs.ShowErrorAsync("确认签收失败", ApiErrorFormatter.IsUncertainWriteError(ex)
                ? $"{msg}\n\n服务端可能已完成签收，请先刷新出库单列表核对，切勿盲目重试。"
                : msg);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Renumber()
    {
        for (var i = 0; i < Lines.Count; i++) Lines[i].Index = i + 1;
    }
}
