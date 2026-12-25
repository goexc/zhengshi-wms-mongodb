using System.Net.Http;
using System.Web;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Xunit;
using ZhengshiWMS.App.Modules.Inbound;
using ZhengshiWMS.App.Modules.Outbound;
using ZhengshiWMS.App.ViewModels;
using ZhengshiWMS.App.Views;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.Tests;

public sealed class OutboundMaterialSearchTests
{
    [Fact]
    public async Task ThreeFieldSearchQueriesFullCatalogPinsFrequentAndSupportsPaginationAndReset()
    {
        var capturedQueries = new List<(string? Model, string? Name, string? Spec, string? Page, string? Size)>();

        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == ApiRoutes.MaterialPage)
            {
                var q = HttpUtility.ParseQueryString(req.RequestUri.Query);
                var page = int.TryParse(q["page"], out var p) ? p : 1;
                capturedQueries.Add((q["model"], q["name"], q["specification"], q["page"], q["size"]));

                if (page == 1)
                {
                    return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                    {
                        code = 200,
                        msg = "ok",
                        data = new
                        {
                            total = 25,
                            list = new object[]
                            {
                                new { id = "m3", name = "内六角圆柱头螺栓", model = "M12×60", specification = "304不锈钢", material = "SUS304", unit = "个" },
                                new { id = "m1", name = "内六角圆柱头螺栓", model = "M12×40", specification = "304不锈钢", material = "SUS304", surface_treatment = "本色", strength_grade = "A2-70", unit = "个" }
                            }
                        }
                    }));
                }

                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        total = 25,
                        list = new[]
                        {
                            new { id = "m4", name = "内六角圆柱头螺栓", model = "M12×80", specification = "304不锈钢", material = "SUS304", unit = "个" }
                        }
                    }
                }));
            }

            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() }));
        });

        using var http = new HttpClient(handler);
        var client = new WmsApiClient(http);
        var picked = new HashSet<string>(StringComparer.Ordinal);
        using var searchVm = new OutboundMaterialSearchViewModel(
            client,
            picked.Contains,
            opt =>
            {
                if (!picked.Add(opt.MaterialId)) picked.Remove(opt.MaterialId);
            },
            debounceMs: 0);

        searchVm.CompleteCustomerFrequentLoad(
        [
            new OutboundCustomerMaterialItem { MaterialId = "m1", Model = "M12×40", Name = "内六角圆柱头螺栓", Specification = "304不锈钢", Unit = "个", DeliveryCount = 18 },
            new OutboundCustomerMaterialItem { MaterialId = "m2", Model = "M8×20", Name = "外六角螺栓", Specification = "碳钢", Unit = "个", DeliveryCount = 6 }
        ]);

        Assert.True(searchVm.IsFrequentMode);
        Assert.False(searchVm.IsFullCatalogMode);
        Assert.Equal(2, searchVm.Items.Count);
        Assert.Equal("客户常拿 (2)", searchVm.FrequentTabText);

        // 输入型号、名称、规格三项条件并查询全库
        searchVm.FilterModel = "M12";
        searchVm.FilterName = "螺栓";
        searchVm.FilterSpecification = "304";
        await searchVm.SearchCommand.ExecuteAsync(null);

        Assert.True(searchVm.IsFullCatalogMode);
        Assert.Equal(25, searchVm.TotalCount);
        Assert.Equal(2, searchVm.TotalPages);
        Assert.True(searchVm.ShowPaginationBar);
        Assert.False(searchVm.CanGoPrevious);
        Assert.True(searchVm.CanGoNext);
        Assert.Equal("共 25 条 · 第 1 / 2 页", searchVm.PageSummary);

        var lastQuery = capturedQueries[^1];
        Assert.Equal("M12", lastQuery.Model);
        Assert.Equal("螺栓", lastQuery.Name);
        Assert.Equal("304", lastQuery.Spec);
        Assert.Equal("1", lastQuery.Page);
        Assert.Equal("20", lastQuery.Size);

        // 命中的客户常拿物料 m1 自动置顶，且保留全库接口返回的完整材质/强度快照
        Assert.Equal(2, searchVm.Items.Count);
        Assert.Equal("m1", searchVm.Items[0].MaterialId);
        Assert.True(searchVm.Items[0].IsCustomerFrequent);
        Assert.Equal(18, searchVm.Items[0].DeliveryCount);
        Assert.Equal("A2-70", searchVm.Items[0].MaterialSnapshot.StrengthGrade);
        Assert.Equal("m3", searchVm.Items[1].MaterialId);
        Assert.False(searchVm.Items[1].IsCustomerFrequent);

        // 翻到第 2 页
        await searchVm.NextPageCommand.ExecuteAsync(null);
        Assert.Equal(2, searchVm.CurrentPage);
        Assert.True(searchVm.CanGoPrevious);
        Assert.False(searchVm.CanGoNext);
        Assert.Single(searchVm.Items);
        Assert.Equal("m4", searchVm.Items[0].MaterialId);

        // 点击清空回到客户常拿
        await searchVm.ResetFiltersCommand.ExecuteAsync(null);
        Assert.Equal(string.Empty, searchVm.FilterModel);
        Assert.Equal(string.Empty, searchVm.FilterName);
        Assert.Equal(string.Empty, searchVm.FilterSpecification);
        Assert.True(searchVm.IsFrequentMode);
        Assert.False(searchVm.IsFullCatalogMode);
        Assert.Equal(2, searchVm.Items.Count);
    }

    [Fact]
    public async Task AutoDebouncedTypingTriggersFullCatalogSearchAndClearingReturnsToFrequent()
    {
        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);

        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == ApiRoutes.MaterialPage)
            {
                var q = HttpUtility.ParseQueryString(req.RequestUri.Query);
                tcs.TrySetResult(q["model"]);
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        total = 1,
                        list = new[]
                        {
                            new { id = "m9", name = "法兰螺母", model = "M10", specification = "304", unit = "个" }
                        }
                    }
                }));
            }
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() }));
        });

        using var http = new HttpClient(handler);
        var client = new WmsApiClient(http);
        using var searchVm = new OutboundMaterialSearchViewModel(client, _ => false, _ => { }, debounceMs: 25);

        searchVm.CompleteCustomerFrequentLoad(
        [
            new OutboundCustomerMaterialItem { MaterialId = "m1", Model = "M12", Name = "螺栓", Unit = "个", DeliveryCount = 3 }
        ]);
        Assert.True(searchVm.IsFrequentMode);

        // 输入型号自动防抖触发全库搜索
        searchVm.FilterModel = "M10";
        var queriedModel = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal("M10", queriedModel);

        // 等待异步结果落地
        for (var i = 0; i < 40 && searchVm.IsLoading; i++)
        {
            await Task.Delay(15);
        }
        Assert.True(searchVm.IsFullCatalogMode);
        Assert.Single(searchVm.Items);
        Assert.Equal("m9", searchVm.Items[0].MaterialId);

        // 删空筛选词自动恢复客户常拿
        searchVm.FilterModel = string.Empty;
        Assert.True(searchVm.IsFrequentMode);
        Assert.Single(searchVm.Items);
        Assert.Equal("m1", searchVm.Items[0].MaterialId);
    }

    [Fact]
    public async Task SwitchToFullCatalogAndResetStaysInFullCatalogUntilSwitchBackToFrequent()
    {
        var materialPageCalls = 0;
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == ApiRoutes.MaterialPage)
            {
                materialPageCalls++;
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        total = 2,
                        list = new[]
                        {
                            new { id = "m10", name = "平垫圈", model = "D10", specification = "304", unit = "片" },
                            new { id = "m11", name = "弹垫", model = "D12", specification = "304", unit = "片" }
                        }
                    }
                }));
            }
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() }));
        });

        using var http = new HttpClient(handler);
        var client = new WmsApiClient(http);
        using var searchVm = new OutboundMaterialSearchViewModel(client, _ => false, _ => { }, debounceMs: 500);
        searchVm.CompleteCustomerFrequentLoad(
        [
            new OutboundCustomerMaterialItem { MaterialId = "m1", Model = "M12", Name = "螺栓", Unit = "个", DeliveryCount = 5 }
        ]);

        await searchVm.SwitchToFullCatalogCommand.ExecuteAsync(null);
        Assert.True(searchVm.IsFullCatalogMode);
        Assert.Equal(2, searchVm.Items.Count);
        Assert.Equal(1, materialPageCalls);

        searchVm.FilterName = "平垫";
        await searchVm.SearchCommand.ExecuteAsync(null);
        Assert.Equal(2, materialPageCalls);

        // 手动切到全库后点清空：清空条件并停留在全库第 1 页
        await searchVm.ResetFiltersCommand.ExecuteAsync(null);
        Assert.True(searchVm.IsFullCatalogMode);
        Assert.Equal(string.Empty, searchVm.FilterName);
        Assert.Equal(3, materialPageCalls);

        // 点「客户常拿」切回常拿列表
        searchVm.SwitchToFrequentCommand.Execute(null);
        Assert.True(searchVm.IsFrequentMode);
        Assert.Single(searchVm.Items);
        Assert.Equal("m1", searchVm.Items[0].MaterialId);
    }

    [Fact]
    public async Task NewCustomerWithNoFrequentMaterialsAutoLoadsFullCatalogUponEnteringStep1()
    {
        var materialPageLoaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var materialPageCalls = 0;

        var handler = new StubHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == ApiRoutes.CustomerList)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new { total = 1, list = new[] { new { id = "c_new", name = "新客户有限公司", code = "C99" } } }
                }));
            }
            if (path == ApiRoutes.OutboundCustomerMaterials)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() }));
            }
            if (path == ApiRoutes.MaterialPage)
            {
                materialPageCalls++;
                materialPageLoaded.TrySetResult(true);
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        total = 1,
                        list = new[]
                        {
                            new { id = "m_full_1", name = "化学锚栓", model = "M16×190", specification = "镀锌", unit = "套" }
                        }
                    }
                }));
            }
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { total = 0, list = Array.Empty<object>() } }));
        });

        using var http = new HttpClient(handler);
        var client = new WmsApiClient(http);
        var session = new UserSession
        {
            ApiBaseUrl = ClientConstants.DefaultApiBaseUrl,
            Login = new LoginData { Name = "仓管" },
            Profile = new UserProfile { Name = "仓管" },
            Permissions = new AccountPermissions()
        };
        using var dispatchVm = new FastDispatchViewModel(client, session, new FakeDialogService(), _ => { }, () => { }, (_, _) => { });

        await dispatchVm.EnsureCustomersLoadedAsync();
        dispatchVm.SelectedCustomer = dispatchVm.FilteredCustomers[0];

        // 等待后台加载客户常拿返回空列表
        for (var i = 0; i < 40 && dispatchVm.IsLoadingFrequent; i++)
        {
            await Task.Delay(15);
        }

        // 停留在第 1 步（选客户）时不会提前请求全库物料
        Assert.Equal(0, dispatchVm.CurrentStep);
        Assert.Equal(0, materialPageCalls);

        // 进入第 2 步（选货物）后自动拉取全库第 1 页，避免新客户面对空列表
        dispatchVm.NextFromStep0Command.Execute(null);
        Assert.Equal(1, dispatchVm.CurrentStep);
        await materialPageLoaded.Task.WaitAsync(TimeSpan.FromSeconds(3));
        for (var i = 0; i < 40 && dispatchVm.MaterialSearch.IsLoading; i++)
        {
            await Task.Delay(15);
        }

        Assert.True(dispatchVm.MaterialSearch.IsFullCatalogMode);
        Assert.Single(dispatchVm.MaterialSearch.Items);
        Assert.Equal("m_full_1", dispatchVm.MaterialSearch.Items[0].MaterialId);
    }

    [Fact]
    public async Task FastReceiptSearchPickFromFullCatalogSyncsPickedStateAndSnapshot()
    {
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == ApiRoutes.CustomerList)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new { total = 1, list = new[] { new { id = "c1", name = "华泰钢构", code = "C01", default_tax_mode = "tax_included" } } }
                }));
            }
            if (path == ApiRoutes.OutboundCustomerMaterials)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() }));
            }
            if (path == ApiRoutes.MaterialPage)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        total = 1,
                        list = new[]
                        {
                            new
                            {
                                id = "m_cat_1",
                                name = "高强螺栓",
                                model = "M20×70",
                                specification = "10.9级",
                                material = "40Cr",
                                surface_treatment = "发黑",
                                strength_grade = "10.9",
                                unit = "套"
                            }
                        }
                    }
                }));
            }
            if (path == ApiRoutes.MaterialLatestPrices)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new[]
                    {
                        new { material_id = "m_cat_1", price = 4.80m, has_price = true, source_type = "material_quote" }
                    }
                }));
            }
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() }));
        });

        using var http = new HttpClient(handler);
        var client = new WmsApiClient(http);
        using var receiptVm = new FastReceiptViewModel(
            client,
            new OutboundWorkflowService(client),
            new FakeDialogService(),
            _ => { },
            (_, _) => { });

        await receiptVm.EnsureCustomersLoadedAsync();
        receiptVm.SelectedCustomer = receiptVm.FilteredCustomers[0];
        receiptVm.OrderCode = "O-202612-101";

        receiptVm.MaterialSearch.FilterModel = "M20";
        receiptVm.MaterialSearch.FilterName = "高强";
        receiptVm.MaterialSearch.FilterSpecification = "10.9";
        await receiptVm.MaterialSearch.SearchCommand.ExecuteAsync(null);

        Assert.Single(receiptVm.MaterialSearch.Items);
        var row = receiptVm.MaterialSearch.Items[0];
        Assert.False(row.IsPicked);

        // 点击整行/选上加入右侧已选签收货物
        receiptVm.MaterialSearch.ToggleItemCommand.Execute(row);
        Assert.True(row.IsPicked);
        Assert.Equal("✓ 已选", row.ActionText);
        Assert.Single(receiptVm.Lines);
        Assert.Equal("m_cat_1", receiptVm.Lines[0].MaterialId);
        Assert.Equal("40Cr", receiptVm.Lines[0].MaterialSnapshot.Material);
        Assert.Equal("10.9", receiptVm.Lines[0].MaterialSnapshot.StrengthGrade);

        // 从右侧移除后，左侧自动同步回「+ 选上」
        receiptVm.RemoveLineCommand.Execute(receiptVm.Lines[0]);
        Assert.Empty(receiptVm.Lines);
        Assert.False(row.IsPicked);
        Assert.Equal("+ 选上", row.ActionText);

        // 确认旧弹窗入口已彻底移除
        Assert.Null(typeof(FastDispatchViewModel).GetProperty("PickMaterialsCommand"));
        Assert.Null(typeof(FastReceiptViewModel).GetProperty("PickMaterialsCommand"));
        Assert.Null(typeof(InboundQuickViewModel).GetProperty("PickMaterialsCommand"));
        Assert.Null(typeof(InboundFastViewModel).GetProperty("PickMaterialsCommand"));
    }
}

[Collection(WpfStaCollection.Name)]
public sealed class OutboundMaterialSearchUiTests(WpfStaFixture wpf)
{
    [Fact]
    public void FastDispatchAndFastReceiptStep2RenderThreeSearchFieldsAndClickingRowTogglesSelection()
    {
        wpf.Run(() =>
        {
            var handler = new StubHttpMessageHandler((req, _) =>
            {
                if (req.RequestUri!.AbsolutePath == ApiRoutes.MaterialPage
                    || req.RequestUri!.AbsolutePath == ApiRoutes.CustomerList
                    || req.RequestUri!.AbsolutePath == ApiRoutes.OutboundPage)
                {
                    return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { total = 0, list = Array.Empty<object>() } }));
                }
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() }));
            });
            using var http = new HttpClient(handler);
            var client = new WmsApiClient(http);
            var session = new UserSession
            {
                ApiBaseUrl = ClientConstants.DefaultApiBaseUrl,
                Login = new LoginData { Name = "测试仓管" },
                Profile = new UserProfile { Name = "测试仓管" },
                Permissions = new AccountPermissions()
            };
            var customer = new CustomerItem { Id = "c1", Name = "双喜机械", Code = "C01", DefaultTaxMode = TaxModes.Included };

            // 1) 验证极速开单第 2 步
            using var dispatchVm = new FastDispatchViewModel(client, session, new FakeDialogService(), _ => { }, () => { }, (_, _) => { });
            dispatchVm.FilteredCustomers.Add(customer);
            dispatchVm.SelectedCustomer = customer;
            dispatchVm.MaterialSearch.CompleteCustomerFrequentLoad(
            [
                new OutboundCustomerMaterialItem { MaterialId = "m1", Model = "M12×40", Name = "内六角螺栓", Specification = "304不锈钢", Unit = "个", DeliveryCount = 12 }
            ]);
            dispatchVm.GoToStepCommand.Execute("1");

            var dispatchView = new FastDispatchView { DataContext = dispatchVm };
            LayoutElement(dispatchView, 1120, 760);

            VerifyStep2PanelAndRowClick(
                dispatchView,
                expectedLineCountAfterPick: () => dispatchVm.Lines.Count,
                expectedFirstMaterialId: () => dispatchVm.Lines[0].MaterialId,
                expectedOption: dispatchVm.MaterialSearch.Items[0]);

            // 2) 验证极速签收第 2 步（含最小宽度布局检查）
            using var receiptVm = new FastReceiptViewModel(client, new OutboundWorkflowService(client), new FakeDialogService(), _ => { }, (_, _) => { });
            receiptVm.FilteredCustomers.Add(customer);
            receiptVm.SelectedCustomer = customer;
            receiptVm.OrderCode = "O-202612-001";
            receiptVm.MaterialSearch.CompleteCustomerFrequentLoad(
            [
                new OutboundCustomerMaterialItem { MaterialId = "m2", Model = "M16×50", Name = "外六角螺栓", Specification = "8.8级", Unit = "套", DeliveryCount = 7 }
            ]);
            receiptVm.GoToStepCommand.Execute("1");

            var receiptView = new FastReceiptView { DataContext = receiptVm };
            LayoutElement(receiptView, 820, 660);

            VerifyStep2PanelAndRowClick(
                receiptView,
                expectedLineCountAfterPick: () => receiptVm.Lines.Count,
                expectedFirstMaterialId: () => receiptVm.Lines[0].MaterialId,
                expectedOption: receiptVm.MaterialSearch.Items[0]);

            // 3) 验证入库 · 仓库一步入库第 2 步
            var supplier = new SupplierItem { Id = "s1", Name = "华东钢材", Code = "S01" };
            using var quickInboundVm = new InboundQuickViewModel(client, new FakeDialogService());
            quickInboundVm.Suppliers.Add(supplier);
            quickInboundVm.SelectedSupplier = supplier;
            quickInboundVm.MaterialSearch.CompletePartnerFrequentLoad(
            [
                new InboundPartnerMaterialItem { MaterialId = "m3", Model = "Φ20", Name = "热轧圆钢", Specification = "Q235B", Unit = "吨", InboundCount = 9 }
            ]);
            quickInboundVm.GoStepCommand.Execute("1");
            Assert.Equal("常供货物 (1)", quickInboundVm.MaterialSearch.FrequentTabText);

            var quickInboundWin = new InboundQuickWindow(quickInboundVm);
            var quickRoot = Assert.IsAssignableFrom<FrameworkElement>(quickInboundWin.Content);
            quickInboundWin.Content = null;
            quickRoot.DataContext = quickInboundVm;
            LayoutElement(quickRoot, 1120, 760);

            VerifyStep2PanelAndRowClick(
                quickRoot,
                expectedLineCountAfterPick: () => quickInboundVm.Lines.Count,
                expectedFirstMaterialId: () => quickInboundVm.Lines[0].MaterialId,
                expectedOption: quickInboundVm.MaterialSearch.Items[0]);

            // 4) 验证入库 · 财务一步录单第 2 步（切换退货类型后常拿标签自动切换为「常退货物」）
            using var fastInboundVm = new InboundFastViewModel(client, new FakeDialogService());
            fastInboundVm.SelectedType = InboundTypes.Return;
            fastInboundVm.Customers.Add(customer);
            fastInboundVm.SelectedCustomer = customer;
            fastInboundVm.MaterialSearch.CompletePartnerFrequentLoad(
            [
                new InboundPartnerMaterialItem { MaterialId = "m4", Model = "DN50", Name = "无缝管", Specification = "304", Unit = "根", InboundCount = 4 }
            ]);
            fastInboundVm.GoStepCommand.Execute("1");
            Assert.Equal("常退货物 (1)", fastInboundVm.MaterialSearch.FrequentTabText);

            var fastInboundWin = new InboundFastWindow(fastInboundVm);
            var fastRoot = Assert.IsAssignableFrom<FrameworkElement>(fastInboundWin.Content);
            fastInboundWin.Content = null;
            fastRoot.DataContext = fastInboundVm;
            LayoutElement(fastRoot, 1120, 760);

            VerifyStep2PanelAndRowClick(
                fastRoot,
                expectedLineCountAfterPick: () => fastInboundVm.Lines.Count,
                expectedFirstMaterialId: () => fastInboundVm.Lines[0].MaterialId,
                expectedOption: fastInboundVm.MaterialSearch.Items[0]);
        });
    }

    private static void VerifyStep2PanelAndRowClick(
        FrameworkElement view,
        Func<int> expectedLineCountAfterPick,
        Func<string> expectedFirstMaterialId,
        FrequentMaterialOptionVm expectedOption)
    {
        var panel = FindVisualDescendants<OutboundMaterialSearchPanel>(view).Single();
        Assert.NotNull(panel.FindName("ModelSearchBox") as TextBox);
        Assert.NotNull(panel.FindName("NameSearchBox") as TextBox);
        Assert.NotNull(panel.FindName("SpecSearchBox") as TextBox);

        // 确认旧的「去全库找更多货物」按钮与文案已彻底移除
        var buttons = FindVisualDescendants<Button>(view);
        Assert.DoesNotContain(buttons, b => b.Content?.ToString()?.Contains("去全库找更多货物", StringComparison.Ordinal) == true);
        var texts = FindVisualDescendants<TextBlock>(view);
        Assert.DoesNotContain(texts, t => t.Text.Contains("去全库找更多货物", StringComparison.Ordinal));

        // 定位左侧结果明细行的整行按钮并验证整行撑满与点击切换
        var listBox = Assert.IsType<ListBox>(panel.FindName("ResultsListBox"));
        var container = Assert.IsType<ListBoxItem>(listBox.ItemContainerGenerator.ContainerFromIndex(0));
        var rowButton = FindVisualDescendants<Button>(container).Single();
        Assert.NotNull(rowButton.Command);
        Assert.True(rowButton.ActualWidth >= listBox.ActualWidth - 24, $"Expected row button width ({rowButton.ActualWidth}) to span list width ({listBox.ActualWidth}).");

        Assert.False(expectedOption.IsPicked);
        Assert.Equal(0, expectedLineCountAfterPick());

        InvokeButton(rowButton);
        Assert.True(expectedOption.IsPicked);
        Assert.Equal(1, expectedLineCountAfterPick());
        Assert.Equal(expectedOption.MaterialId, expectedFirstMaterialId());

        // 再次点击整行可取消选中
        InvokeButton(rowButton);
        Assert.False(expectedOption.IsPicked);
        Assert.Equal(0, expectedLineCountAfterPick());
    }

    private static void InvokeButton(Button button)
    {
        var peer = new ButtonAutomationPeer(button);
        var invoker = (IInvokeProvider)peer.GetPattern(PatternInterface.Invoke);
        invoker.Invoke();
        FlushDispatcher();
    }

    private static void FlushDispatcher()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(
            DispatcherPriority.Background,
            new DispatcherOperationCallback(_ =>
            {
                frame.Continue = false;
                return null;
            }),
            null);
        Dispatcher.PushFrame(frame);
    }

    private static void LayoutElement(FrameworkElement element, double width, double height)
    {
        var host = new Grid { Width = width, Height = height };
        host.Children.Add(element);
        host.Measure(new Size(width, height));
        host.Arrange(new Rect(0, 0, width, height));
        host.UpdateLayout();
    }

    private static List<T> FindVisualDescendants<T>(DependencyObject root) where T : DependencyObject
    {
        var list = new List<T>();
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            var count = VisualTreeHelper.GetChildrenCount(current);
            for (var i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(current, i);
                if (child is T typed)
                {
                    list.Add(typed);
                }
                queue.Enqueue(child);
            }
        }
        return list;
    }
}
