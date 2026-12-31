using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Linux.App;
using ZhengshiWMS.Linux.App.ViewModels;
using ZhengshiWMS.Linux.App.Views;
using ZhengshiWMS.Linux.Infrastructure.Diagnostics;
using ZhengshiWMS.Linux.Infrastructure.Export;
using ZhengshiWMS.Linux.Infrastructure.Storage;
using ZhengshiWMS.Linux.Infrastructure.SystemInfo;

[assembly: AvaloniaTestApplication(typeof(ZhengshiWMS.Linux.Tests.TestAppBuilder))]

namespace ZhengshiWMS.Linux.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<ZhengshiWMS.Linux.App.App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions
            {
                UseHeadlessDrawing = false
            });
}

[CollectionDefinition("AvaloniaHeadless", DisableParallelization = true)]
public sealed class AvaloniaHeadlessCollection { }

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaHeadlessSmokeTests
{
    [AvaloniaFact]
    public void Phase0DiagnosticsWindow_LoadsAndSwitchesPaperPreset()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"zhengshi-headless-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var env = new LinuxEnvironmentSnapshot(
                OsPrettyName: "AlmaLinux 10.3 (Test)",
                KernelDescription: "Linux 6.12",
                Architecture: "X64",
                SessionType: "wayland",
                CurrentDesktop: "Aero7DWM",
                WaylandDisplay: "wayland-1",
                X11Display: ":1",
                BackendDecision: new DisplayBackendDecision(DisplayBackendChoice.Wayland, "Headless 测试", true, true),
                HasStatusNotifierWatcher: true,
                HasSecretService: false,
                InputMethodSummary: "GTK_IM_MODULE=ibus",
                ResolvedCjkFontFamily: "Noto Sans CJK SC",
                CupsAvailable: false,
                DefaultPrinter: string.Empty,
                InstalledPrinters: []);

            using var http = new HttpClient();
            var sessionStore = new LinuxSessionStore(Path.Combine(tempDir, "session.dat"), allowSecretService: false);
            var logger = new LinuxRedactedLogger(Path.Combine(tempDir, "test.log"));
            var vm = new Phase0DiagnosticsViewModel(
                env,
                env.BackendDecision,
                http,
                sessionStore,
                new LinuxExcelReportExporter(),
                logger);

            Assert.NotNull(vm.PreviewImage);
            Assert.Equal(DeliveryPaperPresets.Order.Count, vm.PaperPresets.Count);

            var window = new Phase0DiagnosticsWindow(vm);
            window.Show();
            Assert.True(window.IsVisible);

            vm.SelectedPreset = vm.PaperPresets.Last();
            Assert.NotNull(vm.PreviewImage);
            Assert.Contains("A4", vm.PreviewCaption);

            vm.ScanInputText = "CK20261231001";
            vm.TriggerScanLookupCommand.Execute(null);
            Assert.Contains("CK20261231001", vm.LastScanResult);

            window.Close();
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
