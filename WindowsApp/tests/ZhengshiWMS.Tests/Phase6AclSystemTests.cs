using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Xunit;
using ZhengshiWMS.App.Modules.Acl;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.Tests;

public sealed class Phase6AclSystemTests
{
    [Fact]
    public void TriStateCheckTreeHydratesOnlyLeavesComputesHalfCheckedAncestorsAndExportsBoth()
    {
        var roots = new[]
        {
            new MenuNode
            {
                Id = "dir-acl",
                Type = 1,
                Name = "Acl",
                Meta = new MenuMeta { Title = "权限管理" },
                Children =
                [
                    new MenuNode
                    {
                        Id = "page-user",
                        Type = 1,
                        Name = "User",
                        Meta = new MenuMeta { Title = "用户管理" },
                        Children =
                        [
                            new MenuNode { Id = "btn-user-add", Type = 2, Name = "新增用户", Meta = new MenuMeta { Perms = "acl:user:add" } },
                            new MenuNode { Id = "btn-user-del", Type = 2, Name = "删除用户", Meta = new MenuMeta { Perms = "acl:user:del" } }
                        ]
                    },
                    new MenuNode
                    {
                        Id = "page-role",
                        Type = 1,
                        Name = "Role",
                        Meta = new MenuMeta { Title = "角色管理" }
                    }
                ]
            }
        };

        var tree = new TriStateCheckTree<MenuNode>();
        // 模拟后端返回包含父目录 ID（dir-acl、page-user）与部分叶子 ID（btn-user-add），不可把未授权的 btn-user-del / page-role 误勾
        tree.Load(
            roots,
            x => x.Id,
            x => string.IsNullOrWhiteSpace(x.Meta.Title) ? x.Name : x.Meta.Title,
            x => x.Children,
            initiallySelectedIds: ["dir-acl", "page-user", "btn-user-add"]);

        var visible = tree.GetVisibleNodes();
        var dirNode = visible.Single(x => x.Key == "dir-acl");
        var userPageNode = visible.Single(x => x.Key == "page-user");
        var addBtnNode = visible.Single(x => x.Key == "btn-user-add");
        var delBtnNode = visible.Single(x => x.Key == "btn-user-del");
        var rolePageNode = visible.Single(x => x.Key == "page-role");

        Assert.Null(dirNode.CheckState);       // 半选
        Assert.Null(userPageNode.CheckState);  // 半选
        Assert.True(addBtnNode.CheckState);    // 全选
        Assert.False(delBtnNode.CheckState);   // 严禁被父目录误勾
        Assert.False(rolePageNode.CheckState); // 严禁被父目录误勾

        // 提交给 POST /role/menus 必须同时包含全选叶子与半选祖先
        var submitIds = tree.GetCheckedAndIndeterminateKeys();
        Assert.Equal(["dir-acl", "page-user", "btn-user-add"], submitIds);

        // 勾选第二个按钮后，page-user 变全选，dir-acl 仍半选（因 page-role 未选）
        tree.ToggleCheck("btn-user-del");
        Assert.True(userPageNode.CheckState);
        Assert.Null(dirNode.CheckState);

        // 勾选 page-role 后，顶层 dir-acl 变为全选
        tree.ToggleCheck("page-role");
        Assert.True(dirNode.CheckState);
        Assert.Equal(3, tree.CountCheckedLeaves());

        // 关键词过滤保留命中节点的完整祖先路径
        var filtered = tree.GetVisibleNodes("删除");
        Assert.Equal(["dir-acl", "page-user", "btn-user-del"], filtered.Select(x => x.Key).ToArray());
    }

    [Fact]
    public void AclDomainHelperSortsApiTreeValidatesEntitiesAndResolvesDownloadUrl()
    {
        var unsorted = new[]
        {
            new AclApiItem
            {
                Id = "m2", SortId = 20, Type = 1, Name = "B模块",
                Children =
                [
                    new AclApiItem { Id = "a2", SortId = 5, Type = 2, Name = "晚" },
                    new AclApiItem { Id = "a1", SortId = 1, Type = 2, Name = "早" }
                ]
            },
            new AclApiItem { Id = "m1", SortId = 10, Type = 1, Name = "A模块" }
        };
        var sorted = AclDomainHelper.SortApiTree(unsorted);
        Assert.Equal(["m1", "m2"], sorted.Select(x => x.Id).ToArray());
        Assert.Equal(["a1", "a2"], sorted[1].Children.Select(x => x.Id).ToArray());

        // 用户新增必须 status == "启用"
        Assert.NotNull(AclDomainHelper.ValidateUserAdd(new AclUserAddRequest
        {
            Name = "张三", Password = "password123", Sex = "男", DepartmentId = "d1", RolesId = ["r1"], Mobile = "13800138000", Status = "禁用"
        }));
        Assert.Null(AclDomainHelper.ValidateUserAdd(new AclUserAddRequest
        {
            Name = "张三", Password = "password123", Sex = "男", DepartmentId = "d1", RolesId = ["r1"], Mobile = "13800138000", Status = "启用"
        }));

        // API 方法不接受 HEAD
        Assert.NotNull(AclDomainHelper.ValidateApiSave(new AclApiSaveRequest { Type = 2, Name = "x", Uri = "/x", Method = "HEAD", SortId = 1 }));
        Assert.Null(AclDomainHelper.ValidateApiSave(new AclApiSaveRequest { Type = 2, Name = "x", Uri = "/x", Method = "PATCH", SortId = 0 }));

        // 版本号校验与下载地址解析
        Assert.NotNull(AclDomainHelper.ValidateAppVersionSave(new AppVersionSaveRequest
        {
            Platform = "android", VersionName = "3.6", VersionCode = 30600, Title = "t", ReleaseNotes = "n", FileName = "a.apk"
        }, isCreate: true, isPublishedEdit: false));
        Assert.NotNull(AclDomainHelper.ValidateAppVersionSave(new AppVersionSaveRequest
        {
            Platform = "android", VersionName = "3.6.0", VersionCode = 100, MinSupportedVersionCode = 200, Title = "t", ReleaseNotes = "n", FileName = "a.apk"
        }, isCreate: true, isPublishedEdit: false));
        Assert.Null(AclDomainHelper.ValidateAppVersionSave(new AppVersionSaveRequest
        {
            Platform = "windows", VersionName = "3.6.0", VersionCode = 30600, MinSupportedVersionCode = 30500, Title = "t", ReleaseNotes = "n", FileName = "setup.exe"
        }, isCreate: true, isPublishedEdit: false));

        Assert.Equal("https://wmsx.example.test/app/version/download?id=1&v=30600",
            AclDomainHelper.ResolveDownloadUrl("https://wmsx.example.test/", "/app/version/download?id=1&v=30600"));
        Assert.Equal(string.Empty, AclDomainHelper.ResolveDownloadUrl("https://wmsx.example.test", "javascript:alert(1)"));
    }

    [Fact]
    public async Task WmsApiClientSerializesNonOptionalAclFieldsAndStreamsPackageUploadWithQueryPlatform()
    {
        string? capturedMenuBody = null;
        string? capturedDeptBody = null;
        string? capturedUploadQuery = null;
        string? capturedMultipartText = null;

        var handler = new StubHttpMessageHandler(async (req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Post && path == ApiRoutes.Menu)
            {
                capturedMenuBody = await req.Content!.ReadAsStringAsync();
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" });
            }
            if (req.Method == HttpMethod.Post && path == ApiRoutes.Department)
            {
                capturedDeptBody = await req.Content!.ReadAsStringAsync();
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" });
            }
            if (req.Method == HttpMethod.Post && path == ApiRoutes.AppVersionUpload)
            {
                capturedUploadQuery = req.RequestUri.Query;
                capturedMultipartText = await req.Content!.ReadAsStringAsync();
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "上传成功",
                    data = new
                    {
                        file_name = "win_1735000000_abcd.exe",
                        original_file_name = "ZhengshiWMS-Setup-3.6.0.exe",
                        file_size = 123456L,
                        sha256 = new string('f', 64)
                    }
                });
            }
            return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" });
        });

        using var http = new HttpClient(handler);
        var client = new WmsApiClient(http, baseUrl: "https://wmsx.example.test");

        await client.AddMenuAsync(new MenuNode { Id = string.Empty, Type = 1, SortId = 0, ParentId = string.Empty, Name = "Test", Remark = string.Empty, Meta = new MenuMeta { Title = "测试", Icon = "Setting" } });
        Assert.NotNull(capturedMenuBody);
        using (var doc = JsonDocument.Parse(capturedMenuBody!))
        {
            Assert.True(doc.RootElement.TryGetProperty("remark", out _));
            Assert.True(doc.RootElement.GetProperty("meta").TryGetProperty("transition", out _));
            Assert.True(doc.RootElement.GetProperty("meta").TryGetProperty("is_full", out _));
        }

        await client.AddDepartmentAsync(new AclDepartmentSaveRequest { SortId = 0, ParentId = string.Empty, Name = "仓储部", Code = "WH", Remark = string.Empty });
        Assert.NotNull(capturedDeptBody);
        using (var doc = JsonDocument.Parse(capturedDeptBody!))
        {
            Assert.True(doc.RootElement.TryGetProperty("remark", out _));
        }

        var tempFile = Path.Combine(Path.GetTempPath(), $"wms-pkg-{Guid.NewGuid():N}.exe");
        await File.WriteAllBytesAsync(tempFile, Encoding.UTF8.GetBytes("MZ-fake-installer-content"));
        try
        {
            var reported = new List<double>();
            var uploaded = await client.UploadAppVersionPackageAsync(tempFile, AppVersionPlatforms.Windows, new Progress<double>(p => reported.Add(p)));
            Assert.Contains("platform=windows", capturedUploadQuery);
            Assert.Contains("name=file", capturedMultipartText!.Replace("\"", ""));
            Assert.Equal("win_1735000000_abcd.exe", uploaded.FileName);
            Assert.Equal(123456L, uploaded.FileSize);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task AppVersionEditorAutoFillsAndroidApkAndBlocksVersionCodeMismatchOnEdit()
    {
        var tempApk = Path.Combine(Path.GetTempPath(), $"wms-test-{Guid.NewGuid():N}.apk");
        await File.WriteAllBytesAsync(tempApk, Encoding.UTF8.GetBytes("PK-fake-apk"));
        try
        {
            var handler = new StubHttpMessageHandler((req, _) =>
            {
                if (req.RequestUri!.AbsolutePath == ApiRoutes.AppVersionUpload)
                {
                    return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                    {
                        code = 200,
                        msg = "ok",
                        data = new
                        {
                            file_name = "apk_new.apk",
                            original_file_name = "ShuangxiWMS-2.3.0.apk",
                            file_size = 40960000L,
                            sha256 = new string('a', 64),
                            parsed_package_name = "uni.app.UNIF188260",
                            parsed_version_name = "2.3.0",
                            parsed_version_code = 230L
                        }
                    }));
                }
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" }));
            });

            using var http = new HttpClient(handler);
            var client = new WmsApiClient(http);
            var dialogs = new FakeDialogService { PickedPackageFilePath = tempApk };

            // 新增态：自动回填 version_code / version_name / title，且切换平台清空文件状态
            var createVm = new AppVersionEditorViewModel(client, dialogs, editingVersion: null);
            await createVm.PickAndUploadPackageCommand.ExecuteAsync(null);
            Assert.Equal("230", createVm.VersionCodeText);
            Assert.Equal("2.3.0", createVm.VersionName);
            Assert.Equal("发现新版本 v2.3.0", createVm.Title);
            Assert.Equal("apk_new.apk", createVm.FileName);

            createVm.Platform = AppVersionPlatforms.Windows;
            Assert.Equal(string.Empty, createVm.FileName);

            // 编辑态：上传 versionCode=230 的 APK 覆盖 versionCode=220 记录时必须拦截并保留原包
            var existing = new AppVersionItem
            {
                Id = "v-220",
                Platform = AppVersionPlatforms.Android,
                VersionName = "2.2.0",
                VersionCode = 220,
                FileName = "apk_old_220.apk",
                OriginalFileName = "ShuangxiWMS-2.2.0.apk",
                Status = AppVersionStatuses.Draft
            };
            var editVm = new AppVersionEditorViewModel(client, dialogs, existing);
            await editVm.PickAndUploadPackageCommand.ExecuteAsync(null);
            Assert.Contains("不一致", editVm.ErrorMessage);
            Assert.Equal("apk_old_220.apk", editVm.FileName);
        }
        finally
        {
            if (File.Exists(tempApk)) File.Delete(tempApk);
        }
    }

    [Fact]
    public void OperatingEntityAndAppVersionRowGuardsEnforceBusinessRules()
    {
        var defaultActive = new OperatingEntityRowVm(new OperatingEntityItem { Id = "1", Name = "默认主体", Status = OperatingEntityStatuses.Active, IsDefault = true });
        Assert.False(defaultActive.CanSetAsDefault);
        Assert.False(defaultActive.CanToggleStatus);
        Assert.False(defaultActive.CanDeleteRow);

        var otherActive = new OperatingEntityRowVm(new OperatingEntityItem { Id = "2", Name = "分部主体", Status = OperatingEntityStatuses.Active, IsDefault = false });
        Assert.True(otherActive.CanSetAsDefault);
        Assert.True(otherActive.CanToggleStatus);
        Assert.True(otherActive.CanDeleteRow);

        var disabledOther = new OperatingEntityRowVm(new OperatingEntityItem { Id = "3", Name = "停用主体", Status = OperatingEntityStatuses.Disabled, IsDefault = false });
        Assert.False(disabledOther.CanSetAsDefault);
        Assert.True(disabledOther.CanToggleStatus);

        var publishedWin = new AppVersionRowVm(new AppVersionItem
        {
            Id = "w1", Platform = AppVersionPlatforms.Windows, VersionName = "3.6.0", VersionCode = 30600,
            Status = AppVersionStatuses.Published, DownloadUrl = "/app/version/download?id=w1&v=30600", FilePruned = false
        }, "https://wmsx.example.test", canChangeStatus: true, canDelete: true);
        Assert.True(publishedWin.CanDownload);
        Assert.False(publishedWin.CanShowQr); // 仅 Android 显示扫码下载
        Assert.True(publishedWin.CanUnpublish);
        Assert.False(publishedWin.CanDeleteRow);

        var publishedAndroid = new AppVersionRowVm(new AppVersionItem
        {
            Id = "a1", Platform = AppVersionPlatforms.Android, VersionName = "2.2.0", VersionCode = 220,
            Status = AppVersionStatuses.Published, DownloadUrl = "/app/version/download?id=a1&v=220", FilePruned = false
        }, "https://wmsx.example.test", canChangeStatus: true, canDelete: true);
        Assert.True(publishedAndroid.CanShowQr);
    }
}
