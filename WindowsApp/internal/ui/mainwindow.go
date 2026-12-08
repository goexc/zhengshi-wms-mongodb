package ui

import (
	"context"
	"fmt"
	"sync/atomic"
	"time"

	"github.com/lxn/walk"
	. "github.com/lxn/walk/declarative"

	"zhengshi-wms-windowsapp/internal/api"
	"zhengshi-wms-windowsapp/internal/config"
	"zhengshi-wms-windowsapp/internal/securestore"
)

type materialRow struct {
	Category      string
	Name          string
	Model         string
	HasDrawing    string
	Material      string
	Specification string
	Surface       string
	Strength      string
	SafeQuantity  string
	Detail        api.Material
}

type inventoryRow struct {
	Type        string
	ReceiptCode string
	ReceiveCode string
	Warehouse   string
	Location    string
	Name        string
	Model       string
	Quantity    string
	Available   string
	Locked      string
	Frozen      string
	Detail      api.Inventory
}

type inboundRow struct {
	Code         string
	Type         string
	Status       string
	BusinessName string
	PlanDate     string
	MaterialInfo string
	Amount       string
	Remark       string
}

type selectOption struct {
	ID    string
	Label string
}

type mainUI struct {
	acceptanceDocuments *customerDocumentsUI
	invoiceDocuments    *customerDocumentsUI
	session             *Session
	cfg                 config.Config
	window              *walk.MainWindow
	status              *walk.Label
	workspaceSplitter   *walk.Splitter
	layoutTables        map[string]*walk.TableView
	layoutSplitters     map[string]*walk.Splitter
	backgroundTasks     *backgroundTaskRegistry
	taskButton          *walk.PushButton

	sideMenu                *walk.ListBox
	sideMenuPanel           *walk.Composite
	sideMenuToggle          *walk.PushButton
	sideMenuCollapsed       bool
	tabs                    *walk.TabWidget
	closeTabButton          *walk.PushButton
	menuKeys                []string
	syncingMenu             bool
	workspaceReady          bool
	initializedPages        map[string]bool
	dashboardTab            *walk.TabPage
	globalLookupTab         *walk.TabPage
	operationTab            *walk.TabPage
	documentTab             *walk.TabPage
	materialTab             *walk.TabPage
	materialEditorTab       *walk.TabPage
	materialCategoryTab     *walk.TabPage
	materialQuoteTab        *walk.TabPage
	materialQuoteEditorTab  *walk.TabPage
	imageAssetTab           *walk.TabPage
	inventoryTab            *walk.TabPage
	inboundTab              *walk.TabPage
	inboundEditorTab        *walk.TabPage
	outboundTab             *walk.TabPage
	outboundEditorTab       *walk.TabPage
	fastOutboundTab         *walk.TabPage
	outboundReportTab       *walk.TabPage
	partnerTab              *walk.TabPage
	partnerEditorTab        *walk.TabPage
	warehouseTab            *walk.TabPage
	warehouseEditorTab      *walk.TabPage
	adminTab                *walk.TabPage
	profileTab              *walk.TabPage
	systemTab               *walk.TabPage
	businessTraceTab        *walk.TabPage
	customerFinanceTab      *walk.TabPage
	businessTraceCancel     context.CancelFunc
	businessTraceGeneration int
	dashboard               *dashboardUI
	globalLookup            *globalLookupUI
	operations              *operationCenterUI
	documents               *documentCenterUI
	inboundEditor           *inboundEditorUI
	outbound                *outboundUI
	outboundEditor          *outboundEditorUI
	fastOutbound            *fastOutboundUI
	outboundReport          *outboundReportUI
	partner                 *partnerUI
	partnerEditor           *partnerEditorUI
	warehouse               *warehouseUI
	warehouseEditor         *warehouseEditorUI
	admin                   *adminUI
	materialEditor          *materialEditorUI
	materialCategories      *materialCategoryUI
	materialQuote           *materialQuoteUI
	materialQuoteEditor     *materialQuoteEditorUI
	imageAssets             *imageAssetUI
	customerFinance         *customerFinanceUI
	profileAvatar           *walk.LineEdit
	profileAvatarStatus     *walk.Label
	profileAvatarPreview    *walk.PushButton
	profileAvatarChange     *walk.PushButton
	profileAvatarCancel     context.CancelFunc
	profileAvatarBusy       bool
	profileAvatarCancelable bool
	loggedOut               *bool
	categoryReady           bool
	categoryFailed          bool
	categoryLoading         bool
	warehouseReady          bool
	warehouseFailed         bool
	warehouseLoading        bool
	supplierReady           bool
	supplierFailed          bool
	supplierLoading         bool
	customerReady           bool
	customerFailed          bool
	customerLoading         bool

	materialCategory         *walk.ComboBox
	materialName             *walk.LineEdit
	materialModel            *walk.LineEdit
	materialSpecification    *walk.LineEdit
	materialMaterial         *walk.LineEdit
	materialSurfaceTreatment *walk.LineEdit
	materialStrengthGrade    *walk.LineEdit
	materialTable            *walk.TableView
	materialInfo             *walk.Label
	materialQuery            *walk.PushButton
	materialReset            *walk.PushButton
	materialAdd              *walk.PushButton
	materialEdit             *walk.PushButton
	materialCategoryManage   *walk.PushButton
	materialPrev             *walk.PushButton
	materialNext             *walk.PushButton
	materialSize             *walk.ComboBox
	materialCategoryOptions  []selectOption
	materialRows             []materialRow
	materialPage             int
	materialTotal            int64
	materialGeneration       int
	materialCancel           context.CancelFunc

	inventoryMode             *walk.ComboBox
	inventoryType             *walk.ComboBox
	inventoryName             *walk.LineEdit
	inventoryModel            *walk.LineEdit
	inventoryWarehouse        *walk.ComboBox
	inventoryZone             *walk.ComboBox
	inventoryRack             *walk.ComboBox
	inventoryBin              *walk.ComboBox
	inventoryTable            *walk.TableView
	inventoryInfo             *walk.Label
	inventoryQuery            *walk.PushButton
	inventoryReset            *walk.PushButton
	inventoryPrev             *walk.PushButton
	inventoryNext             *walk.PushButton
	inventorySize             *walk.ComboBox
	inventoryTrace            *walk.PushButton
	inventoryExport           *walk.PushButton
	inventoryExportStop       *walk.PushButton
	inventoryWarehouseNodes   []api.WarehouseNode
	inventoryZoneNodes        []api.WarehouseNode
	inventoryRackNodes        []api.WarehouseNode
	inventoryBinNodes         []api.WarehouseNode
	inventoryPage             int
	inventoryTotal            int64
	inventoryRows             []inventoryRow
	inventoryGeneration       int
	inventoryCancel           context.CancelFunc
	inventoryExportCancel     context.CancelFunc
	inventoryExportGeneration int
	inventoryExportBusy       bool

	inboundSearch           *walk.LineEdit
	inboundStatus           *walk.ComboBox
	inboundType             *walk.ComboBox
	inboundSupplier         *walk.ComboBox
	inboundCustomer         *walk.ComboBox
	inboundTable            *walk.TableView
	inboundInfo             *walk.Label
	inboundQuery            *walk.PushButton
	inboundReset            *walk.PushButton
	inboundPrev             *walk.PushButton
	inboundNext             *walk.PushButton
	inboundAdd              *walk.PushButton
	inboundEdit             *walk.PushButton
	inboundCheck            *walk.PushButton
	inboundDelete           *walk.PushButton
	inboundReceive          *walk.PushButton
	inboundExport           *walk.PushButton
	inboundExportStop       *walk.PushButton
	inboundActionHint       *walk.Label
	inboundSize             *walk.ComboBox
	inboundSupplierOptions  []selectOption
	inboundCustomerOptions  []selectOption
	inboundPage             int
	inboundTotal            int64
	inboundRows             []api.InboundReceipt
	inboundGeneration       int
	inboundCancel           context.CancelFunc
	inboundExportCancel     context.CancelFunc
	inboundExportGeneration int
	inboundExportBusy       bool
	inboundOperationBusy    bool
	sessionInvalidated      atomic.Bool
}

var pageSizes = []int{10, 20, 50, 100}

var pageSizeLabels = []string{"10 条/页", "20 条/页", "50 条/页", "100 条/页"}

var clientVersion = "1.7.0"
var buildTime = "development"
var gitCommit = "unknown"

type MainResult struct {
	LoggedOut bool
}

type topLevelMenuSpec struct {
	Key   string
	Label string
}

func availableTopLevelMenuSpecs(perms api.Perms, dashboard, partners, warehouses bool) []topLevelMenuSpec {
	specs := make([]topLevelMenuSpec, 0, 16)
	if dashboard {
		specs = append(specs, topLevelMenuSpec{Key: "dashboard", Label: "仓库作业台"})
	}
	specs = append(specs, topLevelMenuSpec{Key: "global_lookup", Label: "统一检索"})
	if hasMenuPath(perms.Menus, "/material/list") {
		specs = append(specs, topLevelMenuSpec{Key: "material", Label: "物料中心"})
	}
	if hasMenuPath(perms.Menus, "/material/quote") {
		specs = append(specs, topLevelMenuSpec{Key: "material_quote", Label: "新增物料报价"})
	}
	if imageAssetMenuAvailable(perms) {
		specs = append(specs, topLevelMenuSpec{Key: "image_assets", Label: "图片素材"})
	}
	if hasAnyMenuPath(perms.Menus, "/inventory/index", "/inventory/record") {
		specs = append(specs, topLevelMenuSpec{Key: "inventory", Label: "库存查询"})
	}
	if hasMenuPath(perms.Menus, "/inbound/receipt") {
		specs = append(specs, topLevelMenuSpec{Key: "inbound", Label: "入库工作台"})
	}
	if hasAnyMenuPath(perms.Menus, "/outbound/receipt", "/outbound/receipt2") {
		specs = append(specs, topLevelMenuSpec{Key: "outbound", Label: "出库执行"})
	}
	if hasMenuPath(perms.Menus, "/outbound/report") {
		specs = append(specs, topLevelMenuSpec{Key: "outbound_report", Label: "出库报表"})
	}
	if hasButton(perms.Buttons, "finance:acceptance:list") {
		specs = append(specs, topLevelMenuSpec{Key: "customer_acceptance", Label: "客户承兑"})
	}
	if hasButton(perms.Buttons, "finance:invoice:list") {
		specs = append(specs, topLevelMenuSpec{Key: "customer_invoice", Label: "销售开票"})
	}
	if partners {
		specs = append(specs, topLevelMenuSpec{Key: "partner", Label: "合作伙伴"})
	}
	if warehouses {
		specs = append(specs, topLevelMenuSpec{Key: "warehouse", Label: "仓储结构"})
	}
	if adminMenuAvailable(perms) {
		specs = append(specs, topLevelMenuSpec{Key: "admin", Label: "系统管理"})
	}
	if documentMenuAvailable(perms) {
		specs = append(specs, topLevelMenuSpec{Key: "documents", Label: "单据预览与打印"})
	}
	return append(specs,
		topLevelMenuSpec{Key: "operations", Label: "操作复核"},
		topLevelMenuSpec{Key: "profile", Label: "个人中心"},
		topLevelMenuSpec{Key: "system", Label: "系统信息"},
	)
}

func (ui *mainUI) initialTopLevelPageKeys() []string {
	if ui.workspaceMatchesSession() && len(ui.cfg.Workspace.OpenPages) > 0 {
		desired := make(map[string]bool, len(ui.cfg.Workspace.OpenPages))
		for _, key := range ui.cfg.Workspace.OpenPages {
			desired[key] = true
		}
		result := make([]string, 0, len(desired))
		for _, key := range ui.menuKeys {
			if key != "system" && desired[key] {
				result = append(result, key)
			}
		}
		return result
	}
	if stringIndex(ui.menuKeys, "dashboard") >= 0 {
		return []string{"dashboard"}
	}
	return []string{"global_lookup"}
}

func (ui *mainUI) systemPageWidget() TabPage {
	return TabPage{
		AssignTo: &ui.systemTab,
		Title:    "系统信息",
		Layout:   VBox{Margins: Margins{Left: 24, Top: 24, Right: 24, Bottom: 24}, Spacing: 10},
		Children: []Widget{
			Label{Text: "系统信息", Font: Font{Family: "Microsoft YaHei UI", PointSize: 15, Bold: true}, Accessibility: Accessibility{Name: "系统信息"}},
			Label{Text: "Windows 原生仓库执行客户端，当前直接连接线上 API。", TextColor: secondaryTextColor()},
			HSpacer{Size: 8},
			Label{Text: fmt.Sprintf("当前账号：%s（%s）", ui.session.Profile.Name, ui.session.Profile.DepartmentName)},
			Label{Text: "服务地址：" + ui.cfg.APIBaseURL},
			Label{Text: fmt.Sprintf("已加载 %d 个顶级权限菜单。", len(ui.session.Perms.Menus))},
			Label{Text: "客户端按账号权限创建功能入口；业务页按需加载，所有写操作仍由服务端权限及状态规则最终校验。"},
			Label{Text: fmt.Sprintf("客户端版本：v%s    构建时间：%s    提交：%s", clientVersion, buildTime, gitCommit)},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				PushButton{Text: "查看诊断信息", MinSize: Size{Width: 108, Height: 32}, Accessibility: Accessibility{Name: "查看只读诊断信息"}, OnClicked: ui.showDiagnosticsDialog},
				Label{Text: "诊断摘要不包含密码或身份 Token。", TextColor: secondaryTextColor()},
				HSpacer{},
			}},
			VSpacer{},
		},
	}
}

func RunMain(session *Session, cfg config.Config) (MainResult, error) {
	var result MainResult
	dashboardSpecs := dashboardCardSpecs(session.Perms)
	ui := &mainUI{
		session: session, cfg: cfg, materialPage: 1, inventoryPage: 1, inboundPage: 1,
		initializedPages: make(map[string]bool),
		layoutTables:     make(map[string]*walk.TableView),
		layoutSplitters:  make(map[string]*walk.Splitter),
		backgroundTasks:  newBackgroundTaskRegistry(),
		loggedOut:        &result.LoggedOut,
		dashboard:        newDashboardUI(dashboardSpecs),
		globalLookup:     newGlobalLookupUI(),
		operations:       newOperationCenterUI(),
		documents:        newDocumentCenterUI(),
		outbound:         newOutboundUI(),
		outboundReport:   newOutboundReportUI(),
		partner:          newPartnerUI(availablePartnerKinds(session.Perms)),
		warehouse:        newWarehouseUI(availableWarehouseKinds(session.Perms)),
		materialQuote:    newMaterialQuoteUI(),
		imageAssets:      newImageAssetUI(),
	}
	if !ui.workspaceMatchesSession() || ui.cfg.Workspace.LayoutVersion != workspaceLayoutVersion {
		ui.cfg.Workspace.LayoutVersion = workspaceLayoutVersion
		ui.cfg.Workspace.TableLayouts = nil
		ui.cfg.Workspace.SplitterLayouts = nil
	}
	ui.sideMenuCollapsed = ui.workspaceMatchesSession() && cfg.Workspace.SideMenuCollapsed
	ui.loadOperationJournal()
	title := fmt.Sprintf("正时 WMS · %s", session.Profile.Name)
	pages := make([]TabPage, 0, 8)
	menuLabels := make([]string, 0, 9)
	menuSpecs := availableTopLevelMenuSpecs(session.Perms, len(dashboardSpecs) > 0, len(ui.partner.kinds) > 0, len(ui.warehouse.kinds) > 0)
	for _, spec := range menuSpecs {
		menuLabels = append(menuLabels, spec.Label)
		ui.menuKeys = append(ui.menuKeys, spec.Key)
	}
	for _, key := range ui.initialTopLevelPageKeys() {
		page, err := ui.pageDeclaration(key)
		if err != nil {
			return result, err
		}
		pages = append(pages, page)
	}
	pages = append(pages, ui.systemPageWidget())
	initialBounds := ui.initialMainWindowBounds()
	envLabel, envTooltip, envColor := environmentBanner(cfg.APIBaseURL)
	err := MainWindow{
		AssignTo: &ui.window,
		Title:    title,
		MinSize:  Size{Width: mainWindowMinWidth, Height: mainWindowMinHeight},
		Bounds:   Rectangle{X: initialBounds.X, Y: initialBounds.Y, Width: initialBounds.Width, Height: initialBounds.Height},
		Font:     Font{Family: "Microsoft YaHei UI", PointSize: 9},
		Layout:   VBox{Margins: Margins{Left: 16, Top: 12, Right: 16, Bottom: 10}, Spacing: 10},
		MenuItems: []MenuItem{
			Menu{
				Text: "工作区",
				Items: []MenuItem{
					Action{
						Text: "刷新当前页", Shortcut: Shortcut{Key: walk.KeyF5},
						OnTriggered: ui.refreshCurrentPage,
					},
					Action{
						Text: "定位到筛选条件", Shortcut: Shortcut{Modifiers: walk.ModControl, Key: walk.KeyF},
						OnTriggered: ui.focusCurrentPageSearch,
					},
					Action{
						Text: "统一检索", Shortcut: Shortcut{Modifiers: walk.ModControl, Key: walk.KeyK},
						OnTriggered: func() { ui.openTab("global_lookup") },
					},
					Action{
						Text: "新建当前模块单据", Shortcut: Shortcut{Modifiers: walk.ModControl, Key: walk.KeyN},
						OnTriggered: ui.newCurrentRecord,
					},
					Action{
						Text: "保存当前编辑页", Shortcut: Shortcut{Modifiers: walk.ModControl, Key: walk.KeyS},
						OnTriggered: ui.saveCurrentEditor,
					},
					Separator{},
					Action{
						Text: "关闭当前标签", Shortcut: Shortcut{Modifiers: walk.ModControl, Key: walk.KeyW},
						OnTriggered: ui.closeCurrentTab,
					},
					Action{
						Text: "展开或收起功能菜单", Shortcut: Shortcut{Modifiers: walk.ModControl, Key: walk.KeyM},
						OnTriggered: ui.toggleSideMenu,
					},
					Separator{},
					Action{
						Text:        "检查更新",
						OnTriggered: func() { ui.checkForWindowsUpdate(true) },
					},
				},
			},
		},
		Children: []Widget{
			Composite{
				Layout: HBox{Spacing: 10},
				Children: []Widget{
					Label{Text: "正时 WMS", Font: Font{Family: "Microsoft YaHei UI", PointSize: 16, Bold: true}},
					Label{Text: envLabel, Font: Font{Family: "Microsoft YaHei UI", PointSize: 9, Bold: true}, TextColor: envColor, ToolTipText: envTooltip},
					Label{Text: cfg.APIBaseURL, TextColor: secondaryTextColor()},
					HSpacer{},
					Label{Text: session.Profile.Name, Font: Font{Family: "Microsoft YaHei UI", PointSize: 9, Bold: true}},
					Label{Text: session.Profile.DepartmentName, TextColor: secondaryTextColor()},
					PushButton{Text: "个人中心", MinSize: Size{Width: 92, Height: 30}, Accessibility: Accessibility{Name: "打开个人中心"}, OnClicked: func() { ui.openTab("profile") }},
					PushButton{Text: "退出登录", Accessibility: Accessibility{Name: "退出当前账号"}, OnClicked: func() {
						if !ui.confirmSessionExit("退出登录") {
							return
						}
						ui.saveWorkspaceState()
						result.LoggedOut = true
						_ = securestore.Delete()
						logoutCtx, logoutCancel := context.WithTimeout(context.Background(), 1500*time.Millisecond)
						_ = session.Client.Logout(logoutCtx)
						logoutCancel()
						ui.window.Close()
					}},
				},
			},
			HSplitter{
				AssignTo:      &ui.workspaceSplitter,
				HandleWidth:   4,
				StretchFactor: 1,
				Children: []Widget{
					Composite{
						AssignTo:      &ui.sideMenuPanel,
						Visible:       !ui.sideMenuCollapsed,
						MinSize:       Size{Width: 176},
						MaxSize:       Size{Width: 204},
						StretchFactor: 2,
						Layout:        VBox{Margins: Margins{Left: 12, Top: 12, Right: 12, Bottom: 12}, Spacing: 8},
						Children: []Widget{
							Label{Text: "功能菜单", Font: Font{Family: "Microsoft YaHei UI", PointSize: 12, Bold: true}},
							Label{Text: "单击打开或切换工作页", TextColor: secondaryTextColor()},
							ListBox{
								AssignTo:              &ui.sideMenu,
								Model:                 menuLabels,
								MinSize:               Size{Width: 176, Height: 240},
								StretchFactor:         1,
								Accessibility:         Accessibility{Name: "功能菜单", Description: "选择后打开或切换工作页"},
								OnCurrentIndexChanged: ui.openSelectedMenu,
								OnItemActivated:       ui.openSelectedMenu,
							},
							Label{Text: "关闭的页面可从菜单重新打开。", TextColor: secondaryTextColor()},
						},
					},
					Composite{
						StretchFactor: 12,
						Layout:        VBox{Margins: Margins{Left: 8, Top: 6, Right: 2, Bottom: 2}, Spacing: 6},
						Children: []Widget{
							Composite{
								Layout: HBox{Spacing: 8},
								Children: []Widget{
									PushButton{
										AssignTo:      &ui.sideMenuToggle,
										Text:          ui.sideMenuToggleText(),
										MinSize:       Size{Width: 92, Height: 30},
										ToolTipText:   "展开或收起左侧功能菜单（Ctrl+M）",
										Accessibility: Accessibility{Name: ui.sideMenuToggleAccessibilityName()},
										OnClicked:     ui.toggleSideMenu,
									},
									Label{Text: "工作区", Font: Font{Family: "Microsoft YaHei UI", PointSize: 10, Bold: true}},
									Label{Text: "业务页面以标签方式打开", TextColor: secondaryTextColor()},
									HSpacer{},
									PushButton{
										AssignTo:      &ui.closeTabButton,
										Text:          "关闭当前标签",
										MinSize:       Size{Width: 110, Height: 30},
										ToolTipText:   "关闭当前业务标签；可从左侧菜单重新打开",
										Accessibility: Accessibility{Name: "关闭当前业务标签"},
										OnClicked:     ui.closeCurrentTab,
									},
								},
							},
							TabWidget{
								AssignTo:              &ui.tabs,
								Pages:                 pages,
								StretchFactor:         1,
								Accessibility:         Accessibility{Name: "业务工作区标签"},
								OnCurrentIndexChanged: ui.handleTabChanged,
							},
						},
					},
				},
			},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				Label{AssignTo: &ui.status, Text: "已连接线上 API · 页面将按需加载", TextColor: secondaryTextColor(), Accessibility: Accessibility{Name: "客户端状态", Description: "显示加载、提交和错误恢复状态"}},
				HSpacer{},
				PushButton{AssignTo: &ui.taskButton, Text: "后台任务（0）", Enabled: false, MinSize: Size{Width: 112, Height: 28}, ToolTipText: "查看可安全取消的查询导出任务", Accessibility: Accessibility{Name: "查看后台任务，当前 0 项"}, OnClicked: ui.showBackgroundTasks},
			}},
		},
	}.Create()
	if err != nil {
		return result, err
	}
	ui.registerSplitterLayout("main.workspace", ui.workspaceSplitter)
	if err := ui.installTabCloseHandler(); err != nil {
		ui.window.Dispose()
		return result, err
	}
	setAsyncIncidentHandler(func(incidentID string) {
		defer func() { _ = recover() }()
		if ui.window == nil || ui.window.IsDisposed() {
			return
		}
		ui.window.Synchronize(func() {
			if ui.status == nil || ui.window.IsDisposed() {
				return
			}
			ui.status.SetText("后台任务已安全停止，故障编号：" + incidentID + "。如涉及写操作，请在“操作复核”中确认线上结果。")
			ui.status.SetTextColor(dangerTextColor())
		})
	})
	ui.restoreWorkspaceTabs()
	session.Client.SetOperationObserver(ui.recordOperation)
	session.Client.SetUnauthorizedHandler(func() {
		if !ui.sessionInvalidated.CompareAndSwap(false, true) {
			return
		}
		_ = securestore.Delete()
		guardedGo(func() {
			ui.window.Synchronize(func() {
				result.LoggedOut = true
				walk.MsgBox(ui.window, "登录状态已失效", "线上服务已拒绝当前身份凭据，客户端已清除本地登录缓存。关闭主窗口后将返回登录页。", walk.MsgBoxIconWarning)
				ui.window.Close()
			})
		})
	})
	ui.window.Closing().Attach(func(canceled *bool, _ walk.CloseReason) {
		if result.LoggedOut {
			return
		}
		if !ui.confirmSessionExit("退出客户端") {
			*canceled = true
			return
		}
		ui.saveWorkspaceState()
	})
	ui.window.Disposing().Attach(func() {
		setAsyncIncidentHandler(nil)
		session.Client.SetUnauthorizedHandler(nil)
		session.Client.SetOperationObserver(nil)
		ui.disposeDetachedTabs()
	})
	ui.handleTabChanged()
	ui.showRestoredOperationSummary()
	ui.checkForWindowsUpdate(false)
	ui.window.Run()
	return result, nil
}
