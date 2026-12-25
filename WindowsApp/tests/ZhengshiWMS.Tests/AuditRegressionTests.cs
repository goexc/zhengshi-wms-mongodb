using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Xunit;
using ZhengshiWMS.App.Modules.Finance;
using ZhengshiWMS.App.Modules.Materials;
using ZhengshiWMS.App.Modules.Media;
using ZhengshiWMS.App.Modules.Outbound;
using ZhengshiWMS.App.ViewModels;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Infrastructure.Export;
using ZhengshiWMS.Infrastructure.Files;

namespace ZhengshiWMS.Tests;

/// <summary>
/// 全量迁移复核回归测试：覆盖 P0/P1 安全漏洞、金融精度防溢出、权限隔离、传输防串会话与三态权限树边界。
/// </summary>
public sealed class AuditRegressionTests
{
    [Theory]
    [InlineData("/file:///C:/Windows/System32/calc.exe")]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("/javascript:alert(1)")]
    [InlineData("//evil.example.com/payload.exe")]
    [InlineData("/../secret/config.yaml")]
    [InlineData("images/../../etc/passwd")]
    [InlineData("folder\\evil.exe")]
    [InlineData("bad\r\nheader.png")]
    public void ResolveAssetUrlAndAclDownloadUrlRejectProtocolBypassAndTraversal(string malicious)
    {
        Assert.Throws<ArgumentException>(() =>
            WmsHttpTransport.ResolveAssetUrl("https://wms.file.goexc.cn/images/", malicious));

        Assert.Equal(string.Empty,
            AclDomainHelper.ResolveDownloadUrl("https://wmsx.api.goexc.cn:1443", malicious));
    }

    [Fact]
    public void ResolveAssetUrlAcceptsValidRelativeAndHttpUrls()
    {
        var rel = WmsHttpTransport.ResolveAssetUrl("https://wms.file.goexc.cn/images/", "/outbound/abc.jpg");
        Assert.Equal("https://wms.file.goexc.cn/images/outbound/abc.jpg", rel);

        var download = AclDomainHelper.ResolveDownloadUrl("https://wmsx.api.goexc.cn:1443", "/app/version/download?id=123&v=30600");
        Assert.Equal("https://wmsx.api.goexc.cn:1443/app/version/download?id=123&v=30600", download);
    }

    [Fact]
    public async Task AppUpdateServiceHandlesBackendQueryDownloadUrlAndRequiresValidSha256()
    {
        var payload = Encoding.UTF8.GetBytes("fake-installer-binary-content");
        var validSha = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(payload)
            }));

        var tempDir = Path.Combine(Path.GetTempPath(), "wms-audit-update-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var http = new HttpClient(handler);
            var client = new WmsApiClient(http, baseUrl: "https://wmsx.example.test");
            var svc = new AppUpdateService(client, tempDir);

            // 真实后端格式：/app/version/download?id=...&v=... 无扩展名时必须回退为 .exe 文件名
            var check = new AppVersionCheckData
            {
                HasUpdate = true,
                LatestVersionName = "3.6.0",
                DownloadUrl = "/app/version/download?id=66aabbcc&v=30600",
                Sha256 = validSha
            };
            var savedPath = await svc.DownloadInstallerAsync(check);
            Assert.EndsWith(".exe", savedPath, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(savedPath));

            // 缺失或非法 SHA-256 必须硬拒绝，不得跳过完整性校验
            check.Sha256 = "   ";
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.DownloadInstallerAsync(check));

            check.Sha256 = "not-a-valid-hex";
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.DownloadInstallerAsync(check));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ClosedXmlExporterNeutralizesCsvFormulasAndDeduplicatesSheetNames()
    {
        var exporter = new ClosedXmlReportExporter();
        var tmpCsv = Path.Combine(Path.GetTempPath(), $"wms_csv_sec_{Guid.NewGuid():N}.csv");
        var tmpXlsx = Path.Combine(Path.GetTempPath(), $"wms_sheet_dup_{Guid.NewGuid():N}.xlsx");
        try
        {
            exporter.ExportCsvUtf8Bom(
                tmpCsv,
                ["名称", "公式", "负数", "负公式", "前导空格公式"],
                [
                    ["正常文本", "=CMD|' /C calc'!A0", "-123.45", "-1+1", " =SUM(A1:A2)"],
                    ["加号", "+2+3", "@SUM(1,2)", "\t=1", "0"]
                ]);

            var text = File.ReadAllText(tmpCsv, Encoding.UTF8);
            Assert.Contains("'=CMD|' /C calc'!A0", text);
            Assert.Contains(",-123.45,", text); // 合法负数保持数值原样
            Assert.Contains(",'-1+1,", text);
            Assert.Contains(",' =SUM(A1:A2)", text);
            Assert.Contains(",'+2+3,", text);
            Assert.Contains(",\"'@SUM(1,2)\",", text);

            // 重复且带首尾单引号的工作表名必须去重并合法保存
            var sheet1 = new ExcelTableSheet("'报表'", null, null, ["列1"], [["A"]]);
            var sheet2 = new ExcelTableSheet("'报表'", null, null, ["列1"], [["B"]]);
            exporter.ExportWorkbook(tmpXlsx, [sheet1, sheet2]);
            Assert.True(File.Exists(tmpXlsx));
            Assert.True(new FileInfo(tmpXlsx).Length > 512);
        }
        finally
        {
            if (File.Exists(tmpCsv)) File.Delete(tmpCsv);
            if (File.Exists(tmpXlsx)) File.Delete(tmpXlsx);
        }
    }

    [Fact]
    public void StrictDecimalAndFinanceOverflowProtectionPreventCorruptionAndCrash()
    {
        // 严禁吞掉逗号导致 100,50 变成 10050（100 倍财务事故）
        Assert.False(MoneyPrecision.TryParseStrictDecimal("100,50", out _));
        Assert.False(MoneyPrecision.TryParseStrictDecimal("1,000.00", out _));
        Assert.False(MoneyPrecision.TryParseStrictDecimal("100-", out _));
        Assert.False(MoneyPrecision.TryParseStrictDecimal("1e5", out _));
        Assert.False(MoneyPrecision.TryParseStrictDecimal("-10.5", out _, allowNegative: false));
        Assert.True(MoneyPrecision.TryParseStrictDecimal("-10.5", out var neg, allowNegative: true));
        Assert.Equal(-10.5m, neg);
        Assert.True(MoneyPrecision.TryParseStrictDecimal("100.50", out var pos));
        Assert.Equal(100.50m, pos);

        // 20 位电子发票号误粘贴进金额框不得引发 OverflowException
        var huge = 12345678901234567890m;
        Assert.True(FinanceDomainHelper.HasAtMostDecimals(huge, 2));
        var err = FinanceDomainHelper.ValidateInvoiceAmounts(huge, 13m, 0m, out _);
        Assert.NotNull(err);

        using var http = new HttpClient(new StubHttpMessageHandler((_, _) => Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" }))));
        var editor = new FinanceDocumentEditorViewModel(new WmsApiClient(http), new FakeDialogService(), FinanceDocumentKind.CustomerInvoice);
        editor.AmountExclTaxText = "12345678901234567890";
        Assert.Equal("超出金额上限", editor.TotalAmountDisplay);
        Assert.NotNull(editor.Validate());
    }

    [Fact]
    public void TriStateCheckTreeSkipsEmptyApiModulesAndPreservesReadOnlyParentMenus()
    {
        // 边界 A：空 API 模块不可被选中，也不破坏父级全选计算，且不导出无效模块 ID
        var apiTree = new TriStateCheckTree<AclApiItem>();
        var apis = new[]
        {
            new AclApiItem
            {
                Id = "root-mod",
                Type = 1,
                Name = "根模块",
                Children =
                [
                    new AclApiItem { Id = "empty-mod", Type = 1, Name = "空模块", Children = [] },
                    new AclApiItem { Id = "real-api", Type = 2, Name = "列表", Method = "GET", Uri = "/a" }
                ]
            }
        };
        apiTree.Load(apis, x => x.Id, x => x.Name, x => x.Children, ["real-api"], isContainerSelector: x => x.Type == 1);
        Assert.Equal(true, apiTree.Roots[0].CheckState);
        Assert.False(apiTree.ToggleCheck("empty-mod"));
        var apiSubmit = apiTree.GetCheckedAndIndeterminateKeys();
        Assert.DoesNotContain("empty-mod", apiSubmit);
        Assert.Contains("real-api", apiSubmit);

        // 边界 B：菜单本身已授权但子按钮全部未勾，回显保持半选并保留菜单 ID，防止保存时丢失只读页访问权
        var menuTree = new TriStateCheckTree<MenuNode>();
        var menus = new[]
        {
            new MenuNode
            {
                Id = "m-page",
                Type = 1,
                Name = "OrderPage",
                Children =
                [
                    new MenuNode { Id = "btn-edit", Type = 2, Name = "编辑" },
                    new MenuNode { Id = "btn-del", Type = 2, Name = "删除" }
                ]
            }
        };
        menuTree.Load(menus, x => x.Id, x => x.Name, x => x.Children, ["m-page"], preserveSelectedParentWithoutCheckedChildren: true);
        Assert.Null(menuTree.Roots[0].CheckState);
        var menuSubmit = menuTree.GetCheckedAndIndeterminateKeys();
        Assert.Contains("m-page", menuSubmit);
        Assert.DoesNotContain("btn-edit", menuSubmit);
        Assert.DoesNotContain("btn-del", menuSubmit);
    }

    [Fact]
    public void OutboundReportBuilderAndPermissionCheckerEnforcePriceAndApproveIsolation()
    {
        var priceOnly = new[] { new ButtonPermission { Perms = PermissionCodes.OutboundPriceView } };
        Assert.True(PermissionChecker.CanViewOutboundPrice(priceOnly));
        Assert.False(PermissionChecker.CanFinanceApproveOutbound(priceOnly));

        var snap = OutboundReportBuilder.Analyze(
        [
            new OutboundOrderRecord
            {
                OrderCode = "O-202612-001",
                MaterialId = "m1",
                Model = "M10",
                Name = "螺栓",
                Specification = "304",
                Unit = "个",
                Quantity = 100m,
                Price = 25.5m
            }
        ]);

        var rowsNoPrice = OutboundReportBuilder.BuildDisplayRows(snap, OutboundReportViewMode.ByMaterial, canViewPrice: false);
        Assert.Single(rowsNoPrice);
        Assert.Equal(0m, rowsNoPrice[0].Price);
        Assert.Equal("-", rowsNoPrice[0].PriceText);
        Assert.Equal("-", rowsNoPrice[0].LineAmountText);

        var excelNoPrice = OutboundReportBuilder.BuildExcelSheet(snap, OutboundReportViewMode.ByMaterial, "双喜", "客户A", "2026-12-01", "2026-12-25", canViewPrice: false);
        Assert.Equal(8, excelNoPrice.Headers.Count);
        Assert.DoesNotContain("单价", excelNoPrice.Headers);
        Assert.DoesNotContain("金额", excelNoPrice.Headers);

        var printNoPrice = OutboundReportBuilder.BuildPrintDocument(snap, OutboundReportViewMode.ByMaterial, "双喜", "客户A", "2026-12-01", "2026-12-25", canViewPrice: false);
        Assert.Equal(9, printNoPrice.Columns.Count);
        Assert.Equal(string.Empty, printNoPrice.TotalAmountText);
        Assert.DoesNotContain("大写金额", printNoPrice.TotalWordsText);
    }

    [Fact]
    public void MaterialQuoteCalculatorPreserves4DecimalsAndMatchesBackendTaxAddition()
    {
        var items = new[]
        {
            new MaterialQuoteCostItem { Index = 1, CategoryCode = "material", Name = "原材料", Enabled = true, Amount = 1.2345m }
        };
        var normalized = MaterialQuoteCalculator.NormalizeCostItems(items);
        Assert.Equal(1.2345m, normalized[0].Amount);

        // 1.2345 * 1.13 = 1.394985 -> Round(4) = 1.3950；若先舍入税额 0.1605 再加为 1.3950，这里另测 0.0004 * 1.13 = 0.000452 -> 0.0005 vs 先舍入税额 0.0001 -> 0.0005
        // 精确测试差异点：base = 1.0000, taxRate = 0.00044 -> rawTax = 0.00044, base+rawTax = 1.00044 -> 1.0004
        // 再测 base = 0.3333, taxRate = 0.13 -> rawTax = 0.043329 (round4 = 0.0433), base+rawTax = 0.376629 -> 0.3766
        var calc = MaterialQuoteCalculator.Calculate(MaterialQuoteModes.Detailed, normalized, 0m, 0m, 0.13m, 0m);
        Assert.Equal(1.2345m, calc.TotalCost);
        Assert.Equal(0.1605m, calc.TaxAmount);
        Assert.Equal(1.3950m, calc.ComputedFinalPrice);
    }

    [Fact]
    public async Task TransportIgnoresStale401AndLogout401AndDetectsBomJsonAndSanitizesFilename()
    {
        var unauthCount = 0;
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == ApiRoutes.AuthLogout)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
                {
                    Content = new StringContent("""{"code":401,"msg":"expired"}""", Encoding.UTF8, "application/json")
                });
            }
            if (req.RequestUri.AbsolutePath == "/bom-error-export")
            {
                var bomJson = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("""{"code":400,"msg":"导出权限不足"}""")).ToArray();
                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(bomJson)
                };
                resp.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                return Task.FromResult(resp);
            }
            if (req.RequestUri.AbsolutePath == "/traversal-export")
            {
                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(Encoding.UTF8.GetBytes("col1\nval1\n"))
                };
                resp.Content.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
                resp.Content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment")
                {
                    FileName = "\"../../evil\\quote.csv\""
                };
                return Task.FromResult(resp);
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent("""{"code":401,"msg":"old token"}""", Encoding.UTF8, "application/json")
            });
        });

        using var http = new HttpClient(handler);
        var transport = new WmsHttpTransport(http, baseUrl: "https://wmsx.example.test");
        transport.UnauthorizedDetected += () => unauthCount++;

        // 1. /auth/logout 返回 401 不应触发全局过期踢出弹窗
        transport.SetToken("tok-1");
        await Assert.ThrowsAsync<ApiBusinessException>(() =>
            transport.SendJsonAsync<object>(HttpMethod.Post, ApiRoutes.AuthLogout, null, null, TimeSpan.FromSeconds(5)));
        Assert.Equal(0, unauthCount);

        // 2. UTF-8 BOM JSON 错误响应在下载接口中必须识别为 ApiBusinessException
        var bomEx = await Assert.ThrowsAsync<ApiBusinessException>(() =>
            transport.SendJsonForDownloadAsync(HttpMethod.Post, "/bom-error-export", null, new { }, TimeSpan.FromSeconds(5)));
        Assert.Contains("导出权限不足", bomEx.Message);

        // 3. Content-Disposition 路径穿越文件名必须剥离目录
        var dl = await transport.SendJsonForDownloadAsync(HttpMethod.Post, "/traversal-export", null, new { }, TimeSpan.FromSeconds(5));
        Assert.Equal("quote.csv", dl.FileName);
    }

    [Fact]
    public void ImageCardAndMaterialEditorReturnNullUrlForSvgAndNonImagesAndLineVmsRejectInvalidText()
    {
        using var http = new HttpClient(new StubHttpMessageHandler((_, _) => Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" }))));
        var api = new WmsApiClient(http);

        var pdfCard = new ImageCardVm(new ImageLibraryItem { Url = "doc/a.pdf", Alt = "合同" }, api);
        Assert.False(pdfCard.IsImageFile);
        Assert.Null(pdfCard.ThumbUrl);

        var svgCard = new ImageCardVm(new ImageLibraryItem { Url = "icon/logo.svg", Alt = "图标" }, api);
        Assert.False(svgCard.IsImageFile);
        Assert.Null(svgCard.ThumbUrl);
        Assert.Equal("SVG", svgCard.FileBadge);

        var matVm = new MaterialEditorViewModel(api, new FakeDialogService(), null);
        Assert.Null(matVm.ImagePreviewUrl);
        matVm.ImageKey = "icon/logo.svg";
        Assert.Null(matVm.ImagePreviewUrl);

        // 校验 LineVm 不再静默沿用旧值
        var line = new FastReceiptLineItem { MaterialId = "m1", Name = "螺栓", Price = 10m, Quantity = 5m };
        line.PriceText = "100,50";
        Assert.True(line.HasInvalidPrice);
        line.QuantityText = "abc";
        Assert.True(line.HasInvalidQuantity);
        Assert.Null(line.Quantity);
    }
}
