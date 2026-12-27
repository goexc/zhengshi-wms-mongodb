namespace ZhengshiWMS.Core.Configuration;

public static class ClientConstants
{
    public const string DefaultApiBaseUrl = "https://wmsx.api.goexc.cn:1443";
    public const string ApiBaseUrlEnv = "ZHENGSHI_WMS_API_BASE_URL";
    public const string DefaultImageBaseUrl = "https://wms.file.goexc.cn/images/";
    public const string ImageBaseUrlEnv = "ZHENGSHI_WMS_IMAGE_BASE_URL";
    public const string AppVersion = "3.7.1";
    public const long VersionCode = 30701;
    public const string AppId = "zhengshi-wms-windows";
    public const string SingleInstanceMutexName = @"Local\ZhengshiWMS.WindowsApp";
    public const string SingleInstancePipeName = "ZhengshiWMS.WindowsApp.Activate";
    public const string DeviceType = "windows";
    public const string OutboundReceiptImageScope = "outbound_receipt";
    public const string InboundReceiptImageScope = "inbound_receipt";
    public const string AcceptanceImageScope = "acceptance";
    public const string AcceptanceRedemptionImageScope = "acceptance_redemption";
    public const string InvoiceImageScope = "invoice";
    public const string SupplierInvoiceImageScope = "supplier_invoice";
}

public static class PartnerTypes
{
    public const string Personal = "个人";
    public const string Enterprise = "企业";
    public const string Organization = "组织";

    public static readonly IReadOnlyList<string> All = [Enterprise, Personal, Organization];
}

public static class CustomerStatuses
{
    public const string Potential = "潜在";
    public const string Active = "活动";
    public const string Inactive = "停用";
    public const string Frozen = "冻结";
    public const string Blacklisted = "黑名单";
    public const string ContractExpired = "合同到期";
    public const string Deleted = "删除";

    public static readonly IReadOnlyList<string> Selectable = [Potential, Active, Inactive, Frozen, Blacklisted, ContractExpired];
}

public static class SupplierStatuses
{
    public const string PendingApproval = "审核中";
    public const string ApprovalRejected = "审核不通过";
    public const string Active = "活动";
    public const string Inactive = "停用";
    public const string Blacklisted = "黑名单";
    public const string ContractExpired = "合同到期";
    public const string Deleted = "删除";

    public static readonly IReadOnlyList<string> Selectable = [PendingApproval, ApprovalRejected, Active, Inactive, Blacklisted, ContractExpired];
}

public static class CarrierStatuses
{
    public const string Active = "活跃";
    public const string Inactive = "停用";
    public const string Suspended = "暂停合作";
    public const string Terminated = "终止合作";
    public const string PendingApproval = "待审核";
    public const string ApprovalRejected = "审核不通过";
    public const string UnderReview = "审核中";
    public const string Approved = "审核通过";
    public const string Expired = "资质过期";
    public const string Deleted = "删除";

    public static readonly IReadOnlyList<string> Selectable = [Active, Inactive, Suspended, Terminated, PendingApproval, UnderReview, Approved, ApprovalRejected, Expired];
}

public static class CustomerTransactionTypes
{
    public const string OpeningAr = "opening_ar";
    public const string OutboundAr = "outbound_ar";
    public const string ArAdjustment = "ar_adjustment";
    public const string Payment = "payment";
    public const string ReturnCredit = "return_credit";
    public const string ManualAdjustment = "manual_adjustment";

    public const string DirectionIncrease = "receivable_increase";
    public const string DirectionDecrease = "receivable_decrease";

    public static string Label(string? code, string? legacy = null) => (code?.Trim()) switch
    {
        OpeningAr => "期初应收",
        OutboundAr => "应收账款",
        ArAdjustment => "应收调整",
        Payment => "回款",
        ReturnCredit => "退货冲减",
        ManualAdjustment => "手工调整",
        _ => string.IsNullOrWhiteSpace(legacy) ? (code ?? "-") : legacy.Trim()
    };
}

public static class PartnerTransactionTypes
{
    public const string OpeningAp = "opening_ap";
    public const string PurchaseAp = "purchase_ap";
    public const string ApAdjustment = "ap_adjustment";
    public const string FreightAp = "freight_ap";
    public const string Payment = "payment";
    public const string ReturnDebit = "return_debit";
    public const string ManualAdjustment = "manual_adjustment";

    public const string DirectionIncrease = "payable_increase";
    public const string DirectionDecrease = "payable_decrease";

    public static string Label(string? code, string? legacy = null) => (code?.Trim()) switch
    {
        OpeningAp => "期初应付",
        PurchaseAp => "采购应付",
        ApAdjustment => "应付调差",
        FreightAp => "运费应付",
        Payment => "付款结算",
        ReturnDebit => "退货/扣款冲减",
        ManualAdjustment => "手工调账",
        _ => string.IsNullOrWhiteSpace(legacy) ? (code ?? "-") : legacy.Trim()
    };
}

public static class FinanceDocumentStatuses
{
    public const string Pending = "pending";
    public const string Redeemed = "redeemed";
    public const string Active = "active";
    public const string Voided = "voided";

    public const string DueStateOverdue = "overdue";
    public const string DueStateSoon = "soon";

    public const string SideCustomer = "customer";
    public const string SideSupplier = "supplier";

    public static readonly IReadOnlyList<decimal> CommonTaxRates = [0m, 1m, 3m, 6m, 9m, 13m];
}

public static class InboundTypes
{
    public const string Purchase = "采购入库";
    public const string Outsourcing = "外协入库";
    public const string Return = "退货入库";
    public const string Production = "生产入库";

    public static readonly IReadOnlyList<string> Creatable = [Purchase, Outsourcing, Return];
    public static readonly IReadOnlyList<string> Filterable = [Purchase, Outsourcing, Return, Production];

    public static bool IsReturn(string? value)
        => string.Equals(value?.Trim(), Return, StringComparison.Ordinal);

    public static bool IsLegacyProduction(string? value)
        => string.Equals(value?.Trim(), Production, StringComparison.Ordinal);
}

public static class InboundFinanceStatuses
{
    public const string PendingReview = "pending_review";
    public const string Approved = "approved";
}

public static class OutboundTypes
{
    public const string Sale = "销售出库";
    public const string Sample = "样品出库";
    public const string Gift = "赠品出库";

    public static readonly IReadOnlyList<string> All = [Sale, Sample, Gift];

    public static bool IsValid(string? value)
        => !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim(), StringComparer.Ordinal);
}

public static class OutboundStatuses
{
    public const string Dispatched = "已出库";
    public const string Signed = "已签收";
}

public static class TaxModes
{
    public const string Unset = "tax_unset";
    public const string Included = "tax_included";
    public const string Excluded = "tax_excluded";
    public const string Mixed = "tax_mixed";

    public static string Normalize(string? value)
        => string.Equals(value?.Trim(), Excluded, StringComparison.Ordinal) ? Excluded : Included;

    public static bool IsExplicitDocumentMode(string? value)
    {
        var v = value?.Trim();
        return string.Equals(v, Included, StringComparison.Ordinal)
            || string.Equals(v, Excluded, StringComparison.Ordinal);
    }

    public static string NormalizePartnerDefault(string? value) => (value?.Trim()) switch
    {
        Included => Included,
        Excluded => Excluded,
        Mixed => Mixed,
        _ => Unset
    };

    public static bool PartnerRequiresExplicitConfirm(string? value)
    {
        var norm = NormalizePartnerDefault(value);
        return norm is Unset or Mixed;
    }

    public static string PartnerLabel(string? value) => NormalizePartnerDefault(value) switch
    {
        Included => "默认含税",
        Excluded => "默认未税",
        Mixed => "混合按单",
        _ => "未设置"
    };

    public static string PartnerFullLabel(string? value) => NormalizePartnerDefault(value) switch
    {
        Included => "默认含税（需开票）",
        Excluded => "默认未税（不开票）",
        Mixed => "混合（按单确认）",
        _ => "未设置（录单需确认）"
    };

    public static string Label(string? value)
        => Normalize(value) == Excluded ? "未税" : "含税";

    public static string DocumentLabel(string? value) => (value?.Trim()) switch
    {
        Included => "含税",
        Excluded => "未税",
        _ => "待确认"
    };
}

public static class NewDeliveryQuoteStatuses
{
    public const string Unquoted = "unquoted";
    public const string Quoting = "quoting";
    public const string Quoted = "quoted";
    public const string Priced = "priced";

    public static readonly IReadOnlyList<string> All = [Unquoted, Quoting, Quoted, Priced];

    public static string Label(string? status) => (status?.Trim()) switch
    {
        Unquoted => "未报价",
        Quoting => "报价中",
        Quoted => "已报价",
        Priced => "已定价",
        _ => string.IsNullOrWhiteSpace(status) ? "未报价" : status.Trim()
    };
}

public static class MaterialQuoteModes
{
    public const string Detailed = "detailed";
    public const string Simple = "simple";

    public static readonly IReadOnlyList<string> All = [Detailed, Simple];

    public static string Label(string? mode) => string.Equals(mode?.Trim(), Simple, StringComparison.Ordinal)
        ? "简单报价"
        : "详细报价";
}

public static class MaterialQuoteStatuses
{
    public const string Draft = "draft";
    public const string Submitted = "submitted";
    public const string Quoted = "quoted";
    public const string Priced = "priced";
    public const string Void = "void";

    public static readonly IReadOnlyList<string> Filterable = [Draft, Quoted, Priced, Void];

    public static string Label(string? status) => (status?.Trim()) switch
    {
        Draft => "草稿",
        Submitted => "已提交",
        Quoted => "已报价",
        Priced => "已定价",
        Void => "已作废",
        _ => string.IsNullOrWhiteSpace(status) ? "草稿" : status.Trim()
    };
}

public static class RebuildTaskStatuses
{
    public const string Queued = "queued";
    public const string Running = "running";
    public const string Success = "success";
    public const string Failed = "failed";

    public static bool IsActive(string? status)
        => string.Equals(status?.Trim(), Queued, StringComparison.Ordinal)
           || string.Equals(status?.Trim(), Running, StringComparison.Ordinal);

    public static string Label(string? status) => (status?.Trim()) switch
    {
        Queued => "等待执行",
        Running => "执行中",
        Success => "执行成功",
        Failed => "执行失败",
        _ => "暂无任务"
    };
}

public static class PlanTypes
{
    public const string Purchase = "采购计划";
    public const string Production = "生产计划";

    public static readonly IReadOnlyList<string> All = [Purchase, Production];
}

public static class PlanStatuses
{
    public const string Running = "执行中";
    public const string Completed = "已完成";

    public static readonly IReadOnlyList<string> All = [Running, Completed];
}

public static class AclStatuses
{
    public const string Enabled = "启用";
    public const string Disabled = "禁用";
    public const string Deleted = "删除";

    public static readonly IReadOnlyList<string> Editable = [Enabled, Disabled];
    public static readonly IReadOnlyList<string> Sexes = ["男", "女"];
}

public static class AclHttpMethods
{
    public static readonly IReadOnlyList<string> All = ["GET", "POST", "PUT", "PATCH", "DELETE"];
}

public static class OperatingEntityStatuses
{
    public const string Active = "active";
    public const string Disabled = "disabled";

    public static string Label(string? status) => string.Equals(status?.Trim(), Disabled, StringComparison.Ordinal)
        ? "已停用"
        : "启用";
}

public static class TaxpayerTypes
{
    public const string GeneralTaxpayer = "general_taxpayer";
    public const string SmallScale = "small_scale";
    public const string Individual = "individual";
    public const string Other = "other";

    public static readonly IReadOnlyList<string> All = [GeneralTaxpayer, SmallScale, Individual, Other];

    public static string Label(string? code) => (code?.Trim()) switch
    {
        GeneralTaxpayer => "一般纳税人",
        SmallScale => "小规模纳税人",
        Individual => "个体工商户",
        Other => "其他",
        _ => string.IsNullOrWhiteSpace(code) ? "-" : code.Trim()
    };
}

public static class AppVersionPlatforms
{
    public const string Android = "android";
    public const string Windows = "windows";

    public static readonly IReadOnlyList<string> All = [Android, Windows];

    public static string Label(string? platform) => string.Equals(platform?.Trim(), Windows, StringComparison.OrdinalIgnoreCase)
        ? "Windows 桌面端"
        : "Android 移动端";
}

public static class AppVersionStatuses
{
    public const string Draft = "draft";
    public const string Published = "published";
    public const string Disabled = "disabled";

    public static readonly IReadOnlyList<string> All = [Draft, Published, Disabled];

    public static string Label(string? status) => (status?.Trim()) switch
    {
        Draft => "草稿",
        Published => "已发布",
        Disabled => "已下架",
        _ => string.IsNullOrWhiteSpace(status) ? "-" : status.Trim()
    };
}
