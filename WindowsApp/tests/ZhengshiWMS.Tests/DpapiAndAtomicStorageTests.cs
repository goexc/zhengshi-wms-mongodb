using System.IO;
using System.Text;
using Xunit;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Infrastructure.Storage;

namespace ZhengshiWMS.Tests;

public sealed class DpapiAndAtomicStorageTests
{
    [Fact]
    public void DpapiSessionStoreEncryptsAndRecoversFromBackup()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "wms-dpapi-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var path = Path.Combine(tempDir, "session.dat");
            var store = new DpapiSessionStore(path);

            var first = new CachedSession
            {
                Token = "secret-token-alpha",
                ExpiresAt = 1800000000,
                Mobile = "13800001111",
                ApiBaseUrl = ClientConstants.DefaultApiBaseUrl
            };
            store.Save(first);

            // 验证磁盘内容不是明文
            var onDisk = File.ReadAllText(path, Encoding.UTF8);
            Assert.DoesNotContain("secret-token-alpha", onDisk);

            var second = new CachedSession
            {
                Token = "secret-token-beta",
                ExpiresAt = 1800003600,
                Mobile = "13800002222",
                ApiBaseUrl = ClientConstants.DefaultApiBaseUrl
            };
            store.Save(second);
            Assert.True(File.Exists(path + AtomicFileStore.BackupSuffix));

            // 模拟主文件写入中断/损坏，自动回退 .bak 恢复
            File.WriteAllBytes(path, [1, 2, 3, 4, 5]);
            var recovered = store.Load();
            Assert.NotNull(recovered);
            Assert.Equal("secret-token-alpha", recovered!.Token);

            store.Delete();
            Assert.False(File.Exists(path));
            Assert.False(File.Exists(path + AtomicFileStore.BackupSuffix));
            Assert.Null(store.Load());
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void JsonAppConfigStoreSavesAndRecoversCorruptedPrimaryFromBackup()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "wms-cfg-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var path = Path.Combine(tempDir, "windowsapp.json");
            var store = new JsonAppConfigStore(path);

            var cfg1 = AppConfig.CreateDefault();
            cfg1.Mobile = "13900001111";
            cfg1.DeliveryPrint.PrinterName = "Xiaomi K200";
            cfg1.DeliveryPrint.Copies = 3;
            store.Save(cfg1);

            var cfg2 = AppConfig.CreateDefault();
            cfg2.Mobile = "13900002222";
            store.Save(cfg2);

            // 损坏主文件
            File.WriteAllText(path, "{broken json");
            var loaded = store.Load();
            Assert.Equal("13900001111", loaded.Mobile);
            Assert.Equal("Xiaomi K200", loaded.DeliveryPrint.PrinterName);
            Assert.Equal(3, loaded.DeliveryPrint.Copies);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }
}
