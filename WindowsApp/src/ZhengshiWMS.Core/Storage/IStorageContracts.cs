using ZhengshiWMS.Core.Configuration;

namespace ZhengshiWMS.Core.Storage;

public interface IAppConfigStore
{
    AppConfig Load();
    void Save(AppConfig config);
}

public interface ISessionStore
{
    CachedSession? Load();
    void Save(CachedSession session);
    void Delete();
}

public interface IRedactedLogger
{
    string LogFilePath { get; }
    void Info(string message);
    void Warn(string message);
    void Error(string message, Exception? exception = null);
    void RecordRequest(string requestId, string method, string path, int? httpStatus, int? businessCode, long durationMs, string outcome);
    string RecordIncident(string source, Exception exception);
}
