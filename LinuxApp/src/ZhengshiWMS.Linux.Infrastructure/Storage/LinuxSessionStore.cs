using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Storage;
using ZhengshiWMS.Linux.Infrastructure.Configuration;

namespace ZhengshiWMS.Linux.Infrastructure.Storage;

/// <summary>
/// Linux 会话安全存储（AES-256-GCM + 0600 原子落盘）：
/// - 优先从 Freedesktop Secret Service（secret-tool / GNOME Keyring / KWallet）存取 256-bit 主密钥；
/// - 在无密钥环守护进程环境（如精简 Wayland 合成器或无头测试）自动降级为
///   机器标识（/etc/machine-id）+ 当前用户 + 本地 0600 随机盐派生的 HKDF-SHA256 密钥。
/// </summary>
public sealed class LinuxSessionStore : ISessionStore
{
    private const byte EnvelopeVersion = 1;
    private const byte ModeMachineHkdf = 1;
    private const byte ModeSecretService = 2;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private static readonly byte[] Magic = "ZSLX"u8.ToArray();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly string _filePath;
    private readonly string _saltPath;
    private readonly bool _allowSecretService;

    public LinuxSessionStore(string? filePath = null, bool allowSecretService = true)
    {
        var dataDir = LinuxAtomicFileStore.GetUserDataDirectory();
        _filePath = string.IsNullOrWhiteSpace(filePath)
            ? Path.Combine(dataDir, LinuxClientConstants.SessionFileName)
            : filePath;
        _saltPath = Path.Combine(
            Path.GetDirectoryName(_filePath) ?? dataDir,
            LinuxClientConstants.SessionSaltFileName);
        _allowSecretService = allowSecretService && !OperatingSystem.IsWindows();
    }

    public string SessionFilePath => _filePath;

    public string StorageBackendName => _allowSecretService && IsSecretServiceAvailable()
        ? "SecretService + AES-256-GCM (0600)"
        : "MachineKey(HKDF) + AES-256-GCM (0600)";

    public CachedSession? Load()
    {
        var envelope = LinuxAtomicFileStore.ReadWithBackup(_filePath, ValidateEnvelope, restrictPermissions: true);
        return envelope is null ? null : Decode(envelope);
    }

    public void Save(CachedSession session)
    {
        if (!session.IsStructurallyValid())
        {
            throw new ArgumentException("缓存会话数据不完整", nameof(session));
        }

        var plain = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(session, JsonOptions));
        var (mode, key) = ResolveWriteKey();
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[plain.Length];
        var tag = new byte[TagSize];

        using (var aes = new AesGcm(key, TagSize))
        {
            var aad = BuildAad(mode);
            aes.Encrypt(nonce, plain, cipher, tag, aad);
        }

        var envelope = new byte[Magic.Length + 2 + NonceSize + TagSize + cipher.Length];
        var offset = 0;
        Buffer.BlockCopy(Magic, 0, envelope, offset, Magic.Length);
        offset += Magic.Length;
        envelope[offset++] = EnvelopeVersion;
        envelope[offset++] = mode;
        Buffer.BlockCopy(nonce, 0, envelope, offset, NonceSize);
        offset += NonceSize;
        Buffer.BlockCopy(tag, 0, envelope, offset, TagSize);
        offset += TagSize;
        Buffer.BlockCopy(cipher, 0, envelope, offset, cipher.Length);

        LinuxAtomicFileStore.WriteAtomicWithBackup(_filePath, envelope, ValidateEnvelope, restrictPermissions: true);
    }

    public void Delete()
    {
        LinuxAtomicFileStore.DeleteWithBackup(_filePath);
    }

    private void ValidateEnvelope(byte[] envelope)
    {
        _ = Decode(envelope);
    }

    private CachedSession Decode(byte[] envelope)
    {
        var minLen = Magic.Length + 2 + NonceSize + TagSize + 2;
        if (envelope.Length < minLen)
        {
            throw new InvalidDataException("会话密文长度异常");
        }
        for (var i = 0; i < Magic.Length; i++)
        {
            if (envelope[i] != Magic[i])
            {
                throw new InvalidDataException("会话密文魔数不匹配");
            }
        }

        var version = envelope[Magic.Length];
        if (version != EnvelopeVersion)
        {
            throw new InvalidDataException($"不支持的会话密文版本：{version}");
        }

        var mode = envelope[Magic.Length + 1];
        var key = ResolveReadKey(mode);
        var offset = Magic.Length + 2;
        var nonce = envelope.AsSpan(offset, NonceSize);
        offset += NonceSize;
        var tag = envelope.AsSpan(offset, TagSize);
        offset += TagSize;
        var cipher = envelope.AsSpan(offset);
        var plain = new byte[cipher.Length];

        using (var aes = new AesGcm(key, TagSize))
        {
            var aad = BuildAad(mode);
            aes.Decrypt(nonce, cipher, tag, plain, aad);
        }

        var session = JsonSerializer.Deserialize<CachedSession>(plain, JsonOptions)
                      ?? throw new InvalidDataException("会话解密结果为空");
        if (!session.IsStructurallyValid())
        {
            throw new InvalidDataException("会话解密数据结构不完整");
        }
        return session;
    }

    private static byte[] BuildAad(byte mode)
        => Encoding.UTF8.GetBytes($"zhengshi-wms-linux:v{EnvelopeVersion}:m{mode}");

    private (byte Mode, byte[] Key) ResolveWriteKey()
    {
        if (_allowSecretService && TryGetOrCreateSecretServiceKey(out var keyringKey))
        {
            return (ModeSecretService, keyringKey);
        }
        return (ModeMachineHkdf, DeriveMachineKey(createSaltIfMissing: true));
    }

    private byte[] ResolveReadKey(byte mode)
    {
        return mode switch
        {
            ModeSecretService when _allowSecretService && TryLookupSecretServiceKey(out var key) => key,
            ModeMachineHkdf => DeriveMachineKey(createSaltIfMissing: false),
            _ => throw new InvalidDataException($"无法解析会话密钥模式：{mode}")
        };
    }

    private byte[] DeriveMachineKey(bool createSaltIfMissing)
    {
        byte[] salt;
        if (File.Exists(_saltPath))
        {
            salt = File.ReadAllBytes(_saltPath);
            if (salt.Length != 32)
            {
                throw new InvalidDataException("会话盐文件长度异常");
            }
        }
        else if (createSaltIfMissing)
        {
            salt = RandomNumberGenerator.GetBytes(32);
            var dir = Path.GetDirectoryName(_saltPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllBytes(_saltPath, salt);
            LinuxAtomicFileStore.RestrictFilePermissions(_saltPath);
        }
        else
        {
            throw new InvalidDataException("缺少本地会话密钥盐文件");
        }

        var machineId = ReadMachineId();
        var ikm = Encoding.UTF8.GetBytes($"{machineId}|{Environment.UserName}|{LinuxClientConstants.AppId}");
        var info = Encoding.UTF8.GetBytes("zhengshi-wms-linux-session-aes256gcm-v1");
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 32, salt, info);
    }

    private static string ReadMachineId()
    {
        foreach (var path in new[] { "/etc/machine-id", "/var/lib/dbus/machine-id" })
        {
            try
            {
                if (File.Exists(path))
                {
                    var text = File.ReadAllText(path).Trim();
                    if (!string.IsNullOrEmpty(text))
                    {
                        return text;
                    }
                }
            }
            catch
            {
                // 忽略读取失败并回退
            }
        }
        return Environment.MachineName;
    }

    private static bool IsSecretServiceAvailable()
    {
        if (OperatingSystem.IsWindows())
        {
            return false;
        }
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS")))
        {
            return false;
        }
        try
        {
            var check = RunShortProcess("gdbus", "call --session --dest org.freedesktop.DBus --object-path /org/freedesktop/DBus --method org.freedesktop.DBus.NameHasOwner org.freedesktop.secrets", 1000);
            return check.ExitCode == 0 && check.StdOut.Contains("true", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static bool TryLookupSecretServiceKey(out byte[] key)
    {
        key = [];
        try
        {
            var res = RunShortProcess("secret-tool", $"lookup application {LinuxClientConstants.AppId} key session_master", 2000);
            if (res.ExitCode == 0 && !string.IsNullOrWhiteSpace(res.StdOut))
            {
                var decoded = Convert.FromBase64String(res.StdOut.Trim());
                if (decoded.Length == 32)
                {
                    key = decoded;
                    return true;
                }
            }
        }
        catch
        {
            // Secret Service 不可用时交由调用方回退
        }
        return false;
    }

    private static bool TryGetOrCreateSecretServiceKey(out byte[] key)
    {
        if (TryLookupSecretServiceKey(out key))
        {
            return true;
        }

        key = [];
        if (!IsSecretServiceAvailable())
        {
            return false;
        }

        try
        {
            var generated = RandomNumberGenerator.GetBytes(32);
            var b64 = Convert.ToBase64String(generated);
            var res = RunShortProcess(
                "secret-tool",
                $"store --label=\"{LinuxClientConstants.SecretServiceLabel}\" application {LinuxClientConstants.AppId} key session_master",
                2500,
                stdIn: b64);
            if (res.ExitCode == 0)
            {
                key = generated;
                return true;
            }
        }
        catch
        {
            // 忽略并降级
        }
        return false;
    }

    private static (int ExitCode, string StdOut) RunShortProcess(string fileName, string arguments, int timeoutMs, string? stdIn = null)
    {
        using var proc = new System.Diagnostics.Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = stdIn is not null,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };
        proc.Start();
        if (stdIn is not null)
        {
            proc.StandardInput.Write(stdIn);
            proc.StandardInput.Close();
        }
        var output = proc.StandardOutput.ReadToEnd();
        if (!proc.WaitForExit(timeoutMs))
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            return (-1, string.Empty);
        }
        return (proc.ExitCode, output);
    }
}
