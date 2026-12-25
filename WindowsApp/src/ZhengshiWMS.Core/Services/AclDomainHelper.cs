using System.Globalization;
using System.Text.RegularExpressions;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;

namespace ZhengshiWMS.Core.Services;

public sealed record TreeSelectOption(string Id, string Name, string DisplayLabel, int Depth);

/// <summary>
/// Phase 6 ACL 与系统配置纯托管校验、树形排序/扁平化、版本号校验及下载地址拼装辅助类。
/// </summary>
public static partial class AclDomainHelper
{
    public static List<AclApiItem> SortApiTree(IEnumerable<AclApiItem>? roots)
    {
        if (roots is null) return [];
        return roots
            .OrderBy(x => x.SortId)
            .ThenBy(x => x.CreatedAt)
            .Select(x => new AclApiItem
            {
                Id = x.Id,
                Type = x.Type,
                SortId = x.SortId,
                ParentId = x.ParentId,
                Uri = x.Uri,
                Method = x.Method,
                Name = x.Name,
                Remark = x.Remark,
                CreatedAt = x.CreatedAt,
                UpdatedAt = x.UpdatedAt,
                Children = SortApiTree(x.Children)
            })
            .ToList();
    }

    public static List<TreeSelectOption> BuildDepartmentOptions(
        IEnumerable<AclDepartmentItem>? roots,
        string? excludeSubtreeId = null)
    {
        var result = new List<TreeSelectOption>();
        if (roots is null) return result;

        void Walk(IEnumerable<AclDepartmentItem> nodes, int depth)
        {
            foreach (var n in nodes)
            {
                if (!string.IsNullOrWhiteSpace(excludeSubtreeId)
                    && string.Equals(n.Id, excludeSubtreeId, StringComparison.Ordinal))
                {
                    continue;
                }
                var prefix = depth == 0 ? string.Empty : new string(' ', depth * 3) + "└ ";
                result.Add(new TreeSelectOption(n.Id, n.Name, $"{prefix}{n.Name}", depth));
                if (n.Children is { Count: > 0 })
                {
                    Walk(n.Children, depth + 1);
                }
            }
        }
        Walk(roots, 0);
        return result;
    }

    public static List<TreeSelectOption> BuildMenuParentOptions(
        IEnumerable<MenuNode>? roots,
        string? excludeSubtreeId = null)
    {
        var result = new List<TreeSelectOption>();
        if (roots is null) return result;

        void Walk(IEnumerable<MenuNode> nodes, int depth)
        {
            foreach (var n in nodes)
            {
                if (n.Type != 1) continue; // 只有菜单类型允许作为上级节点
                if (!string.IsNullOrWhiteSpace(excludeSubtreeId)
                    && string.Equals(n.Id, excludeSubtreeId, StringComparison.Ordinal))
                {
                    continue;
                }
                var title = !string.IsNullOrWhiteSpace(n.Meta?.Title) ? n.Meta.Title : n.Name;
                var prefix = depth == 0 ? string.Empty : new string(' ', depth * 3) + "└ ";
                result.Add(new TreeSelectOption(n.Id, title, $"{prefix}{title}", depth));
                if (n.Children is { Count: > 0 })
                {
                    Walk(n.Children, depth + 1);
                }
            }
        }
        Walk(roots, 0);
        return result;
    }

    public static List<TreeSelectOption> BuildApiModuleOptions(
        IEnumerable<AclApiItem>? roots,
        string? excludeSubtreeId = null)
    {
        var result = new List<TreeSelectOption>();
        if (roots is null) return result;

        void Walk(IEnumerable<AclApiItem> nodes, int depth)
        {
            foreach (var n in nodes)
            {
                if (n.Type != 1) continue; // 只有模块节点允许作为上级节点
                if (!string.IsNullOrWhiteSpace(excludeSubtreeId)
                    && string.Equals(n.Id, excludeSubtreeId, StringComparison.Ordinal))
                {
                    continue;
                }
                var prefix = depth == 0 ? string.Empty : new string(' ', depth * 3) + "└ ";
                result.Add(new TreeSelectOption(n.Id, n.Name, $"{prefix}{n.Name}", depth));
                if (n.Children is { Count: > 0 })
                {
                    Walk(n.Children, depth + 1);
                }
            }
        }
        Walk(roots, 0);
        return result;
    }

    public static string? ValidateUserAdd(AclUserAddRequest req)
    {
        var name = req.Name?.Trim() ?? string.Empty;
        if (name.Length < 2 || name.Length > 21) return "账号名称必填，长度需在 2 ~ 21 个字符之间";
        if (string.IsNullOrEmpty(req.Password) || req.Password.Length < 6 || req.Password != req.Password.Trim())
            return "初始密码至少 6 位，且不能包含首尾空格";
        if (!AclStatuses.Sexes.Contains(req.Sex)) return "请选择性别（男 / 女）";
        if (string.IsNullOrWhiteSpace(req.DepartmentId)) return "请选择所属部门";
        if (req.RolesId is null || req.RolesId.Count == 0) return "请至少分配 1 个启用角色";
        if (!BackendMobileRegex().IsMatch(req.Mobile?.Trim() ?? string.Empty))
            return "请输入有效的 11 位手机号码（暂支持 13/14/15/17/18/19 号段）";
        if (!string.IsNullOrWhiteSpace(req.Email) && !SimpleEmailRegex().IsMatch(req.Email.Trim()))
            return "请输入有效的电子邮箱地址";
        if (!string.Equals(req.Status, AclStatuses.Enabled, StringComparison.Ordinal))
            return "新增账号初始状态必须为「启用」";
        return null;
    }

    public static string? ValidateUserUpdate(AclUserUpdateRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Id)) return "缺少账号 ID";
        var name = req.Name?.Trim() ?? string.Empty;
        if (name.Length < 2 || name.Length > 21) return "账号名称必填，长度需在 2 ~ 21 个字符之间";
        if (!AclStatuses.Sexes.Contains(req.Sex)) return "请选择性别（男 / 女）";
        if (string.IsNullOrWhiteSpace(req.DepartmentId)) return "请选择所属部门";
        if (req.RolesId is null || req.RolesId.Count == 0) return "请至少分配 1 个启用角色";
        if (!BackendMobileRegex().IsMatch(req.Mobile?.Trim() ?? string.Empty))
            return "请输入有效的 11 位手机号码（暂支持 13/14/15/17/18/19 号段）";
        if (!string.IsNullOrWhiteSpace(req.Email) && !SimpleEmailRegex().IsMatch(req.Email.Trim()))
            return "请输入有效的电子邮箱地址";
        if (!AclStatuses.Editable.Contains(req.Status)) return "状态仅允许「启用」或「禁用」";
        return null;
    }

    public static string? ValidateRoleSave(AclRoleSaveRequest req)
    {
        var name = req.Name?.Trim() ?? string.Empty;
        if (name.Length < 2 || name.Length > 21) return "角色名称必填，长度需在 2 ~ 21 个字符之间";
        if (!AclStatuses.Editable.Contains(req.Status)) return "状态仅允许「启用」或「禁用」";
        if (!string.IsNullOrEmpty(req.Remark) && req.Remark.Trim().Length > 125) return "备注不能超过 125 个字符";
        return null;
    }

    public static string? ValidateMenuSave(MenuNode req)
    {
        if (req.Type is not (1 or 2)) return "类型仅允许 1（菜单）或 2（按钮）";
        if (string.IsNullOrWhiteSpace(req.Name)) return req.Type == 1 ? "请输入路由名称（Name）" : "请输入按钮名称";
        if (req.Type == 1 && string.IsNullOrWhiteSpace(req.Meta?.Title)) return "菜单显示标题（Title）不能为空";
        if (req.Type == 2 && string.IsNullOrWhiteSpace(req.ParentId)) return "按钮权限必须挂载在某个菜单下";
        return null;
    }

    public static string? ValidateApiSave(AclApiSaveRequest req)
    {
        if (req.Type is not (1 or 2)) return "类型仅允许 1（模块）或 2（API）";
        if (req.SortId < 0) return "排序号不能为负数";
        if (string.IsNullOrWhiteSpace(req.Name)) return "请输入名称";
        if (req.Type == 2)
        {
            if (string.IsNullOrWhiteSpace(req.Uri)) return "API 请求路径（URI）不能为空";
            if (!AclHttpMethods.All.Contains(req.Method)) return "请选择有效的 HTTP 方法（GET/POST/PUT/PATCH/DELETE）";
        }
        return null;
    }

    public static string? ValidateDepartmentSave(AclDepartmentSaveRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Name)) return "请输入部门名称";
        if (string.IsNullOrWhiteSpace(req.Code)) return "请输入部门编码";
        return null;
    }

    public static string? ValidateOperatingEntitySave(OperatingEntitySaveRequest req)
    {
        var name = req.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(name) || name.Length > 100) return "经营主体全称必填，且不超过 100 字";
        if (!string.IsNullOrEmpty(req.Code) && req.Code.Trim().Length > 32) return "主体编码不能超过 32 字符";
        if (!string.IsNullOrEmpty(req.ShortName) && req.ShortName.Trim().Length > 40) return "主体简称不能超过 40 字";
        if (!TaxpayerTypes.All.Contains(req.TaxpayerType)) return "请选择有效的纳税人类型";
        if (req.SortId < 0 || req.SortId > 99999) return "排序号需在 0 ~ 99999 之间";
        if (!string.IsNullOrEmpty(req.Remark) && req.Remark.Trim().Length > 500) return "备注不能超过 500 字";
        return null;
    }

    public static string? ValidateAppVersionSave(AppVersionSaveRequest req, bool isCreate, bool isPublishedEdit)
    {
        if (!AppVersionPlatforms.All.Contains(req.Platform)) return "平台仅允许 Android 或 Windows";
        var ver = req.VersionName?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(ver) || ver.Length > 32 || !SemVerRegex().IsMatch(ver))
            return "展示版本号格式无效（示例：3.6.0 或 2.2.1-beta.1）";
        if (req.VersionCode < 1) return "整型版本号（versionCode）必须 ≥ 1";
        if (req.MinSupportedVersionCode < 0 || req.MinSupportedVersionCode > req.VersionCode)
            return "最低兼容版本号必须在 0 与当前版本号之间";
        var title = req.Title?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(title) || title.Length > 100) return "更新标题必填，且不超过 100 字";
        var notes = req.ReleaseNotes?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(notes) || notes.Length > 4000) return "更新说明必填，且不超过 4000 字";
        if ((isCreate || !isPublishedEdit) && string.IsNullOrWhiteSpace(req.FileName))
            return "请先上传对应平台的安装包文件";
        return null;
    }

    public static string ResolveDownloadUrl(string apiBaseUrl, string? rawDownloadUrl)
    {
        var raw = (rawDownloadUrl ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(raw)) return string.Empty;

        try
        {
            var resolved = Api.WmsHttpTransport.ResolveAssetUrl(
                Api.WmsHttpTransport.NormalizeBaseUrl(apiBaseUrl),
                raw);
            if (Uri.TryCreate(resolved, UriKind.Absolute, out var uri) && Api.WmsHttpTransport.IsHttpOrHttps(uri))
            {
                return uri.AbsoluteUri;
            }
        }
        catch (ArgumentException)
        {
            // 非法协议/路径穿越统一返回空串
        }
        return string.Empty;
    }

    public static string FormatFileSize(long bytes)
    {
        if (bytes <= 0) return "-";
        if (bytes >= 1024L * 1024L)
        {
            return $"{(bytes / (1024d * 1024d)).ToString("0.00", CultureInfo.InvariantCulture)} MB";
        }
        if (bytes >= 1024L)
        {
            return $"{(bytes / 1024d).ToString("0.0", CultureInfo.InvariantCulture)} KB";
        }
        return $"{bytes} B";
    }

    [GeneratedRegex(@"^1[345789]\d{9}$")]
    private static partial Regex BackendMobileRegex();

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex SimpleEmailRegex();

    [GeneratedRegex(@"^\d+\.\d+\.\d+(?:[-.][0-9A-Za-z.]+)?$")]
    private static partial Regex SemVerRegex();
}
