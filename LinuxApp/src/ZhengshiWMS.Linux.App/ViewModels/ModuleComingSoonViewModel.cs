using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Navigation;

namespace ZhengshiWMS.Linux.App.ViewModels;

public sealed partial class ModuleComingSoonViewModel : ObservableObject
{
    private readonly Func<string, Task> _navigateAsync;

    public string RoutePath { get; }
    public string Title { get; }
    public string GroupTitle { get; }
    public string Description { get; }
    public string RoadmapText { get; }

    public ModuleComingSoonViewModel(string routePath, Func<string, Task> navigateAsync)
    {
        _navigateAsync = navigateAsync;
        RoutePath = routePath;
        var desc = HomeWorkspaceHelper.FindModule(routePath);
        Title = desc?.Title ?? routePath;
        GroupTitle = desc?.GroupTitle ?? "业务模块";
        Description = desc?.Description ?? "该模块将在后续阶段逐步迁入 Linux 原生桌面端。";
        RoadmapText = $"当前为 Linux 客户端 Phase 1（核心壳层 + 仓管出库主链路 MVP）。「{Title}（{RoutePath}）」排期在 Phase 2+ 持续对齐，期间可直接使用 Web 管理后台操作。";
    }

    [RelayCommand]
    private Task BackToHomeAsync() => _navigateAsync(RoutePaths.Home);

    [RelayCommand]
    private Task OpenOutboundAsync() => _navigateAsync(RoutePaths.OutboundReceipt);
}
