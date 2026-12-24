using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Storage;

namespace ZhengshiWMS.Infrastructure.Storage;

/// <summary>
/// 使用当前 Windows 用户范围的 DPAPI (CurrentUser) 加密存储 Token，与原 Go 客户端 session.dat 安全边界一致。
/// </summary>
public sealed class DpapiSessionStore : ISessionStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly string _filePath;

    public DpapiSessionStore(string? filePath = null)
    {
        _filePath = string.IsNullOrWhiteSpace(filePath)
            ? Path.Combine(AtomicFileStore.GetUserConfigDirectory(), "session.dat")
            : filePath;
    }

    public CachedSession? Load()
    {
        var encrypted = AtomicFileStore.ReadWithBackup(_filePath, ValidateEncrypted);
        return encrypted is null ? null : Decode(encrypted);
    }

    public void Save(CachedSession session)
    {
        if (!session.IsStructurallyValid())
        {
            throw new ArgumentException("缓存会话数据不完整", nameof(session));
        }

        var plain = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(session, JsonOptions));
        var encrypted = ProtectedData.Protect(plain, optionalEntropy: null, scope: DataProtectionScope.CurrentUser);
        AtomicFileStore.WriteAtomicWithBackup(_filePath, encrypted, ValidateEncrypted);
    }

    public void Delete()
    {
        AtomicFileStore.DeleteWithBackup(_filePath);
    }

    private static void ValidateEncrypted(byte[] encrypted)
    {
        _ = Decode(encrypted);
    }

    private static CachedSession Decode(byte[] encrypted)
    {
        var plain = ProtectedData.Unprotect(encrypted, optionalEntropy: null, scope: DataProtectionScope.CurrentUser);
        var session = JsonSerializer.Deserialize<CachedSession>(plain, JsonOptions)
                      ?? throw new InvalidDataException("会话解密结果为空");
        if (!session.IsStructurallyValid())
        {
            throw new InvalidDataException("会话解密数据结构不完整");
        }
        return session;
    }
}
