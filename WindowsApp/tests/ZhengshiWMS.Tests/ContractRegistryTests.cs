using System.IO;
using System.Text.RegularExpressions;
using Xunit;
using ZhengshiWMS.Core.Api;

namespace ZhengshiWMS.Tests;

public sealed partial class ContractRegistryTests
{
    [Fact]
    public void AllRegisteredWindowsRoutesMustExistInBackendMainApi()
    {
        var mainApiPath = LocateRepoFile("api", "main.api");
        var backendRoutes = ParseMainApiRoutes(File.ReadAllText(mainApiPath));

        // 同步核对在 api/main.go 中手工注册的非 goctl 端点（与 scripts/verify-contracts.mjs 保持一致）
        var mainGoPath = LocateRepoFile("api", "main.go");
        var mainGoContent = File.ReadAllText(mainGoPath);
        if (mainGoContent.Contains("/app/version/upload", StringComparison.Ordinal))
        {
            backendRoutes.Add("POST /app/version/upload");
        }
        if (mainGoContent.Contains("NewDownloadRouter", StringComparison.Ordinal)
            || mainGoContent.Contains("/app/version/download", StringComparison.Ordinal))
        {
            backendRoutes.Add("GET /app/version/download");
        }

        Assert.True(backendRoutes.Count >= 80, $"解析到的后端路由数量异常偏低：{backendRoutes.Count}");

        foreach (var route in ApiRoutes.RegisteredRoutes)
        {
            var key = $"{route.Method.ToUpperInvariant()} {route.Path}";
            Assert.True(
                backendRoutes.Contains(key),
                $"WindowsApp 路由 {key} 未在后端 api/main.api 中注册");
        }
    }

    private static string LocateRepoFile(params string[] segments)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine([dir.FullName, .. segments]);
            if (File.Exists(candidate))
            {
                return candidate;
            }
            dir = dir.Parent;
        }
        throw new FileNotFoundException($"未能从测试目录向上定位到 {Path.Combine(segments)}");
    }

    private static HashSet<string> ParseMainApiRoutes(string content)
    {
        var routes = new HashSet<string>(StringComparer.Ordinal);
        var inServer = false;
        var inService = false;
        var currentPrefix = string.Empty;

        foreach (var rawLine in content.Replace("\r\n", "\n").Split('\n'))
        {
            var commentIdx = rawLine.IndexOf("//", StringComparison.Ordinal);
            var line = (commentIdx >= 0 ? rawLine[..commentIdx] : rawLine).Trim();
            if (string.IsNullOrEmpty(line)) continue;

            if (line.StartsWith("@server", StringComparison.Ordinal))
            {
                inServer = !line.Contains(')');
                currentPrefix = string.Empty;
                continue;
            }
            if (inServer)
            {
                var pm = PrefixRegex().Match(line);
                if (pm.Success)
                {
                    currentPrefix = pm.Groups[1].Value.Trim('"', '\'');
                }
                if (line.Contains(')')) inServer = false;
                continue;
            }

            if (ServiceOpenRegex().IsMatch(line))
            {
                inService = true;
                continue;
            }
            if (inService && line == "}")
            {
                inService = false;
                currentPrefix = string.Empty;
                continue;
            }

            if (inService)
            {
                var rm = RouteRegex().Match(line);
                if (rm.Success)
                {
                    var method = rm.Groups[1].Value.ToUpperInvariant();
                    var p1 = currentPrefix.Trim('/');
                    var p2 = rm.Groups[2].Value.Trim('/');
                    var full = "/" + string.Join('/', new[] { p1, p2 }.Where(s => !string.IsNullOrEmpty(s)));
                    routes.Add($"{method} {full}");
                }
            }
        }
        return routes;
    }

    [GeneratedRegex(@"^prefix\s*:\s*([^\s,)]+)")]
    private static partial Regex PrefixRegex();

    [GeneratedRegex(@"^service\s+\w+\s*\{")]
    private static partial Regex ServiceOpenRegex();

    [GeneratedRegex(@"^(get|post|put|delete|patch)\s+([^\s(]+)", RegexOptions.IgnoreCase)]
    private static partial Regex RouteRegex();
}
