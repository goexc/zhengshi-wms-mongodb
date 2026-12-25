using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Navigation;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Common;

/// <summary>
/// 后续阶段业务模块的优雅占位页：展示 Web 路由映射、计划上线阶段与模块能力说明，避免未实施菜单出现白屏或报错。
/// </summary>
public sealed partial class ModuleComingSoonViewModel : ObservableObject
{
    private readonly Func<string, Task> _navigateAsync;

    public string RoutePath { get; }
    public string Title { get; }
    public string GroupTitle { get; }
    public string Description { get; }
    public string PhaseLabel { get; }
    public bool IsAclDeferred => RoutePath.StartsWith("/acl", StringComparison.OrdinalIgnoreCase);
    public string ScopeHint => IsAclDeferred
        ? "当前版本聚焦核心业务域（Phase 1–5），系统与权限管理模块规划于 Phase 6 迁移，现阶段请继续在 Web 管理后台操作。"
        : "该业务模块已纳入 WindowsApp 对齐路线图，将在对应里程碑交付原生桌面视图（与 Web 共享同一套接口与权限）。";

    public ModuleComingSoonViewModel(string routePath, Func<string, Task> navigateAsync)
    {
        _navigateAsync = navigateAsync;
        RoutePath = MenuNormalizer.NormalizeRoutePath(routePath);
        var descriptor = HomeWorkspaceHelper.FindModule(RoutePath);
        Title = descriptor?.Title ?? (MenuNormalizer.PageTitles.TryGetValue(RoutePath, out var title) ? title : RoutePath);
        GroupTitle = descriptor?.GroupTitle ?? "业务模块";
        Description = descriptor?.Description ?? "与 Web 端保持一致的业务功能与接口契约。";
        PhaseLabel = descriptor?.PhaseLabel ?? "后续阶段规划中";
    }

    [RelayCommand]
    private Task BackToHomeAsync() => _navigateAsync(RoutePaths.Home);

    [RelayCommand]
    private Task GoOutboundListAsync() => _navigateAsync(RoutePaths.OutboundReceipt);
}
