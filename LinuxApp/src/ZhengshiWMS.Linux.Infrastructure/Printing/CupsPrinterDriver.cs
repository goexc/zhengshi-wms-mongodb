using System.Diagnostics;
using ZhengshiWMS.Core.Printing;

namespace ZhengshiWMS.Linux.Infrastructure.Printing;

public sealed record CupsPrinterDiscoveryResult(
    bool CupsAvailable,
    IReadOnlyList<string> Printers,
    string DefaultPrinter,
    string DiagnosticMessage);

public sealed record CupsPrintJobSpec(
    string PrinterName,
    string JobTitle,
    string MediaOption,
    int? OrientationRequested,
    bool RotatePdf90Cw,
    IReadOnlyList<string> ExtraOptions,
    string MatchNote);

/// <summary>
/// Linux CUPS 打印机枚举与静默 PDF 直打驱动（通过标准 lpstat / lpoptions / lp 工具，支持 AlmaLinux 10 CUPS 2.4+）。
/// </summary>
public static class CupsPrinterDriver
{
    public static CupsPrinterDiscoveryResult ListInstalledPrinters()
    {
        if (!OperatingSystem.IsLinux())
        {
            return new CupsPrinterDiscoveryResult(false, [], string.Empty, "当前非 Linux 环境，跳过 CUPS 枚举");
        }

        var lpstatRes = RunCommand("lpstat", ["-e"], 2500);
        if (lpstatRes.NotFound)
        {
            return new CupsPrinterDiscoveryResult(
                false,
                [],
                string.Empty,
                "未安装 CUPS 客户端（lpstat 不可用）；如需直接打印请执行：sudo dnf install -y cups cups-client && sudo systemctl enable --now cups");
        }

        var printers = ParseLpstatPrinters(lpstatRes.StdOut);
        var defaultRes = RunCommand("lpstat", ["-d"], 2000);
        var defaultPrinter = ParseLpstatDefaultPrinter(defaultRes.StdOut);

        if (!string.IsNullOrEmpty(defaultPrinter) && !printers.Contains(defaultPrinter, StringComparer.Ordinal))
        {
            var merged = new List<string>(printers.Count + 1) { defaultPrinter };
            merged.AddRange(printers);
            printers = merged;
        }

        var msg = printers.Count > 0
            ? $"CUPS 已就绪，检测到 {printers.Count} 台打印机（默认：{(string.IsNullOrEmpty(defaultPrinter) ? "未设默认" : defaultPrinter)}）"
            : "CUPS 客户端可用，但尚未配置打印机队列（可先使用「导出 PDF」验证排版，或在系统设置/CUPS 中添加打印机）";

        return new CupsPrinterDiscoveryResult(true, printers, defaultPrinter, msg);
    }

    public static IReadOnlyList<string> QuerySupportedPageSizes(string printerName)
    {
        if (!OperatingSystem.IsLinux() || string.IsNullOrWhiteSpace(printerName))
        {
            return [];
        }

        var res = RunCommand("lpoptions", ["-p", printerName.Trim(), "-l"], 2500);
        return res.ExitCode == 0 ? ParseLpoptionsPageSizes(res.StdOut) : [];
    }

    public static CupsPrintJobSpec BuildDeliveryPrintJob(
        string printerName,
        string? presetKey,
        string jobTitle,
        IReadOnlyList<string>? supportedPageSizes = null)
    {
        var key = DeliveryPaperPresets.NormalizePreset(presetKey);
        var sizes = supportedPageSizes ?? [];

        switch (key)
        {
            case DeliveryPaperPresets.A5LandscapeA5R:
            {
                var a5r = sizes.FirstOrDefault(s =>
                    s.Contains("A5R", StringComparison.OrdinalIgnoreCase)
                    || s.Contains("A5Rotated", StringComparison.OrdinalIgnoreCase)
                    || s.Contains("A5.Rotated", StringComparison.OrdinalIgnoreCase));

                if (!string.IsNullOrEmpty(a5r))
                {
                    return new CupsPrintJobSpec(
                        printerName.Trim(),
                        jobTitle,
                        MediaOption: a5r,
                        OrientationRequested: null,
                        RotatePdf90Cw: false,
                        ExtraOptions: ["print-scaling=none", "fit-to-page=false"],
                        MatchNote: $"已匹配 CUPS 驱动纸型 {a5r}（210×148mm 横放直出）");
                }

                return new CupsPrintJobSpec(
                    printerName.Trim(),
                    jobTitle,
                    MediaOption: "Custom.210x148mm",
                    OrientationRequested: null,
                    RotatePdf90Cw: false,
                    ExtraOptions: ["print-scaling=none", "fit-to-page=false"],
                    MatchNote: "下发 CUPS 自定义纸型 Custom.210x148mm（A5R 横放无缩放直出）");
            }

            case DeliveryPaperPresets.A5LandscapeRotated:
                return new CupsPrintJobSpec(
                    printerName.Trim(),
                    jobTitle,
                    MediaOption: "iso_a5_148x210mm",
                    OrientationRequested: 3,
                    RotatePdf90Cw: true,
                    ExtraOptions: ["print-scaling=none", "fit-to-page=false"],
                    MatchNote: "已自动将 PDF 顺时针旋转 90° 匹配竖放 A5 纸盒（iso_a5_148x210mm）");

            case DeliveryPaperPresets.A5Portrait:
                return new CupsPrintJobSpec(
                    printerName.Trim(),
                    jobTitle,
                    MediaOption: "iso_a5_148x210mm",
                    OrientationRequested: 3,
                    RotatePdf90Cw: false,
                    ExtraOptions: ["print-scaling=none", "fit-to-page=false"],
                    MatchNote: "下发标准 A5 纵向（iso_a5_148x210mm）");

            default:
                return new CupsPrintJobSpec(
                    printerName.Trim(),
                    jobTitle,
                    MediaOption: "iso_a4_210x297mm",
                    OrientationRequested: 3,
                    RotatePdf90Cw: false,
                    ExtraOptions: ["print-scaling=none", "fit-to-page=false"],
                    MatchNote: "下发标准 A4 纵向一页两联（iso_a4_210x297mm）");
        }
    }

    public static IReadOnlyList<string> BuildLpArguments(CupsPrintJobSpec spec, string pdfFilePath)
    {
        var args = new List<string>
        {
            "-d", spec.PrinterName,
            "-t", string.IsNullOrWhiteSpace(spec.JobTitle) ? "ZhengshiWMS" : spec.JobTitle.Trim(),
            "-o", $"media={spec.MediaOption}"
        };

        if (spec.OrientationRequested is >= 3 and <= 6)
        {
            args.Add("-o");
            args.Add($"orientation-requested={spec.OrientationRequested.Value}");
        }

        foreach (var opt in spec.ExtraOptions)
        {
            if (!string.IsNullOrWhiteSpace(opt))
            {
                args.Add("-o");
                args.Add(opt.Trim());
            }
        }

        args.Add("--");
        args.Add(pdfFilePath);
        return args;
    }

    public static string PrintDeliveryDirect(DeliveryPrintDocument document, string printerName, DeliveryPrintPlan plan)
    {
        if (string.IsNullOrWhiteSpace(printerName))
        {
            throw new InvalidOperationException("请先选择目标打印机");
        }

        var supportedSizes = QuerySupportedPageSizes(printerName);
        var title = string.IsNullOrWhiteSpace(document.Order.Code) ? "送货单" : $"送货单-{document.Order.Code.Trim()}";
        var spec = BuildDeliveryPrintJob(printerName, plan.Spec.Key, title, supportedSizes);

        var tempPdf = Path.Combine(Path.GetTempPath(), $"zhengshi-wms-print-{Guid.NewGuid():N}.pdf");
        try
        {
            SkiaDeliveryPrintEngine.ExportPdf(tempPdf, document, plan, rotateLandscape90Cw: spec.RotatePdf90Cw);
            var args = BuildLpArguments(spec, tempPdf);
            var res = RunCommand("lp", args, 15000);
            if (res.NotFound)
            {
                throw new InvalidOperationException("系统未安装 CUPS 的 lp 命令，请先安装 cups / cups-client。");
            }
            if (res.ExitCode != 0)
            {
                throw new InvalidOperationException($"CUPS 提交打印任务失败（exit={res.ExitCode}）：{res.StdErr.Trim()}");
            }
            return string.IsNullOrWhiteSpace(res.StdOut) ? spec.MatchNote : $"{res.StdOut.Trim()}（{spec.MatchNote}）";
        }
        finally
        {
            try
            {
                if (File.Exists(tempPdf))
                {
                    File.Delete(tempPdf);
                }
            }
            catch
            {
                // 忽略临时文件清理异常
            }
        }
    }

    public static string PrintReportDirect(ReportPrintDocument document, string printerName, ReportPrintPlan plan)
    {
        if (string.IsNullOrWhiteSpace(printerName))
        {
            throw new InvalidOperationException("请先选择目标打印机");
        }

        var title = string.IsNullOrWhiteSpace(document.DocumentJobName) ? "正时对账报表" : document.DocumentJobName.Trim();
        var spec = new CupsPrintJobSpec(
            PrinterName: printerName.Trim(),
            JobTitle: title,
            MediaOption: "iso_a4_210x297mm",
            OrientationRequested: 4, // landscape
            RotatePdf90Cw: false,
            ExtraOptions: ["print-scaling=none", "fit-to-page=false"],
            MatchNote: "A4 横向（297×210mm）无缩放直打");

        var tempPdf = Path.Combine(Path.GetTempPath(), $"zhengshi-wms-report-{Guid.NewGuid():N}.pdf");
        try
        {
            SkiaReportPrintEngine.ExportPdf(tempPdf, document, plan);
            var args = BuildLpArguments(spec, tempPdf);
            var res = RunCommand("lp", args, 15000);
            if (res.NotFound)
            {
                throw new InvalidOperationException("系统未安装 CUPS 的 lp 命令，请先安装 cups / cups-client。");
            }
            if (res.ExitCode != 0)
            {
                throw new InvalidOperationException($"CUPS 提交报表打印失败（exit={res.ExitCode}）：{res.StdErr.Trim()}");
            }
            return string.IsNullOrWhiteSpace(res.StdOut) ? spec.MatchNote : $"{res.StdOut.Trim()}（{spec.MatchNote}）";
        }
        finally
        {
            try
            {
                if (File.Exists(tempPdf)) File.Delete(tempPdf);
            }
            catch { }
        }
    }

    public static IReadOnlyList<string> ParseLpstatPrinters(string stdout)
    {
        if (string.IsNullOrWhiteSpace(stdout)) return [];
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = raw.Trim();
            if (string.IsNullOrEmpty(trimmed)) continue;
            var name = trimmed.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries)[0];
            if (!string.IsNullOrEmpty(name) && seen.Add(name))
            {
                list.Add(name);
            }
        }
        return list;
    }

    public static string ParseLpstatDefaultPrinter(string stdout)
    {
        if (string.IsNullOrWhiteSpace(stdout)) return string.Empty;
        foreach (var raw in stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = raw.IndexOf(':');
            if (idx >= 0 && idx + 1 < raw.Length)
            {
                var candidate = raw[(idx + 1)..].Trim();
                if (!string.IsNullOrEmpty(candidate) && !candidate.Contains(' '))
                {
                    return candidate;
                }
            }
        }
        return string.Empty;
    }

    public static IReadOnlyList<string> ParseLpoptionsPageSizes(string stdout)
    {
        if (string.IsNullOrWhiteSpace(stdout)) return [];
        foreach (var raw in stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (raw.StartsWith("PageSize/", StringComparison.OrdinalIgnoreCase)
                || raw.StartsWith("media/", StringComparison.OrdinalIgnoreCase))
            {
                var colon = raw.IndexOf(':');
                if (colon >= 0 && colon + 1 < raw.Length)
                {
                    return raw[(colon + 1)..]
                        .Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries)
                        .Select(s => s.TrimStart('*'))
                        .Where(s => !string.IsNullOrWhiteSpace(s))
                        .ToList();
                }
            }
        }
        return [];
    }

    private static (int ExitCode, string StdOut, string StdErr, bool NotFound) RunCommand(
        string fileName,
        IReadOnlyList<string> args,
        int timeoutMs)
    {
        try
        {
            using var proc = new System.Diagnostics.Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = fileName,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };
            foreach (var a in args)
            {
                proc.StartInfo.ArgumentList.Add(a);
            }

            proc.Start();
            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            if (!proc.WaitForExit(timeoutMs))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return (-1, stdout, "命令执行超时", false);
            }
            return (proc.ExitCode, stdout, stderr, false);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return (-1, string.Empty, $"{fileName} not found", true);
        }
    }
}
