using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xunit;
using ZhengshiWMS.App.ViewModels;
using ZhengshiWMS.App.Views;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.Tests;

public sealed class UiSmokeTests
{
    [Fact]
    public void AllWpfViewsAndWindowsInstantiateCleanlyOnStaThread()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (Application.Current is null)
                {
                    var app = new ZhengshiWMS.App.App();
                    app.InitializeComponent();
                }

                var handler = new StubHttpMessageHandler((req, _) =>
                {
                    if (req.RequestUri!.AbsolutePath == ApiRoutes.OutboundPage || req.RequestUri.AbsolutePath == ApiRoutes.CustomerList)
                    {
                        return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { total = 0, list = Array.Empty<object>() } }));
                    }
                    return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() }));
                });
                using var http = new HttpClient(handler);
                var apiClient = new WmsApiClient(http);
                var cfgStore = new InMemoryConfigStore();
                var sessStore = new InMemorySessionStore();
                var sessionManager = new SessionManager(apiClient, cfgStore, sessStore);
                var workflow = new OutboundWorkflowService(apiClient);
                var dialogs = new FakeDialogService();

                var session = new UserSession
                {
                    ApiBaseUrl = ClientConstants.DefaultApiBaseUrl,
                    Login = new LoginData { Name = "测试仓管", Mobile = "13800001111", Token = "t" },
                    Profile = new UserProfile { Name = "测试仓管", DepartmentName = "仓储部", CompanyName = "双喜机械" },
                    Permissions = new AccountPermissions
                    {
                        Buttons =
                        [
                            new ButtonPermission { Name = "极速开单", Perms = "outbound:order:dispatch" },
                            new ButtonPermission { Name = "确认签收", Perms = "outbound:order:receipt" },
                            new ButtonPermission { Name = "极速签收", Perms = "outbound:order:fast" }
                        ]
                    }
                };

                var sampleOrder = new OutboundOrderItem
                {
                    Id = "65f000000000000000000001",
                    Code = "D-20261224-001",
                    Status = OutboundStatuses.Dispatched,
                    Type = OutboundTypes.Sale,
                    CustomerId = "65f000000000000000000002",
                    CustomerName = "测试客户"
                };

                var loginWin = new LoginWindow(new LoginViewModel(sessionManager));
                Assert.NotNull(loginWin);

                using var mainVm = new MainViewModel(session, sessionManager, apiClient, workflow, dialogs);
                var mainWin = new MainWindow(mainVm, sessionManager);
                Assert.NotNull(mainWin);

                var listView = new OutboundListView { DataContext = mainVm.OutboundListVm };
                Assert.NotNull(listView);

                var dispatchView = new FastDispatchView { DataContext = mainVm.FastDispatchVm };
                Assert.NotNull(dispatchView);

                var receiptView = new FastReceiptView { DataContext = mainVm.FastReceiptVm };
                Assert.NotNull(receiptView);

                var confirmWin = new ConfirmReceiptWindow(new ConfirmReceiptViewModel(apiClient, dialogs, sampleOrder));
                Assert.NotNull(confirmWin);

                var doc = new DeliveryPrintDocument(sampleOrder, [], "双喜机械");
                var printWin = new DeliveryPrintPreviewWindow(new DeliveryPrintPreviewViewModel(sessionManager, dialogs, doc));
                Assert.NotNull(printWin);

                var qrWin = new OrderQrCodeWindow(sampleOrder);
                Assert.NotNull(qrWin);

                var pickerWin = new MaterialPickerWindow(new MaterialPickerViewModel(apiClient));
                Assert.NotNull(pickerWin);

                var priceWin = new MaterialPriceHistoryWindow(apiClient, new MaterialItem { Id = "65f100000000000000000001", Name = "螺栓", Model = "M8" }, null);
                Assert.NotNull(priceWin);

                var attachWin = new AttachmentViewerWindow(apiClient, "回单", []);
                Assert.NotNull(attachWin);

                var captureDir = Environment.GetEnvironmentVariable("WMS_CAPTURE_UI_DIR");
                if (!string.IsNullOrWhiteSpace(captureDir))
                {
                    Directory.CreateDirectory(captureDir);
                    var loginRoot = (FrameworkElement)loginWin.Content;
                    loginWin.Content = null;
                    loginRoot.DataContext = loginWin.DataContext;
                    CaptureElement(loginRoot, 530, 652, Path.Combine(captureDir, "01_login.png"));

                    var mainRoot = (FrameworkElement)mainWin.Content;
                    mainWin.Content = null;
                    mainRoot.DataContext = mainVm;
                    mainRoot.Resources = mainWin.Resources;

                    // 填充演示数据用于视觉检查
                    mainVm.OutboundListVm.Orders.Add(new OutboundOrderRowVm(sampleOrder));
                    mainVm.OutboundListVm.Orders.Add(new OutboundOrderRowVm(new OutboundOrderItem
                    {
                        Id = "2", Code = "D-20261224-002", Status = OutboundStatuses.Signed, Type = OutboundTypes.Sale,
                        CustomerName = "山东正时机械制造有限公司", TotalAmount = 3280.50m, DepartureTime = 1797955200, FinanceStatus = "pending_review"
                    }));
                    mainVm.OutboundListVm.SelectedOrder = mainVm.OutboundListVm.Orders[0];
                    mainVm.OutboundListVm.SelectedMaterials.Add(new OutboundOrderMaterial
                    {
                        Index = 1, Model = "M12×40", Name = "内六角圆柱头螺栓", Specification = "304不锈钢", Quantity = 200, Unit = "个", Price = 1.25m
                    });
                    CaptureElement(mainRoot, 1360, 820, Path.Combine(captureDir, "02_outbound_list.png"));

                    mainVm.Navigate(NavSection.FastDispatch);
                    var demoCustomer = new CustomerItem { Id = "c1", Name = "诸城市双喜机械有限公司", Code = "C001", DefaultTaxMode = TaxModes.Included };
                    mainVm.FastDispatchVm.FilteredCustomers.Add(demoCustomer);
                    mainVm.FastDispatchVm.SelectedCustomer = demoCustomer;
                    CaptureElement(mainRoot, 1360, 820, Path.Combine(captureDir, "03_dispatch_step1.png"));

                    var demoFreq = new FrequentMaterialOptionVm(new OutboundCustomerMaterialItem
                    {
                        MaterialId = "m1", Model = "M12×40", Name = "内六角圆柱头螺栓", Specification = "304不锈钢", Unit = "个", DeliveryCount = 18
                    }, false);
                    mainVm.FastDispatchVm.FrequentMaterials.Add(demoFreq);
                    mainVm.FastDispatchVm.ToggleFrequentMaterialCommand.Execute(demoFreq);
                    mainVm.FastDispatchVm.GoToStepCommand.Execute("1");
                    CaptureElement(mainRoot, 1360, 820, Path.Combine(captureDir, "04_dispatch_step2.png"));

                    mainVm.FastDispatchVm.GoToStepCommand.Execute("2");
                    CaptureElement(mainRoot, 1360, 820, Path.Combine(captureDir, "05_dispatch_step3.png"));

                    mainVm.Navigate(NavSection.FastReceipt);
                    mainVm.FastReceiptVm.FilteredCustomers.Add(demoCustomer);
                    mainVm.FastReceiptVm.SelectedCustomer = demoCustomer;
                    mainVm.FastReceiptVm.OrderCode = "O-202612-088";
                    mainVm.FastReceiptVm.AddFrequentMaterialCommand.Execute(demoFreq.Item);
                    mainVm.FastReceiptVm.Lines[0].Quantity = 500;
                    mainVm.FastReceiptVm.Lines[0].Price = 2.40m;
                    mainVm.FastReceiptVm.Lines[0].ReferenceHint = "历史价 ¥2.4";
                    mainVm.FastReceiptVm.GoToStepCommand.Execute("2");
                    CaptureElement(mainRoot, 1360, 820, Path.Combine(captureDir, "06_fast_receipt_step3.png"));
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(failure);
    }

    private static void CaptureElement(FrameworkElement element, int width, int height, string outputPath)
    {
        var host = new Grid { Width = width, Height = height, Background = new SolidColorBrush(Color.FromRgb(244, 248, 247)) };
        if (element.Parent is Panel oldPanel) oldPanel.Children.Remove(element);
        else if (element.Parent is ContentControl oldCc) oldCc.Content = null;
        else if (element.Parent is Decorator oldDec) oldDec.Child = null;
        host.Children.Add(element);

        host.Measure(new Size(width, height));
        host.Arrange(new Rect(0, 0, width, height));
        host.UpdateLayout();

        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(host);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(outputPath);
        encoder.Save(fs);
    }
}
