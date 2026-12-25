namespace ZhengshiWMS.Core.Export;

public enum ExcelTextAlign
{
    Left,
    Center,
    Right
}

public sealed record ExcelCellMerge(int FirstRow, int FirstColumn, int LastRow, int LastColumn);

/// <summary>
/// 底部高亮汇总行（例如 1:1 复刻 Web 报表的黄底总计行，支持行内局部合并与特定列数字格式）。
/// MergeRanges 使用 0-based 列号 (FirstColumn, LastColumn)。
/// </summary>
public sealed record ExcelSummaryRow(
    IReadOnlyList<object?> Values,
    IReadOnlyList<(int FirstColumn, int LastColumn)>? ColumnMerges = null,
    IReadOnlyDictionary<int, string>? ColumnNumberFormats = null,
    IReadOnlyDictionary<int, ExcelTextAlign>? ColumnAlignments = null);

public sealed record ExcelTableSheet(
    string SheetName,
    string? TitleBanner,
    string? SubtitleBanner,
    IReadOnlyList<string> Headers,
    IReadOnlyList<IReadOnlyList<object?>> Rows,
    IReadOnlyList<string?>? ColumnNumberFormats = null,
    IReadOnlyList<ExcelCellMerge>? Merges = null,
    IReadOnlyList<string>? FooterLines = null,
    bool FreezeHeaderRow = true,
    IReadOnlyList<double?>? ColumnWidths = null,
    IReadOnlyList<ExcelTextAlign?>? ColumnAlignments = null,
    ExcelSummaryRow? SummaryRow = null);

public interface IExcelReportExporter
{
    void ExportWorkbook(string filePath, IReadOnlyList<ExcelTableSheet> sheets);
    void ExportCsvUtf8Bom(string filePath, IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string?>> rows);
}

public interface IAppUpdateService
{
    Task<Contracts.AppVersionCheckData> CheckForUpdatesAsync(CancellationToken ct = default);
    Task<string> DownloadInstallerAsync(Contracts.AppVersionCheckData versionInfo, IProgress<double>? progress = null, CancellationToken ct = default);
    void LaunchInstaller(string installerPath);
    void OpenDownloadUrlInBrowser(string url);
}

public interface IAttachmentFileService
{
    bool IsImageReference(string? reference);
    string ResolveFileName(string reference);
    Task<string> DownloadToPreviewCacheAsync(string reference, IProgress<double>? progress = null, CancellationToken ct = default);
    Task SaveAsAsync(string reference, string destinationFilePath, IProgress<double>? progress = null, CancellationToken ct = default);
    void OpenWithDefaultApp(string localFilePath);
    void CleanupPreviewCache();
}

public interface IClipboardService
{
    void SetText(string text);
}
