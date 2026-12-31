using System.Diagnostics;
using System.Runtime.InteropServices;
using SkiaSharp;
using ZhengshiWMS.Linux.Infrastructure.Configuration;
using ZhengshiWMS.Linux.Infrastructure.Printing;

namespace ZhengshiWMS.Linux.Infrastructure.SystemInfo;

public enum DisplayBackendChoice
{
    Wayland,
    X11
}

public sealed record DisplayBackendDecision(
    DisplayBackendChoice Selected,
    string Reason,
    bool HasWaylandSocket,
    bool HasX11Display);

public sealed record LinuxEnvironmentSnapshot(
    string OsPrettyName,
    string KernelDescription,
    string Architecture,
    string SessionType,
    string CurrentDesktop,
    string WaylandDisplay,
    string X11Display,
    DisplayBackendDecision BackendDecision,
    bool HasStatusNotifierWatcher,
    bool HasSecretService,
    string InputMethodSummary,
    string ResolvedCjkFontFamily,
    bool CupsAvailable,
    string DefaultPrinter,
    IReadOnlyList<string> InstalledPrinters);

/// <summary>
/// 运行时 Linux 桌面环境探测与 Wayland / XWayland(X11) 双后端决策器。
/// </summary>
public static class LinuxDesktopEnvironment
{
    public static DisplayBackendDecision ResolveDisplayBackend(
        string? explicitOverride = null,
        string? waylandDisplay = null,
        string? x11Display = null,
        string? xdgRuntimeDir = null,
        bool isLinux = true)
    {
        if (!isLinux)
        {
            return new DisplayBackendDecision(DisplayBackendChoice.X11, "非 Linux 平台默认平台检测", false, false);
        }

        var envOverride = (explicitOverride ?? Environment.GetEnvironmentVariable(LinuxClientConstants.DisplayBackendEnv) ?? string.Empty).Trim().ToLowerInvariant();
        var wl = (waylandDisplay ?? Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") ?? string.Empty).Trim();
        var x11 = (x11Display ?? Environment.GetEnvironmentVariable("DISPLAY") ?? string.Empty).Trim();
        var runtimeDir = (xdgRuntimeDir ?? Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") ?? string.Empty).Trim();

        var hasWayland = !string.IsNullOrEmpty(wl) &&
                         (string.IsNullOrEmpty(runtimeDir) || File.Exists(Path.Combine(runtimeDir, wl)) || Path.IsPathRooted(wl));
        var hasX11 = !string.IsNullOrEmpty(x11);

        if (envOverride is "wayland" or "wl")
        {
            return hasWayland
                ? new DisplayBackendDecision(DisplayBackendChoice.Wayland, $"环境变量 {LinuxClientConstants.DisplayBackendEnv}=wayland 指定原生 Wayland", hasWayland, hasX11)
                : new DisplayBackendDecision(DisplayBackendChoice.X11, $"指定了 wayland 但未检测到有效 WAYLAND_DISPLAY，自动回退 X11/XWayland", hasWayland, hasX11);
        }

        if (envOverride is "x11" or "xwayland" or "xorg")
        {
            return new DisplayBackendDecision(DisplayBackendChoice.X11, $"环境变量 {LinuxClientConstants.DisplayBackendEnv}={envOverride} 指定 X11/XWayland", hasWayland, hasX11);
        }

        // auto 策略：检测到原生 Wayland 套接字时优先 Wayland；无 Wayland 时回退 X11/XWayland
        if (hasWayland)
        {
            return new DisplayBackendDecision(
                DisplayBackendChoice.Wayland,
                hasX11
                    ? "自动模式：检测到 Wayland 会话（原生 Wayland 优先，可随时设 ZHENGSHI_WMS_BACKEND=x11 回退 XWayland）"
                    : "自动模式：纯 Wayland 会话（无 X11 DISPLAY），启用原生 Wayland",
                hasWayland,
                hasX11);
        }

        return new DisplayBackendDecision(
            DisplayBackendChoice.X11,
            hasX11 ? "自动模式：未检测到 Wayland 套接字，使用 X11 / XWayland" : "自动模式：未检测到图形会话环境变量",
            hasWayland,
            hasX11);
    }

    public static LinuxEnvironmentSnapshot Probe()
    {
        var osName = ReadOsPrettyName();
        var kernel = RuntimeInformation.OSDescription;
        var arch = RuntimeInformation.ProcessArchitecture.ToString();
        var sessionType = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") ?? string.Empty;
        var desktop = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? string.Empty;
        var wl = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") ?? string.Empty;
        var x11 = Environment.GetEnvironmentVariable("DISPLAY") ?? string.Empty;

        var decision = ResolveDisplayBackend(isLinux: OperatingSystem.IsLinux());
        var hasTray = OperatingSystem.IsLinux() && HasDbusNameOwner("org.kde.StatusNotifierWatcher");
        var hasSecret = OperatingSystem.IsLinux() && HasDbusNameOwner("org.freedesktop.secrets");

        var imParts = new List<string>();
        foreach (var k in new[] { "GTK_IM_MODULE", "QT_IM_MODULE", "XMODIFIERS" })
        {
            var v = Environment.GetEnvironmentVariable(k);
            if (!string.IsNullOrWhiteSpace(v)) imParts.Add($"{k}={v}");
        }
        var imSummary = imParts.Count > 0 ? string.Join(" | ", imParts) : "未设置";

        var cjkFont = SkiaDeliveryPrintEngine.ResolveCjkFontFamilyName();
        var cupsProbe = CupsPrinterDriver.ListInstalledPrinters();

        return new LinuxEnvironmentSnapshot(
            OsPrettyName: osName,
            KernelDescription: kernel,
            Architecture: arch,
            SessionType: string.IsNullOrWhiteSpace(sessionType) ? "未知" : sessionType,
            CurrentDesktop: string.IsNullOrWhiteSpace(desktop) ? "未知" : desktop,
            WaylandDisplay: string.IsNullOrWhiteSpace(wl) ? "(未设置)" : wl,
            X11Display: string.IsNullOrWhiteSpace(x11) ? "(未设置)" : x11,
            BackendDecision: decision,
            HasStatusNotifierWatcher: hasTray,
            HasSecretService: hasSecret,
            InputMethodSummary: imSummary,
            ResolvedCjkFontFamily: cjkFont,
            CupsAvailable: cupsProbe.CupsAvailable,
            DefaultPrinter: cupsProbe.DefaultPrinter,
            InstalledPrinters: cupsProbe.Printers);
    }

    public static bool HasDbusNameOwner(string busName)
    {
        if (!OperatingSystem.IsLinux())
        {
            return false;
        }
        try
        {
            using var proc = new System.Diagnostics.Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "gdbus",
                    Arguments = $"call --session --dest org.freedesktop.DBus --object-path /org/freedesktop/DBus --method org.freedesktop.DBus.NameHasOwner {busName}",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };
            proc.Start();
            var stdout = proc.StandardOutput.ReadToEnd();
            if (!proc.WaitForExit(1500))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return false;
            }
            return proc.ExitCode == 0 && stdout.Contains("true", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static string ReadOsPrettyName()
    {
        try
        {
            if (File.Exists("/etc/os-release"))
            {
                foreach (var line in File.ReadAllLines("/etc/os-release"))
                {
                    if (line.StartsWith("PRETTY_NAME=", StringComparison.Ordinal))
                    {
                        return line["PRETTY_NAME=".Length..].Trim().Trim('"');
                    }
                }
            }
        }
        catch
        {
            // 忽略
        }
        return RuntimeInformation.OSDescription;
    }
}
