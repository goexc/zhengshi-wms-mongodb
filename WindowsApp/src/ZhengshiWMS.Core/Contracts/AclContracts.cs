using System.Text.Json.Serialization;

namespace ZhengshiWMS.Core.Contracts;

// ─── 用户管理 ───

public sealed class AclUserItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("sex")]
    public string Sex { get; set; } = "男";

    [JsonPropertyName("department_id")]
    public string DepartmentId { get; set; } = string.Empty;

    [JsonPropertyName("department_name")]
    public string DepartmentName { get; set; } = string.Empty;

    [JsonPropertyName("roles_id")]
    public List<string> RolesId { get; set; } = [];

    [JsonPropertyName("roles_name")]
    public List<string> RolesName { get; set; } = [];

    [JsonPropertyName("mobile")]
    public string Mobile { get; set; } = string.Empty;

    [JsonPropertyName("email")]
    public string Email { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = "启用";

    [JsonPropertyName("remark")]
    public string Remark { get; set; } = string.Empty;

    [JsonPropertyName("created_at")]
    public long CreatedAt { get; set; }

    [JsonPropertyName("updated_at")]
    public long UpdatedAt { get; set; }
}

public sealed class AclUserPageQuery
{
    public int Page { get; set; } = 1;
    public int Size { get; set; } = 20;
    public string? Name { get; set; }
    public string? Mobile { get; set; }
}

public sealed class AclUserAddRequest
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("password")]
    public string Password { get; set; } = string.Empty;

    [JsonPropertyName("sex")]
    public string Sex { get; set; } = "男";

    [JsonPropertyName("department_id")]
    public string DepartmentId { get; set; } = string.Empty;

    [JsonPropertyName("roles_id")]
    public List<string> RolesId { get; set; } = [];

    [JsonPropertyName("mobile")]
    public string Mobile { get; set; } = string.Empty;

    [JsonPropertyName("email")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Email { get; set; }

    // 后端 validator: validate:"oneof=启用"，新增必传 "启用"
    [JsonPropertyName("status")]
    public string Status { get; set; } = "启用";

    [JsonPropertyName("remark")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Remark { get; set; }
}

public sealed class AclUserUpdateRequest
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("sex")]
    public string Sex { get; set; } = "男";

    [JsonPropertyName("department_id")]
    public string DepartmentId { get; set; } = string.Empty;

    [JsonPropertyName("roles_id")]
    public List<string> RolesId { get; set; } = [];

    [JsonPropertyName("mobile")]
    public string Mobile { get; set; } = string.Empty;

    [JsonPropertyName("email")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Email { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = "启用";

    [JsonPropertyName("remark")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Remark { get; set; }
}

public sealed class AclUserResetPasswordRequest
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("password")]
    public string Password { get; set; } = string.Empty;
}

public sealed class AclUserStatusRequest
{
    [JsonPropertyName("id")]
    public List<string> Id { get; set; } = [];

    [JsonPropertyName("status")]
    public string Status { get; set; } = "启用";
}

public sealed class AclUserRolesRequest
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("roles_id")]
    public List<string> RolesId { get; set; } = [];
}

// ─── 角色管理 ───

public sealed class AclRoleItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("parent_id")]
    public string ParentId { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = "启用";

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("remark")]
    public string Remark { get; set; } = string.Empty;

    [JsonPropertyName("created_at")]
    public long CreatedAt { get; set; }

    [JsonPropertyName("updated_at")]
    public long UpdatedAt { get; set; }
}

public sealed class AclRolePageQuery
{
    public int Page { get; set; } = 1;
    public int Size { get; set; } = 20;
    public string? Name { get; set; }
}

public sealed class AclRoleSaveRequest
{
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; set; }

    [JsonPropertyName("parent_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ParentId { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = "启用";

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("remark")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Remark { get; set; }
}

public sealed class AclRoleStatusRequest
{
    [JsonPropertyName("id")]
    public List<string> Id { get; set; } = [];

    [JsonPropertyName("status")]
    public string Status { get; set; } = "启用";
}

public sealed class AclRoleMenusRequest
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("menus_id")]
    public List<string> MenusId { get; set; } = [];
}

public sealed class AclRoleApisRequest
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("apis_id")]
    public List<string> ApisId { get; set; } = [];
}

// ─── 接口管理 ───

public sealed class AclApiItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public long Type { get; set; } = 1;

    [JsonPropertyName("sort_id")]
    public long SortId { get; set; }

    [JsonPropertyName("parent_id")]
    public string ParentId { get; set; } = string.Empty;

    [JsonPropertyName("uri")]
    public string Uri { get; set; } = string.Empty;

    [JsonPropertyName("method")]
    public string Method { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("remark")]
    public string Remark { get; set; } = string.Empty;

    [JsonPropertyName("created_at")]
    public long CreatedAt { get; set; }

    [JsonPropertyName("updated_at")]
    public long UpdatedAt { get; set; }

    [JsonPropertyName("children")]
    public List<AclApiItem> Children { get; set; } = [];
}

public sealed class AclApiSaveRequest
{
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; set; }

    // 注意：以下非 optional 字段必须序列化，严禁省略
    [JsonPropertyName("parent_id")]
    public string ParentId { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public long Type { get; set; } = 1;

    [JsonPropertyName("sort_id")]
    public long SortId { get; set; } = 1;

    [JsonPropertyName("uri")]
    public string Uri { get; set; } = string.Empty;

    [JsonPropertyName("method")]
    public string Method { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("remark")]
    public string Remark { get; set; } = string.Empty;
}

// ─── 部门管理 ───

public sealed class AclDepartmentItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("sort_id")]
    public long SortId { get; set; }

    [JsonPropertyName("parent_id")]
    public string ParentId { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("remark")]
    public string Remark { get; set; } = string.Empty;

    [JsonPropertyName("created_at")]
    public long CreatedAt { get; set; }

    [JsonPropertyName("updated_at")]
    public long UpdatedAt { get; set; }

    [JsonPropertyName("children")]
    public List<AclDepartmentItem> Children { get; set; } = [];
}

public sealed class AclDepartmentSaveRequest
{
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; set; }

    // 注意：sort_id / name / code / remark 在后端无 optional，必须序列化
    [JsonPropertyName("sort_id")]
    public long SortId { get; set; }

    [JsonPropertyName("parent_id")]
    public string ParentId { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("remark")]
    public string Remark { get; set; } = string.Empty;
}

// ─── 经营主体管理 ───

public sealed class OperatingEntityItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("short_name")]
    public string ShortName { get; set; } = string.Empty;

    [JsonPropertyName("taxpayer_type")]
    public string TaxpayerType { get; set; } = "general_taxpayer";

    [JsonPropertyName("taxpayer_type_label")]
    public string TaxpayerTypeLabel { get; set; } = string.Empty;

    [JsonPropertyName("unified_social_credit_identifier")]
    public string UnifiedSocialCreditIdentifier { get; set; } = string.Empty;

    [JsonPropertyName("legal_representative")]
    public string LegalRepresentative { get; set; } = string.Empty;

    [JsonPropertyName("address")]
    public string Address { get; set; } = string.Empty;

    [JsonPropertyName("contact")]
    public string Contact { get; set; } = string.Empty;

    [JsonPropertyName("bank_name")]
    public string BankName { get; set; } = string.Empty;

    [JsonPropertyName("bank_account")]
    public string BankAccount { get; set; } = string.Empty;

    [JsonPropertyName("is_default")]
    public bool IsDefault { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = "active";

    [JsonPropertyName("status_label")]
    public string StatusLabel { get; set; } = string.Empty;

    [JsonPropertyName("sort_id")]
    public long SortId { get; set; }

    [JsonPropertyName("remark")]
    public string Remark { get; set; } = string.Empty;

    [JsonPropertyName("creator_name")]
    public string CreatorName { get; set; } = string.Empty;

    [JsonPropertyName("created_at")]
    public long CreatedAt { get; set; }

    [JsonPropertyName("updated_at")]
    public long UpdatedAt { get; set; }
}

public sealed class OperatingEntityPageQuery
{
    public int Page { get; set; } = 1;
    public int Size { get; set; } = 20;
    public string? Keyword { get; set; }
    public string? Status { get; set; }
    public string? TaxpayerType { get; set; }
}

public sealed class OperatingEntitySaveRequest
{
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; set; }

    [JsonPropertyName("code")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Code { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("short_name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ShortName { get; set; }

    [JsonPropertyName("taxpayer_type")]
    public string TaxpayerType { get; set; } = "general_taxpayer";

    [JsonPropertyName("unified_social_credit_identifier")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? UnifiedSocialCreditIdentifier { get; set; }

    [JsonPropertyName("legal_representative")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegalRepresentative { get; set; }

    [JsonPropertyName("address")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Address { get; set; }

    [JsonPropertyName("contact")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Contact { get; set; }

    [JsonPropertyName("bank_name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BankName { get; set; }

    [JsonPropertyName("bank_account")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BankAccount { get; set; }

    [JsonPropertyName("is_default")]
    public bool IsDefault { get; set; }

    [JsonPropertyName("sort_id")]
    public long SortId { get; set; }

    [JsonPropertyName("remark")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Remark { get; set; }
}

public sealed class OperatingEntityStatusRequest
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = "active";
}

public sealed class OperatingEntityDefaultRequest
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;
}

// ─── 客户端版本管理 ───

public sealed class AppVersionItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("app_id")]
    public string AppId { get; set; } = string.Empty;

    [JsonPropertyName("platform")]
    public string Platform { get; set; } = "android";

    [JsonPropertyName("version_name")]
    public string VersionName { get; set; } = string.Empty;

    [JsonPropertyName("version_code")]
    public long VersionCode { get; set; }

    [JsonPropertyName("min_supported_version_code")]
    public long MinSupportedVersionCode { get; set; }

    [JsonPropertyName("force_update")]
    public bool ForceUpdate { get; set; }

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("release_notes")]
    public string ReleaseNotes { get; set; } = string.Empty;

    [JsonPropertyName("file_name")]
    public string FileName { get; set; } = string.Empty;

    [JsonPropertyName("original_file_name")]
    public string OriginalFileName { get; set; } = string.Empty;

    [JsonPropertyName("download_url")]
    public string DownloadUrl { get; set; } = string.Empty;

    [JsonPropertyName("file_size")]
    public long FileSize { get; set; }

    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = string.Empty;

    [JsonPropertyName("file_pruned")]
    public bool FilePruned { get; set; }

    [JsonPropertyName("file_pruned_at")]
    public long FilePrunedAt { get; set; }

    [JsonPropertyName("download_count")]
    public long DownloadCount { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = "draft";

    [JsonPropertyName("status_label")]
    public string StatusLabel { get; set; } = string.Empty;

    [JsonPropertyName("published_at")]
    public long PublishedAt { get; set; }

    [JsonPropertyName("creator_name")]
    public string CreatorName { get; set; } = string.Empty;

    [JsonPropertyName("updater_name")]
    public string UpdaterName { get; set; } = string.Empty;

    [JsonPropertyName("created_at")]
    public long CreatedAt { get; set; }

    [JsonPropertyName("updated_at")]
    public long UpdatedAt { get; set; }
}

public sealed class AppVersionPageData
{
    [JsonPropertyName("total")]
    public long Total { get; set; }

    [JsonPropertyName("keep_latest_files")]
    public int KeepLatestFiles { get; set; }

    [JsonPropertyName("list")]
    public List<AppVersionItem> List { get; set; } = [];
}

public sealed class AppVersionPageQuery
{
    public int Page { get; set; } = 1;
    public int Size { get; set; } = 20;
    public string? Platform { get; set; }
    public string? Status { get; set; }
    public string? Keyword { get; set; }
}

public sealed class AppVersionSaveRequest
{
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; set; }

    [JsonPropertyName("platform")]
    public string Platform { get; set; } = "android";

    [JsonPropertyName("version_name")]
    public string VersionName { get; set; } = string.Empty;

    [JsonPropertyName("version_code")]
    public long VersionCode { get; set; }

    [JsonPropertyName("min_supported_version_code")]
    public long MinSupportedVersionCode { get; set; }

    [JsonPropertyName("force_update")]
    public bool ForceUpdate { get; set; }

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("release_notes")]
    public string ReleaseNotes { get; set; } = string.Empty;

    [JsonPropertyName("file_name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FileName { get; set; }

    [JsonPropertyName("original_file_name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OriginalFileName { get; set; }
}

public sealed class AppVersionStatusRequest
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = "draft";
}

public sealed class AppVersionUploadData
{
    [JsonPropertyName("file_name")]
    public string FileName { get; set; } = string.Empty;

    [JsonPropertyName("original_file_name")]
    public string OriginalFileName { get; set; } = string.Empty;

    [JsonPropertyName("file_size")]
    public long FileSize { get; set; }

    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = string.Empty;

    [JsonPropertyName("parsed_package_name")]
    public string ParsedPackageName { get; set; } = string.Empty;

    [JsonPropertyName("parsed_version_name")]
    public string ParsedVersionName { get; set; } = string.Empty;

    [JsonPropertyName("parsed_version_code")]
    public long ParsedVersionCode { get; set; }
}
