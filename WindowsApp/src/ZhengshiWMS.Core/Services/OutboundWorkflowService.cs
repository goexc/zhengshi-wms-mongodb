using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;

namespace ZhengshiWMS.Core.Services;

public sealed record ValidationIssue(string Field, string Message);

public enum FastDepartureOutcome
{
    ConfirmedSuccess,
    RecoveredAfterUncertainResponse,
    ConfirmedSuccessButVerifyFailed,
    RejectedByServer,
    UncertainLockRequired
}

public sealed record FastDepartureSubmissionResult(
    FastDepartureOutcome Outcome,
    string Message,
    OutboundOrderItem? VerifiedOrder = null);

public sealed class OutboundWorkflowService
{
    private readonly IWmsApiClient _apiClient;

    public OutboundWorkflowService(IWmsApiClient apiClient)
    {
        _apiClient = apiClient;
    }

    public static ValidationIssue? ValidateFastDepartureRequest(FastOutboundRequest request, DateTimeOffset? nowOverride = null)
    {
        var today = DateOnly.FromDateTime((nowOverride ?? BeijingTime.Now).Date);
        if (string.IsNullOrWhiteSpace(request.Code))
        {
            return new ValidationIssue("code", "出库单号不能为空");
        }
        if (!OutboundTypes.IsValid(request.Type))
        {
            return new ValidationIssue("type", "出库类型仅支持销售出库、样品出库或赠品出库");
        }
        if (string.IsNullOrWhiteSpace(request.CustomerId))
        {
            return new ValidationIssue("customer", "必须选择客户");
        }
        if (!BeijingTime.TryParseDate(request.DepartureTime, out var departureDate))
        {
            return new ValidationIssue("departure", "必须选择有效的出库日期（YYYY-MM-DD）");
        }

        var pickingDate = departureDate;
        if (!string.IsNullOrWhiteSpace(request.PickingTime) && !BeijingTime.TryParseDate(request.PickingTime, out pickingDate))
        {
            return new ValidationIssue("picking", "拣货日期格式错误，请使用 YYYY-MM-DD");
        }

        var receiptDate = departureDate;
        if (!string.IsNullOrWhiteSpace(request.ReceiptTime) && !BeijingTime.TryParseDate(request.ReceiptTime, out receiptDate))
        {
            return new ValidationIssue("receipt", "签收日期格式错误，请使用 YYYY-MM-DD");
        }

        var chain = new List<(string Field, string Label, DateOnly Value)>
        {
            ("picking", "拣货日期", pickingDate)
        };
        if (!string.IsNullOrWhiteSpace(request.PackingTime))
        {
            if (!BeijingTime.TryParseDate(request.PackingTime, out var packingDate))
            {
                return new ValidationIssue("packing", "打包日期格式错误，请使用 YYYY-MM-DD");
            }
            chain.Add(("packing", "打包日期", packingDate));
        }
        if (!string.IsNullOrWhiteSpace(request.WeighingTime))
        {
            if (!BeijingTime.TryParseDate(request.WeighingTime, out var weighingDate))
            {
                return new ValidationIssue("weighing", "称重日期格式错误，请使用 YYYY-MM-DD");
            }
            chain.Add(("weighing", "称重日期", weighingDate));
        }
        chain.Add(("departure", "出库日期", departureDate));
        chain.Add(("receipt", "签收日期", receiptDate));

        DateOnly? prevValue = null;
        string? prevLabel = null;
        foreach (var (field, label, value) in chain)
        {
            if (value > today)
            {
                return new ValidationIssue(field, $"{label}不能晚于今天");
            }
            if (prevValue.HasValue && value < prevValue.Value)
            {
                return new ValidationIssue(field, $"{label}不能早于{prevLabel}");
            }
            prevValue = value;
            prevLabel = label;
        }

        if (request.Materials.Count == 0)
        {
            return new ValidationIssue("materials", "至少需要添加一条物料");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < request.Materials.Count; i++)
        {
            var m = request.Materials[i];
            if (string.IsNullOrWhiteSpace(m.MaterialId))
            {
                return new ValidationIssue("materials", $"第 {i + 1} 行物料标识为空");
            }
            if (!seen.Add(m.MaterialId.Trim()))
            {
                return new ValidationIssue("materials", $"第 {i + 1} 行存在重复物料");
            }
            if (m.Price < 0)
            {
                return new ValidationIssue("materials", $"第 {i + 1} 行单价不能小于 0");
            }
            if (m.Quantity <= 0)
            {
                return new ValidationIssue("materials", $"第 {i + 1} 行数量必须大于 0");
            }
        }

        return null;
    }

    /// <summary>
    /// 极速签收安全提交：绝不自动重试；成功或网络/5xx 响应不确定时按单号在线回读复核；
    /// 回读仍无法确认时返回 UncertainLockRequired，指示界面锁定表单防止重复记账。
    /// </summary>
    public async Task<FastDepartureSubmissionResult> SubmitFastDepartureWithVerificationAsync(
        FastOutboundRequest request,
        CancellationToken ct = default)
    {
        Exception? submitError = null;
        try
        {
            await _apiClient.FastDepartureOutboundAsync(request, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            submitError = ex;
        }

        if (submitError is not null && !ApiErrorFormatter.IsUncertainWriteError(submitError))
        {
            return new FastDepartureSubmissionResult(
                FastDepartureOutcome.RejectedByServer,
                $"极速签收失败：{ApiErrorFormatter.Format(submitError)}。服务端未接受本次提交，请修正后手动重试。");
        }

        // 成功或响应不确定时，强制按单号回读核验
        OutboundOrderItem? verified = null;
        Exception? verifyError = null;
        try
        {
            verified = await _apiClient.FindOutboundByCodeAsync(request.Code, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            verifyError = ex;
        }

        if (submitError is null)
        {
            if (verified is not null)
            {
                return new FastDepartureSubmissionResult(
                    FastDepartureOutcome.ConfirmedSuccess,
                    $"极速签收已完成，并已在线核验到单号 {request.Code}（状态：{verified.Status}）。",
                    verified);
            }

            var reason = verifyError is not null ? ApiErrorFormatter.Format(verifyError) : "列表暂未检索到对应单号";
            return new FastDepartureSubmissionResult(
                FastDepartureOutcome.ConfirmedSuccessButVerifyFailed,
                $"服务端已返回成功，但在线回读复核失败（{reason}）。为防止重复入账，当前表单已锁定，请关闭后刷新列表核对。");
        }

        // 走到这里说明 submitError 属于网络/超时/5xx 等不确定异常
        if (verified is not null)
        {
            return new FastDepartureSubmissionResult(
                FastDepartureOutcome.RecoveredAfterUncertainResponse,
                $"提交响应虽未明确返回，但已在线回读确认单号 {request.Code} 已入账（状态：{verified.Status}），客户端未重复提交。",
                verified);
        }

        return new FastDepartureSubmissionResult(
            FastDepartureOutcome.UncertainLockRequired,
            $"提交结果未确认（{ApiErrorFormatter.Format(submitError)}），且在线回读也未确认状态。为避免重复记应收，本页已禁止重复提交，请刷新发货单列表核对。");
    }

    public static decimal? FindLatestValidPrice(IEnumerable<MaterialPriceItem> prices)
    {
        MaterialPriceItem? latest = null;
        foreach (var item in prices)
        {
            if (!item.SourceValid)
            {
                continue;
            }
            if (latest is null || item.Since > latest.Since)
            {
                latest = item;
            }
        }
        return latest?.Price;
    }
}
