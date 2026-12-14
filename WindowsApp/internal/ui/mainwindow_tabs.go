package ui

import (
	"fmt"
	"strings"

	"github.com/lxn/walk"
	. "github.com/lxn/walk/declarative"
)

type mainUITabs struct {
	dashboardTab           *walk.TabPage
	globalLookupTab        *walk.TabPage
	operationTab           *walk.TabPage
	documentTab            *walk.TabPage
	materialTab            *walk.TabPage
	materialEditorTab      *walk.TabPage
	materialCategoryTab    *walk.TabPage
	materialQuoteTab       *walk.TabPage
	materialQuoteEditorTab *walk.TabPage
	imageAssetTab          *walk.TabPage
	inventoryTab           *walk.TabPage
	inboundTab             *walk.TabPage
	inboundEditorTab       *walk.TabPage
	outboundTab            *walk.TabPage
	outboundEditorTab      *walk.TabPage
	fastOutboundTab        *walk.TabPage
	outboundReportTab      *walk.TabPage
	partnerTab             *walk.TabPage
	partnerEditorTab       *walk.TabPage
	warehouseTab           *walk.TabPage
	warehouseEditorTab     *walk.TabPage
	adminTab               *walk.TabPage
	profileTab             *walk.TabPage
	systemTab              *walk.TabPage
	businessTraceTab       *walk.TabPage
	customerFinanceTab     *walk.TabPage
}

func (ui *mainUI) sideMenuToggleText() string {
	if ui.sideMenuCollapsed {
		return "展开菜单"
	}
	return "收起菜单"
}

func (ui *mainUI) sideMenuToggleAccessibilityName() string {
	if ui.sideMenuCollapsed {
		return "展开左侧功能菜单"
	}
	return "收起左侧功能菜单"
}

func (ui *mainUI) toggleSideMenu() {
	if ui.sideMenuPanel == nil {
		return
	}
	ui.sideMenuCollapsed = !ui.sideMenuCollapsed
	ui.sideMenuPanel.SetVisible(!ui.sideMenuCollapsed)
	if ui.sideMenuToggle != nil {
		ui.sideMenuToggle.SetText(ui.sideMenuToggleText())
		_ = ui.sideMenuToggle.Accessibility().SetName(ui.sideMenuToggleAccessibilityName())
	}
	if ui.status != nil {
		ui.status.SetText(map[bool]string{true: "左侧功能菜单已收起，可使用“展开菜单”恢复。", false: "左侧功能菜单已展开。"}[ui.sideMenuCollapsed])
	}
}

func (ui *mainUI) openSelectedMenu() {
	if ui.syncingMenu || ui.sideMenu == nil {
		return
	}
	index := ui.sideMenu.CurrentIndex()
	if index < 0 || index >= len(ui.menuKeys) {
		return
	}
	ui.openTab(ui.menuKeys[index])
}

func (ui *mainUI) openTab(key string) {
	if ui.tabs == nil {
		return
	}
	if stringIndex(ui.menuKeys, key) < 0 {
		if ui.status != nil {
			ui.status.SetText("当前账号没有打开该工作页的菜单权限。")
			ui.status.SetTextColor(dangerTextColor())
		}
		return
	}
	page := ui.tabForKey(key)
	created := false
	if page == nil {
		var err error
		page, err = ui.createTab(key)
		if err != nil {
			walk.MsgBox(ui.window, "无法打开页面", err.Error(), walk.MsgBoxIconError)
			return
		}
		created = true
	} else if ui.tabs.Pages().Index(page) < 0 {
		if err := ui.tabs.Pages().Insert(ui.tabInsertionIndex(key), page); err != nil {
			walk.MsgBox(ui.window, "无法恢复页面", err.Error(), walk.MsgBoxIconError)
			return
		}
		created = true
	}
	targetIndex := ui.tabs.Pages().Index(page)
	if created && ui.tabs.CurrentIndex() == targetIndex && ui.tabs.Pages().Len() > 1 {
		otherIndex := targetIndex + 1
		if otherIndex >= ui.tabs.Pages().Len() {
			otherIndex = targetIndex - 1
		}
		_ = ui.tabs.SetCurrentIndex(otherIndex)
	}
	if err := ui.tabs.SetCurrentIndex(targetIndex); err != nil {
		walk.MsgBox(ui.window, "无法切换页面", err.Error(), walk.MsgBoxIconError)
	}
	ui.initializePage(key)
	ui.saveWorkspaceState()
}

func (ui *mainUI) closeCurrentTab() {
	if ui.tabs == nil {
		return
	}
	ui.closeTabAt(ui.tabs.CurrentIndex())
}

func (ui *mainUI) closeTabAt(index int) {
	if ui.tabs == nil {
		return
	}
	if index < 0 || index >= ui.tabs.Pages().Len() {
		return
	}
	page := ui.tabs.Pages().At(index)
	if page == ui.systemTab {
		return
	}
	if page == ui.inboundEditorTab {
		ui.closeInboundEditor(false)
		return
	}
	if page == ui.materialEditorTab {
		ui.closeMaterialEditor(false)
		return
	}
	if page == ui.materialCategoryTab {
		ui.closeMaterialCategoryPage()
		return
	}
	if page == ui.materialQuoteEditorTab {
		ui.closeMaterialQuoteEditor(false)
		return
	}
	if page == ui.outboundEditorTab {
		ui.closeOutboundEditor(false)
		return
	}
	if page == ui.fastOutboundTab {
		ui.closeFastOutbound(false)
		return
	}
	if page == ui.partnerEditorTab {
		ui.closePartnerEditor(false)
		return
	}
	if page == ui.warehouseEditorTab {
		ui.closeWarehouseEditor(false)
		return
	}
	if page == ui.customerFinanceTab {
		ui.closeCustomerFinanceTab()
		return
	}
	if page == ui.profileTab && ui.profileAvatarBusy {
		walk.MsgBox(ui.window, "头像任务正在执行", "请先取消头像上传，或等待头像更新与线上回读完成后再关闭页面。", walk.MsgBoxIconInformation)
		return
	}
	pageKey := ui.keyForTab(page)
	if err := ui.tabs.Pages().RemoveAt(index); err != nil {
		walk.MsgBox(ui.window, "无法关闭页面", err.Error(), walk.MsgBoxIconError)
		return
	}
	if pageKey != "" {
		ui.releasePage(pageKey)
	}
	if page != nil && !page.IsDisposed() {
		page.Dispose()
	}
	ui.syncNavigationFromTab()
	ui.saveWorkspaceState()
}

func (ui *mainUI) disposeDetachedTabs() {
	for _, s := range []*customerDocumentsUI{ui.acceptanceDocuments, ui.invoiceDocuments} {
		if s != nil {
			s.closed.Store(true)
			if s.cancel != nil {
				s.cancel()
			}
			if s.tab != nil && ui.tabs.Pages().Index(s.tab) < 0 {
				s.tab.Dispose()
			}
		}
	}
	for key := range ui.initializedPages {
		ui.releasePage(key)
	}
	if ui.tabs == nil {
		return
	}
	if ui.globalLookup != nil && ui.globalLookup.cancel != nil {
		ui.globalLookup.cancel()
	}
	if ui.documents != nil && ui.documents.cancel != nil {
		ui.documents.cancel()
	}
	if ui.inboundEditor != nil {
		ui.inboundEditor.dispose()
	}
	if ui.businessTraceCancel != nil {
		ui.businessTraceCancel()
	}
	if ui.outboundEditor != nil {
		ui.outboundEditor.dispose()
	}
	if ui.fastOutbound != nil {
		ui.fastOutbound.dispose()
	}
	if ui.partnerEditor != nil {
		ui.partnerEditor.dispose()
	}
	if ui.warehouseEditor != nil {
		ui.warehouseEditor.dispose()
	}
	if ui.materialEditor != nil {
		ui.materialEditor.dispose()
	}
	if ui.materialCategories != nil {
		ui.materialCategories.dispose()
	}
	if ui.materialQuote != nil {
		ui.materialQuote.dispose()
	}
	if ui.materialQuoteEditor != nil {
		ui.materialQuoteEditor.dispose()
	}
	if ui.customerFinance != nil {
		ui.customerFinance.dispose()
	}
	if ui.admin != nil {
		ui.admin.dispose()
	}
	if ui.profileAvatarCancel != nil {
		ui.profileAvatarCancel()
	}
	for _, page := range []*walk.TabPage{
		ui.dashboardTab, ui.globalLookupTab, ui.operationTab, ui.documentTab, ui.materialTab, ui.materialEditorTab, ui.materialCategoryTab, ui.materialQuoteTab, ui.materialQuoteEditorTab,
		ui.imageAssetTab,
		ui.inventoryTab, ui.inboundTab, ui.inboundEditorTab, ui.outboundTab, ui.outboundEditorTab, ui.fastOutboundTab,
		ui.outboundReportTab, ui.partnerTab, ui.partnerEditorTab, ui.warehouseTab, ui.warehouseEditorTab, ui.adminTab, ui.profileTab,
		ui.businessTraceTab,
		ui.customerFinanceTab,
	} {
		if page != nil && ui.tabs.Pages().Index(page) < 0 {
			page.Dispose()
		}
	}
}

func (ui *mainUI) createTab(key string) (*walk.TabPage, error) {
	pageDecl, err := ui.pageDeclaration(key)
	if err != nil {
		return nil, err
	}
	if err := pageDecl.Create(NewBuilder(nil)); err != nil {
		return nil, err
	}
	page := ui.tabForKey(key)
	if page == nil {
		return nil, fmt.Errorf("工作页创建失败：%s", key)
	}
	if err := ui.tabs.Pages().Insert(ui.tabInsertionIndex(key), page); err != nil {
		page.Dispose()
		ui.releasePage(key)
		return nil, err
	}
	ui.initializePage(key)
	ui.loadFilterOptions()
	return page, nil
}

func (ui *mainUI) pageDeclaration(key string) (TabPage, error) {
	switch key {
	case "customer_acceptance":
		return ui.customerDocumentsPage("acceptance"), nil
	case "customer_invoice":
		return ui.customerDocumentsPage("invoice"), nil
	case "dashboard":
		return ui.dashboardPageWidget(), nil
	case "global_lookup":
		return ui.globalLookupPageWidget(), nil
	case "operations":
		return ui.operationCenterPageWidget(), nil
	case "documents":
		return ui.documentCenterPageWidget(), nil
	case "material":
		return ui.materialPageWidget(), nil
	case "material_quote":
		return ui.materialQuotePageWidget(), nil
	case "image_assets":
		return ui.imageAssetPageWidget(), nil
	case "inventory":
		return ui.inventoryPageWidget(), nil
	case "inbound":
		return ui.inboundPageWidget(), nil
	case "outbound":
		return ui.outboundPageWidget(), nil
	case "outbound_report":
		return ui.outboundReportPageWidget(), nil
	case "partner":
		return ui.partnerPageWidget(), nil
	case "warehouse":
		return ui.warehousePageWidget(), nil
	case "admin":
		return ui.adminPageWidget(), nil
	case "profile":
		return ui.profilePageWidget(), nil
	default:
		return TabPage{}, fmt.Errorf("未知工作页：%s", key)
	}
}

func (ui *mainUI) handleTabChanged() {
	ui.syncNavigationFromTab()
	if !ui.workspaceReady || ui.tabs == nil {
		return
	}
	index := ui.tabs.CurrentIndex()
	if index < 0 || index >= ui.tabs.Pages().Len() {
		return
	}
	key := ui.keyForTab(ui.tabs.Pages().At(index))
	ui.initializePage(key)
	ui.loadFilterOptions()
	ui.saveWorkspaceState()
}

func (ui *mainUI) tabInsertionIndex(key string) int {
	targetOrder := stringIndex(ui.menuKeys, key)
	if targetOrder < 0 || ui.tabs == nil {
		return 0
	}
	index := 0
	for pageIndex := 0; pageIndex < ui.tabs.Pages().Len(); pageIndex++ {
		pageKey := ui.keyForTab(ui.tabs.Pages().At(pageIndex))
		if stringIndex(ui.menuKeys, pageKey) < targetOrder {
			index++
		}
	}
	return index
}

func (ui *mainUI) syncNavigationFromTab() {
	if ui.tabs == nil || ui.sideMenu == nil || ui.closeTabButton == nil {
		return
	}
	index := ui.tabs.CurrentIndex()
	if index < 0 || index >= ui.tabs.Pages().Len() {
		ui.closeTabButton.SetEnabled(false)
		return
	}
	page := ui.tabs.Pages().At(index)
	key := ui.keyForTab(page)
	ui.closeTabButton.SetEnabled(page != ui.systemTab)

	menuIndex := stringIndex(ui.menuKeys, key)
	if menuIndex < 0 || ui.sideMenu.CurrentIndex() == menuIndex {
		return
	}
	ui.syncingMenu = true
	_ = ui.sideMenu.SetCurrentIndex(menuIndex)
	ui.syncingMenu = false
}

func (ui *mainUI) tabForKey(key string) *walk.TabPage {
	switch key {
	case "customer_acceptance":
		if ui.acceptanceDocuments != nil {
			return ui.acceptanceDocuments.tab
		}
		return nil
	case "customer_invoice":
		if ui.invoiceDocuments != nil {
			return ui.invoiceDocuments.tab
		}
		return nil
	case "dashboard":
		return ui.dashboardTab
	case "global_lookup":
		return ui.globalLookupTab
	case "operations":
		return ui.operationTab
	case "documents":
		return ui.documentTab
	case "material":
		return ui.materialTab
	case "material_editor":
		return ui.materialEditorTab
	case "material_category":
		return ui.materialCategoryTab
	case "material_quote":
		return ui.materialQuoteTab
	case "material_quote_editor":
		return ui.materialQuoteEditorTab
	case "image_assets":
		return ui.imageAssetTab
	case "inventory":
		return ui.inventoryTab
	case "inbound":
		return ui.inboundTab
	case "inbound_editor":
		return ui.inboundEditorTab
	case "outbound":
		return ui.outboundTab
	case "outbound_editor":
		return ui.outboundEditorTab
	case "fast_outbound":
		return ui.fastOutboundTab
	case "outbound_report":
		return ui.outboundReportTab
	case "business_trace":
		return ui.businessTraceTab
	case "customer_finance":
		return ui.customerFinanceTab
	case "partner":
		return ui.partnerTab
	case "partner_editor":
		return ui.partnerEditorTab
	case "warehouse":
		return ui.warehouseTab
	case "warehouse_editor":
		return ui.warehouseEditorTab
	case "admin":
		return ui.adminTab
	case "profile":
		return ui.profileTab
	case "system":
		return ui.systemTab
	default:
		return nil
	}
}

func (ui *mainUI) keyForTab(page *walk.TabPage) string {
	if ui.acceptanceDocuments != nil && page == ui.acceptanceDocuments.tab {
		return "customer_acceptance"
	}
	if ui.invoiceDocuments != nil && page == ui.invoiceDocuments.tab {
		return "customer_invoice"
	}
	switch page {
	case ui.dashboardTab:
		return "dashboard"
	case ui.globalLookupTab:
		return "global_lookup"
	case ui.operationTab:
		return "operations"
	case ui.documentTab:
		return "documents"
	case ui.materialTab:
		return "material"
	case ui.materialEditorTab:
		return "material_editor"
	case ui.materialCategoryTab:
		return "material_category"
	case ui.materialQuoteTab:
		return "material_quote"
	case ui.materialQuoteEditorTab:
		return "material_quote_editor"
	case ui.imageAssetTab:
		return "image_assets"
	case ui.inventoryTab:
		return "inventory"
	case ui.inboundTab:
		return "inbound"
	case ui.inboundEditorTab:
		return "inbound_editor"
	case ui.outboundTab:
		return "outbound"
	case ui.outboundEditorTab:
		return "outbound_editor"
	case ui.fastOutboundTab:
		return "fast_outbound"
	case ui.outboundReportTab:
		return "outbound_report"
	case ui.businessTraceTab:
		return "business_trace"
	case ui.customerFinanceTab:
		return "customer_finance"
	case ui.partnerTab:
		return "partner"
	case ui.partnerEditorTab:
		return "partner_editor"
	case ui.warehouseTab:
		return "warehouse"
	case ui.warehouseEditorTab:
		return "warehouse_editor"
	case ui.adminTab:
		return "admin"
	case ui.profileTab:
		return "profile"
	case ui.systemTab:
		return "system"
	default:
		return ""
	}
}

func stringIndex(values []string, target string) int {
	for index, value := range values {
		if value == target {
			return index
		}
	}
	return -1
}

func (ui *mainUI) initializePage(key string) {
	if ui.tabs == nil || ui.initializedPages[key] {
		return
	}
	page := ui.tabForKey(key)
	if page == nil || ui.tabs.Pages().Index(page) < 0 {
		return
	}
	ui.initializedPages[key] = true
	ui.registerPageLayouts(key)
	switch key {
	case "customer_acceptance":
		ui.initializeCustomerDocuments(ui.acceptanceDocuments)
	case "customer_invoice":
		ui.initializeCustomerDocuments(ui.invoiceDocuments)
	case "dashboard":
		ui.initializeDashboardPage()
	case "global_lookup":
		ui.initializeGlobalLookupPage()
	case "operations":
		ui.refreshOperationCenter()
	case "documents":
		ui.initializeDocumentCenterPage()
	case "material":
		if ui.materialTab == nil || ui.materialName == nil {
			return
		}
		ui.materialGeneration++
		ui.applyMaterialCategoryOptions()
		ui.materialName.KeyDown().Attach(func(key walk.Key) {
			if key == walk.KeyReturn {
				ui.materialPage = 1
				ui.loadMaterials()
			}
		})
		ui.updateMaterialActionButtons()
		ui.loadMaterials()
	case "material_quote":
		ui.initializeMaterialQuotePage()
	case "image_assets":
		ui.initializeImageAssetPage()
	case "inventory":
		if ui.inventoryTab == nil || ui.inventoryName == nil {
			return
		}
		ui.inventoryGeneration++
		ui.applyWarehouseOptions()
		ui.inventoryName.KeyDown().Attach(func(key walk.Key) {
			if key == walk.KeyReturn {
				ui.inventoryPage = 1
				ui.loadInventory()
			}
		})
		ui.loadInventory()
	case "inbound":
		if ui.inboundTab == nil || ui.inboundSearch == nil {
			return
		}
		ui.inboundGeneration++
		ui.applySupplierOptions()
		ui.applyCustomerOptions()
		ui.inboundSearch.KeyDown().Attach(func(key walk.Key) {
			if key == walk.KeyReturn {
				ui.inboundPage = 1
				ui.loadInbound()
			}
		})
		ui.loadInbound()
	case "outbound":
		ui.initializeOutboundPage()
	case "outbound_report":
		ui.initializeOutboundReportPage()
	case "partner":
		ui.initializePartnerPage()
	case "warehouse":
		ui.initializeWarehousePage()
	case "admin":
		ui.initializeAdminPage()
	case "profile":
		// Profile data belongs to the authenticated session and is rendered read-only.
	}
}

func (ui *mainUI) releasePage(key string) {
	if key == "customer_acceptance" || key == "customer_invoice" {
		kind := strings.TrimPrefix(key, "customer_")
		s := ui.documentState(kind)
		if s != nil {
			s.closed.Store(true)
			if s.cancel != nil {
				s.cancel()
			}
		}
		if kind == "acceptance" {
			ui.acceptanceDocuments = nil
		} else {
			ui.invoiceDocuments = nil
		}
	}
	delete(ui.initializedPages, key)
	switch key {
	case "dashboard":
		ui.releaseDashboardPage()
	case "global_lookup":
		ui.releaseGlobalLookupPage()
	case "operations":
		ui.operationTab = nil
		ui.operations = newOperationCenterUI()
	case "documents":
		ui.releaseDocumentCenterPage()
	case "material":
		ui.materialGeneration++
		if ui.materialCancel != nil {
			ui.materialCancel()
		}
		ui.materialTab = nil
		ui.materialCategory = nil
		ui.materialName = nil
		ui.materialModel = nil
		ui.materialSpecification = nil
		ui.materialMaterial = nil
		ui.materialSurfaceTreatment = nil
		ui.materialStrengthGrade = nil
		ui.materialTable = nil
		ui.materialInfo = nil
		ui.materialQuery = nil
		ui.materialReset = nil
		ui.materialAdd = nil
		ui.materialEdit = nil
		ui.materialCategoryManage = nil
		ui.materialPrev = nil
		ui.materialNext = nil
		ui.materialSize = nil
		ui.materialRows = nil
		ui.materialPage = 1
		ui.materialTotal = 0
	case "material_quote":
		ui.releaseMaterialQuotePage()
	case "image_assets":
		ui.releaseImageAssetPage()
	case "inventory":
		ui.inventoryGeneration++
		if ui.inventoryCancel != nil {
			ui.inventoryCancel()
		}
		if ui.inventoryExportCancel != nil {
			ui.inventoryExportCancel()
		}
		ui.inventoryExportGeneration++
		ui.inventoryExportBusy = false
		ui.inventoryTab = nil
		ui.inventoryMode = nil
		ui.inventoryType = nil
		ui.inventoryName = nil
		ui.inventoryModel = nil
		ui.inventoryWarehouse = nil
		ui.inventoryZone = nil
		ui.inventoryRack = nil
		ui.inventoryBin = nil
		ui.inventoryTable = nil
		ui.inventoryInfo = nil
		ui.inventoryQuery = nil
		ui.inventoryReset = nil
		ui.inventoryPrev = nil
		ui.inventoryNext = nil
		ui.inventorySize = nil
		ui.inventoryTrace = nil
		ui.inventoryExport = nil
		ui.inventoryExportStop = nil
		ui.inventoryZoneNodes = nil
		ui.inventoryRackNodes = nil
		ui.inventoryBinNodes = nil
		ui.inventoryPage = 1
		ui.inventoryTotal = 0
		ui.inventoryRows = nil
	case "inbound":
		ui.inboundGeneration++
		if ui.inboundCancel != nil {
			ui.inboundCancel()
		}
		if ui.inboundExportCancel != nil {
			ui.inboundExportCancel()
		}
		ui.inboundExportGeneration++
		ui.inboundExportBusy = false
		ui.inboundTab = nil
		ui.inboundSearch = nil
		ui.inboundStatus = nil
		ui.inboundType = nil
		ui.inboundSupplier = nil
		ui.inboundCustomer = nil
		ui.inboundTable = nil
		ui.inboundInfo = nil
		ui.inboundQuery = nil
		ui.inboundReset = nil
		ui.inboundPrev = nil
		ui.inboundNext = nil
		ui.inboundAdd = nil
		ui.inboundEdit = nil
		ui.inboundCheck = nil
		ui.inboundDelete = nil
		ui.inboundReceive = nil
		ui.inboundExport = nil
		ui.inboundExportStop = nil
		ui.inboundActionHint = nil
		ui.inboundSize = nil
		ui.inboundPage = 1
		ui.inboundTotal = 0
		ui.inboundRows = nil
	case "outbound":
		ui.releaseOutboundPage()
	case "outbound_report":
		ui.releaseOutboundReportPage()
	case "partner":
		ui.releasePartnerPage()
	case "warehouse":
		ui.releaseWarehousePage()
	case "admin":
		ui.releaseAdminPage()
	case "profile":
		if ui.profileAvatarCancel != nil {
			ui.profileAvatarCancel()
		}
		ui.profileTab = nil
		ui.profileAvatar = nil
		ui.profileAvatarStatus = nil
		ui.profileAvatarPreview = nil
		ui.profileAvatarChange = nil
		ui.profileAvatarBusy = false
		ui.profileAvatarCancelable = false
	}
}

func (ui *mainUI) applyMaterialCategoryOptions() {
	if ui.materialCategory == nil || !ui.categoryReady {
		return
	}
	label := "全部分类"
	if ui.categoryFailed {
		label = "分类加载失败"
	}
	_ = ui.materialCategory.SetModel(optionLabels(label, ui.materialCategoryOptions))
	ui.materialCategory.SetCurrentIndex(0)
}

func (ui *mainUI) applyWarehouseOptions() {
	if ui.inventoryWarehouse == nil || !ui.warehouseReady {
		return
	}
	label := "全部仓库"
	if ui.warehouseFailed {
		label = "仓库加载失败"
	}
	_ = ui.inventoryWarehouse.SetModel(nodeLabels(label, ui.inventoryWarehouseNodes))
	ui.inventoryWarehouse.SetCurrentIndex(0)
	ui.updateInventoryZones()
}

func (ui *mainUI) applySupplierOptions() {
	if ui.inboundSupplier == nil || !ui.supplierReady {
		return
	}
	label := "全部供应商"
	if ui.supplierFailed {
		label = "供应商加载失败"
	}
	_ = ui.inboundSupplier.SetModel(optionLabels(label, ui.inboundSupplierOptions))
	ui.inboundSupplier.SetCurrentIndex(0)
}

func (ui *mainUI) applyCustomerOptions() {
	if ui.inboundCustomer == nil || !ui.customerReady {
		return
	}
	label := "全部客户"
	if ui.customerFailed {
		label = "客户加载失败"
	}
	_ = ui.inboundCustomer.SetModel(optionLabels(label, ui.inboundCustomerOptions))
	ui.inboundCustomer.SetCurrentIndex(0)
}
