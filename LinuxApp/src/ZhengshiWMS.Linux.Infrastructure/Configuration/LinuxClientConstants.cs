namespace ZhengshiWMS.Linux.Infrastructure.Configuration;

public static class LinuxClientConstants
{
    public const string AppVersion = "1.0.0";
    public const long VersionCode = 10000;
    public const string AppId = "zhengshi-wms-linux";
    public const string DeviceType = "linux";

    public const string DisplayBackendEnv = "ZHENGSHI_WMS_BACKEND";
    public const string AppDirectoryName = "ZhengshiWMS";
    public const string ConfigFileName = "linuxapp.json";
    public const string SessionFileName = "session.dat";
    public const string SessionSaltFileName = "session.salt";
    public const string LogFileName = "linuxapp.log";
    public const string LockFileName = "zhengshi-wms.lock";
    public const string ActivationSocketName = "zhengshi-wms.activate.sock";

    public const string SecretServiceSchemaName = "cn.zhengshi.wms.linux.session";
    public const string SecretServiceLabel = "Zhengshi WMS Linux Session Key";
}
