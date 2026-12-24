namespace ZhengshiWMS.Core.Api;

public sealed class ApiBusinessException : Exception
{
    public int Code { get; }
    public string BusinessMessage { get; }

    public bool IsUnauthorized => Code == 401;
    public bool IsForbidden => Code == 403;
    public bool IsConflict => Code == 409;
    public bool IsServerError => Code >= 500;

    public ApiBusinessException(int code, string message)
        : base(string.IsNullOrWhiteSpace(message) ? $"请求失败（错误码 {code}）" : message)
    {
        Code = code;
        BusinessMessage = string.IsNullOrWhiteSpace(message) ? $"错误码 {code}" : message.Trim();
    }
}

public sealed class ApiTransportException : Exception
{
    public bool IsTimeout { get; }

    public ApiTransportException(string message, Exception? innerException = null, bool isTimeout = false)
        : base(message, innerException)
    {
        IsTimeout = isTimeout;
    }
}

public static class ApiErrorFormatter
{
    public static string Format(Exception ex)
    {
        return ex switch
        {
            ApiBusinessException biz when biz.IsUnauthorized => "登录已过期或凭证无效，请重新登录。",
            ApiBusinessException biz when biz.IsForbidden => $"当前账号无权执行该操作：{biz.BusinessMessage}",
            ApiBusinessException biz when biz.IsConflict => $"数据已被他人更新（并发冲突）：{biz.BusinessMessage}",
            ApiBusinessException biz => biz.BusinessMessage,
            ApiTransportException { IsTimeout: true } => "连接线上服务超时，请检查网络状况。",
            ApiTransportException transport => transport.Message,
            OperationCanceledException => "操作已取消。",
            _ => ex.Message
        };
    }

    public static bool IsUncertainWriteError(Exception ex)
    {
        return ex is ApiTransportException
               || (ex is ApiBusinessException biz && biz.IsServerError);
    }
}
