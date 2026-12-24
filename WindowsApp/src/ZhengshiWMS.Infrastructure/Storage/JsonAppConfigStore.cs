using System.IO;
using System.Text;
using System.Text.Json;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Storage;

namespace ZhengshiWMS.Infrastructure.Storage;

public sealed class JsonAppConfigStore : IAppConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly string _filePath;

    public JsonAppConfigStore(string? filePath = null)
    {
        _filePath = string.IsNullOrWhiteSpace(filePath)
            ? Path.Combine(AtomicFileStore.GetUserConfigDirectory(), "windowsapp.json")
            : filePath;
    }

    public AppConfig Load()
    {
        AppConfig cfg;
        try
        {
            var raw = AtomicFileStore.ReadWithBackup(_filePath, ValidateBytes);
            cfg = raw is null ? AppConfig.CreateDefault() : Deserialize(raw);
        }
        catch
        {
            cfg = AppConfig.CreateDefault();
        }

        cfg.DeliveryPrint ??= new DeliveryPrintConfig();
        cfg.WindowLayout ??= new WindowLayoutConfig();

        var envBaseUrl = Environment.GetEnvironmentVariable(ClientConstants.ApiBaseUrlEnv);
        if (!string.IsNullOrWhiteSpace(envBaseUrl))
        {
            cfg.ApiBaseUrl = envBaseUrl.Trim();
        }
        if (string.IsNullOrWhiteSpace(cfg.ApiBaseUrl))
        {
            cfg.ApiBaseUrl = ClientConstants.DefaultApiBaseUrl;
        }
        return cfg;
    }

    public void Save(AppConfig config)
    {
        if (string.IsNullOrWhiteSpace(config.ApiBaseUrl))
        {
            throw new ArgumentException("API 地址不能为空", nameof(config));
        }
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(config, JsonOptions));
        AtomicFileStore.WriteAtomicWithBackup(_filePath, bytes, ValidateBytes);
    }

    private static void ValidateBytes(byte[] raw)
    {
        _ = Deserialize(raw);
    }

    private static AppConfig Deserialize(byte[] raw)
    {
        var cfg = JsonSerializer.Deserialize<AppConfig>(raw, JsonOptions)
                  ?? throw new InvalidDataException("配置文件为空");
        if (string.IsNullOrWhiteSpace(cfg.ApiBaseUrl))
        {
            throw new InvalidDataException("配置缺少 api_base_url");
        }
        return cfg;
    }
}
