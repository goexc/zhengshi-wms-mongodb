using ZhengshiWMS.Core.Api;

namespace ZhengshiWMS.Core.Services;

public enum IdempotentSubmitOutcome
{
    Succeeded,
    BusinessRejected,
    UncertainLocked
}

public sealed record IdempotentSubmitResult<T>(
    IdempotentSubmitOutcome Outcome,
    string IdempotencyKey,
    T? Data = default,
    string? ErrorMessage = null);

/// <summary>
/// 通用财务与业务写操作防重协调器：
/// 为单次提交会话锁定确定性 idempotency_key，遇到网络超时或 5xx 绝不自动重试，
/// 而是锁定状态并保留原幂等键供用户核对后显式重试。
/// </summary>
public sealed class IdempotentWriteCoordinator
{
    private readonly string _prefix;
    private string? _activeKey;
    private bool _isLockedUncertain;

    public string? ActiveIdempotencyKey => _activeKey;
    public bool IsLockedUncertain => _isLockedUncertain;

    public IdempotentWriteCoordinator(string prefix)
    {
        _prefix = string.IsNullOrWhiteSpace(prefix) ? "win" : prefix.Trim();
    }

    public string EnsureKey()
    {
        _activeKey ??= $"{_prefix}-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}"[..Math.Min(64, _prefix.Length + 48)];
        return _activeKey;
    }

    public void ResetSession()
    {
        _activeKey = null;
        _isLockedUncertain = false;
    }

    public async Task<IdempotentSubmitResult<T>> ExecuteAsync<T>(
        Func<string, CancellationToken, Task<T>> action,
        CancellationToken ct = default)
    {
        var key = EnsureKey();
        try
        {
            var data = await action(key, ct).ConfigureAwait(false);
            ResetSession();
            return new IdempotentSubmitResult<T>(IdempotentSubmitOutcome.Succeeded, key, data);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ApiErrorFormatter.IsUncertainWriteError(ex))
        {
            // 网络超时或 5xx：保留相同 idempotency_key 并进入不确定锁态，绝不静默重试
            _isLockedUncertain = true;
            return new IdempotentSubmitResult<T>(
                IdempotentSubmitOutcome.UncertainLocked,
                key,
                ErrorMessage: $"网络或服务异常导致提交结果未确认（已保留防重凭证）：{ApiErrorFormatter.Format(ex)}");
        }
        catch (Exception ex)
        {
            // 明确业务校验失败（如 400/409）：生成新键以便修正后重新提交
            var rejectedKey = key;
            ResetSession();
            return new IdempotentSubmitResult<T>(
                IdempotentSubmitOutcome.BusinessRejected,
                rejectedKey,
                ErrorMessage: ApiErrorFormatter.Format(ex));
        }
    }
}
