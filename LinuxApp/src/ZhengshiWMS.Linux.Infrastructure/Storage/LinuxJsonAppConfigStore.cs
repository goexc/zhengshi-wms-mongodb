using System.Text;
using System.Text.Json;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Storage;
using ZhengshiWMS.Linux.Infrastructure.Configuration;

namespace ZhengshiWMS.Linux.Infrastructure.Storage;

public sealed class LinuxJsonAppConfigStore : IAppConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _filePath;

    public LinuxJsonAppConfigStore(string? filePath = null)
    {
        _filePath = string.IsNullOrWhiteSpace(filePath)
            ? Path.Combine(LinuxAtomicFileStore.GetUserConfigDirectory(), LinuxClientConstants.ConfigFileName)
            : filePath;
    }

    public string ConfigFilePath => _filePath;

    public AppConfig Load()
    {
        try
        {
            var raw = LinuxAtomicFileStore.ReadWithBackup(_filePath, ValidateJson);
            if (raw is null)
            {
                return new AppConfig();
            }
            return JsonSerializer.Deserialize<AppConfig>(raw, JsonOptions) ?? new AppConfig();
        }
        catch
        {
            return new AppConfig();
        }
    }

    public void Save(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var json = JsonSerializer.Serialize(config, JsonOptions);
        var bytes = Encoding.UTF8.GetBytes(json);
        LinuxAtomicFileStore.WriteAtomicWithBackup(_filePath, bytes, ValidateJson);
    }

    private static void ValidateJson(byte[] data)
    {
        _ = JsonSerializer.Deserialize<AppConfig>(data, JsonOptions)
            ?? throw new InvalidDataException("配置文件反序列化结果为空");
    }
}
