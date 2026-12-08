package ui

import (
	"context"
	"fmt"
	"strings"

	"github.com/lxn/walk"
	. "github.com/lxn/walk/declarative"

	"zhengshi-wms-windowsapp/internal/api"
	"zhengshi-wms-windowsapp/internal/config"
)

func (ui *mainUI) materialPageWidget() TabPage {
	return TabPage{
		AssignTo: &ui.materialTab,
		Title:    closableTabTitle("物料中心"),
		Layout:   VBox{Margins: Margins{Left: 14, Top: 14, Right: 14, Bottom: 12}, Spacing: 10},
		Children: []Widget{
			Label{Text: "物料中心", Font: Font{Family: "Microsoft YaHei UI", PointSize: 15, Bold: true}},
			Label{Text: "查询和维护物料资料；价格变更继续通过现有报价与核价流程完成。", TextColor: secondaryTextColor()},
			GroupBox{
				Title:  "筛选条件",
				Layout: Grid{Columns: 8, Margins: Margins{Left: 14, Top: 12, Right: 14, Bottom: 14}, Spacing: 8},
				Children: []Widget{
					Label{Text: "物料分类"},
					ComboBox{AssignTo: &ui.materialCategory, Model: []string{"全部分类（正在加载）"}, CurrentIndex: 0, MinSize: Size{Width: 180, Height: 28}, Accessibility: Accessibility{Name: "物料分类筛选"}},
					Label{Text: "物料名称"},
					LineEdit{AssignTo: &ui.materialName, MinSize: Size{Width: 180, Height: 28}, Accessibility: Accessibility{Name: "物料名称筛选"}},
					Label{Text: "型号"},
					LineEdit{AssignTo: &ui.materialModel, MinSize: Size{Width: 180, Height: 28}, Accessibility: Accessibility{Name: "物料型号筛选"}},
					Label{Text: "规格"},
					LineEdit{AssignTo: &ui.materialSpecification, MinSize: Size{Width: 180, Height: 28}, Accessibility: Accessibility{Name: "物料规格筛选"}},
					Label{Text: "材质"},
					LineEdit{AssignTo: &ui.materialMaterial, MinSize: Size{Width: 180, Height: 28}, Accessibility: Accessibility{Name: "物料材质筛选"}},
					Label{Text: "表面处理"},
					LineEdit{AssignTo: &ui.materialSurfaceTreatment, MinSize: Size{Width: 180, Height: 28}, Accessibility: Accessibility{Name: "物料表面处理筛选"}},
					Label{Text: "强度等级"},
					LineEdit{AssignTo: &ui.materialStrengthGrade, MinSize: Size{Width: 180, Height: 28}, Accessibility: Accessibility{Name: "物料强度等级筛选"}},
					HSpacer{ColumnSpan: 2},
					Composite{
						ColumnSpan: 8,
						Layout:     HBox{Spacing: 8},
						Children: []Widget{
							HSpacer{},
							PushButton{AssignTo: &ui.materialReset, Text: "重置", MinSize: Size{Width: 88, Height: 30}, OnClicked: ui.resetMaterialFilters},
							PushButton{AssignTo: &ui.materialQuery, Text: "查询", MinSize: Size{Width: 96, Height: 30}, OnClicked: func() {
								ui.materialPage = 1
								ui.loadMaterials()
							}},
						},
					},
				},
			},
			Label{
				Text:          "提示：双击物料行，或选中后按 Enter，查看图纸与物料信息。",
				TextColor:     secondaryTextColor(),
				Accessibility: Accessibility{Name: "物料详情操作提示"},
			},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				PushButton{AssignTo: &ui.materialAdd, Text: "新增物料", Visible: hasButton(ui.session.Perms.Buttons, "material:material:add"), MinSize: Size{Width: 92, Height: 30}, OnClicked: ui.newMaterial},
				PushButton{AssignTo: &ui.materialEdit, Text: "编辑当前物料", Visible: hasButton(ui.session.Perms.Buttons, "material:material:edit"), Enabled: false, MinSize: Size{Width: 112, Height: 30}, OnClicked: ui.editSelectedMaterial},
				PushButton{AssignTo: &ui.materialCategoryManage, Text: "物料分类", Visible: hasMenuPath(ui.session.Perms.Menus, "/material/category") && hasButton(ui.session.Perms.Buttons, "material:category:list"), MinSize: Size{Width: 92, Height: 30}, OnClicked: ui.openMaterialCategoryPage},
				HSpacer{},
				Label{Text: "不提供物料、分类和价格删除。", TextColor: secondaryTextColor()},
			}},
			TableView{
				AssignTo:              &ui.materialTable,
				AlternatingRowBG:      true,
				ColumnsOrderable:      true,
				StretchFactor:         1,
				ToolTipText:           "双击物料行，或选中后按 Enter，查看图纸与物料信息",
				Accessibility:         Accessibility{Name: "物料查询结果表格", Description: "包含图纸状态；激活当前行可查看详情"},
				OnCurrentIndexChanged: ui.updateMaterialActionButtons,
				OnItemActivated:       ui.showMaterialDetail,
				Columns: []TableViewColumn{
					{Title: "分类", DataMember: "Category", Width: 100},
					{Title: "名称", DataMember: "Name", Width: 190},
					{Title: "型号", DataMember: "Model", Width: 130},
					{Title: "图纸", DataMember: "HasDrawing", Width: 56, Alignment: AlignCenter},
					{Title: "材质", DataMember: "Material", Width: 100},
					{Title: "规格", DataMember: "Specification", Width: 140},
					{Title: "表面处理", DataMember: "Surface", Width: 100},
					{Title: "强度", DataMember: "Strength", Width: 90},
					{Title: "安全库存", DataMember: "SafeQuantity", Width: 100},
				},
			},
			Composite{
				Layout: HBox{},
				Children: []Widget{
					Label{AssignTo: &ui.materialInfo, Text: "尚未加载"},
					HSpacer{},
					Label{Text: "每页"},
					ComboBox{AssignTo: &ui.materialSize, Model: pageSizeLabels, CurrentIndex: ui.initialPageSizeIndex("material", len(pageSizeLabels)), MinSize: Size{Width: 92}, OnCurrentIndexChanged: func() {
						if ui.window != nil && ui.materialSize != nil && ui.materialSize.CurrentIndex() >= 0 {
							ui.materialPage = 1
							ui.loadMaterials()
						}
					}},
					PushButton{AssignTo: &ui.materialPrev, Text: "上一页", OnClicked: func() {
						if ui.materialPage > 1 {
							ui.materialPage--
							ui.loadMaterials()
						}
					}},
					PushButton{AssignTo: &ui.materialNext, Text: "下一页", OnClicked: func() { ui.materialPage++; ui.loadMaterials() }},
					PushButton{Text: "跳转页", Accessibility: Accessibility{Name: "跳转到指定物料结果页"}, OnClicked: func() {
						if page, ok := promptPageNumber(ui.window, ui.materialPage, ui.materialTotal, selectedPageSize(ui.materialSize)); ok {
							ui.materialPage = page
							ui.loadMaterials()
						}
					}},
				},
			},
		},
	}
}

func (ui *mainUI) resetMaterialFilters() {
	ui.materialCategory.SetCurrentIndex(0)
	ui.materialName.SetText("")
	ui.materialModel.SetText("")
	ui.materialSpecification.SetText("")
	ui.materialMaterial.SetText("")
	ui.materialSurfaceTreatment.SetText("")
	ui.materialStrengthGrade.SetText("")
	ui.materialPage = 1
	ui.loadMaterials()
}

func (ui *mainUI) showMaterialDetail() {
	if ui.materialTable == nil {
		return
	}
	index := ui.materialTable.CurrentIndex()
	if index < 0 || index >= len(ui.materialRows) {
		return
	}
	ShowMaterialDetail(ui.window, ui.session.Client, config.ImageBaseURL(), ui.materialRows[index].Detail)
}

func (ui *mainUI) inventoryPageWidget() TabPage {
	types := []string{"全部类型", "采购入库", "外协入库", "生产入库", "退货入库"}
	modes := []string{"当前库存", "库存批次历史"}
	return TabPage{
		AssignTo: &ui.inventoryTab,
		Title:    closableTabTitle("库存查询"),
		Layout:   VBox{Margins: Margins{Left: 14, Top: 14, Right: 14, Bottom: 12}, Spacing: 10},
		Children: []Widget{
			Label{Text: "库存查询", Font: Font{Family: "Microsoft YaHei UI", PointSize: 15, Bold: true}},
			Label{Text: "可切换当前库存与库存批次历史；后者展示已有库存批次，不表示独立库存流水。", TextColor: secondaryTextColor()},
			GroupBox{
				Title:  "筛选条件",
				Layout: Grid{Columns: 8, Margins: Margins{Left: 14, Top: 12, Right: 14, Bottom: 14}, Spacing: 8},
				Children: []Widget{
					Label{Text: "库存视图"},
					ComboBox{AssignTo: &ui.inventoryMode, Model: modes, CurrentIndex: ui.initialWorkspaceFilterIndex("inventory_mode", len(modes)), MinSize: Size{Width: 135, Height: 28}, Accessibility: Accessibility{Name: "库存视图筛选"}},
					Label{Text: "入库类型"},
					ComboBox{AssignTo: &ui.inventoryType, Model: types, CurrentIndex: ui.initialWorkspaceFilterIndex("inventory_type", len(types)), MinSize: Size{Width: 135, Height: 28}, Accessibility: Accessibility{Name: "库存入库类型筛选"}},
					Label{Text: "物料名称"},
					LineEdit{AssignTo: &ui.inventoryName, MinSize: Size{Width: 155, Height: 28}, Accessibility: Accessibility{Name: "库存物料名称筛选"}},
					Label{Text: "物料型号"},
					LineEdit{AssignTo: &ui.inventoryModel, MinSize: Size{Width: 145, Height: 28}, Accessibility: Accessibility{Name: "库存物料型号筛选"}},
					Label{Text: "仓库"},
					ComboBox{
						AssignTo:     &ui.inventoryWarehouse,
						Model:        []string{"全部仓库（正在加载）"},
						CurrentIndex: 0,
						MinSize:      Size{Width: 155, Height: 28},
						OnCurrentIndexChanged: func() {
							ui.updateInventoryZones()
						},
					},
					Label{Text: "库区"},
					ComboBox{
						AssignTo:     &ui.inventoryZone,
						Model:        []string{"全部库区"},
						CurrentIndex: 0,
						MinSize:      Size{Width: 155, Height: 28},
						OnCurrentIndexChanged: func() {
							ui.updateInventoryRacks()
						},
					},
					Label{Text: "货架"},
					ComboBox{
						AssignTo:     &ui.inventoryRack,
						Model:        []string{"全部货架"},
						CurrentIndex: 0,
						MinSize:      Size{Width: 145, Height: 28},
						OnCurrentIndexChanged: func() {
							ui.updateInventoryBins()
						},
					},
					Label{Text: "货位"},
					ComboBox{AssignTo: &ui.inventoryBin, Model: []string{"全部货位"}, CurrentIndex: 0, MinSize: Size{Width: 145, Height: 28}},
					Composite{
						ColumnSpan: 8,
						Layout:     HBox{Spacing: 8},
						Children: []Widget{
							HSpacer{},
							PushButton{AssignTo: &ui.inventoryReset, Text: "重置", MinSize: Size{Width: 78, Height: 30}, OnClicked: ui.resetInventoryFilters},
							PushButton{AssignTo: &ui.inventoryQuery, Text: "查询", MinSize: Size{Width: 84, Height: 30}, OnClicked: func() {
								ui.inventoryPage = 1
								ui.loadInventory()
							}},
						},
					},
				},
			},
			TableView{
				AssignTo:              &ui.inventoryTable,
				AlternatingRowBG:      true,
				ColumnsOrderable:      true,
				StretchFactor:         1,
				OnCurrentIndexChanged: ui.updateInventoryTraceButton,
				OnItemActivated:       ui.showSelectedInventorySource,
				Columns: []TableViewColumn{
					{Title: "类型", DataMember: "Type", Width: 90},
					{Title: "入库单", DataMember: "ReceiptCode", Width: 125},
					{Title: "批次入库", DataMember: "ReceiveCode", Width: 135},
					{Title: "仓库", DataMember: "Warehouse", Width: 100},
					{Title: "库位", DataMember: "Location", Width: 150},
					{Title: "物料", DataMember: "Name", Width: 210},
					{Title: "型号", DataMember: "Model", Width: 110},
					{Title: "库存", DataMember: "Quantity", Width: 90},
					{Title: "可用", DataMember: "Available", Width: 90},
					{Title: "锁定", DataMember: "Locked", Width: 90},
					{Title: "冻结", DataMember: "Frozen", Width: 90},
				},
			},
			Composite{
				Layout: HBox{},
				Children: []Widget{
					Label{AssignTo: &ui.inventoryInfo, Text: "尚未加载"},
					HSpacer{},
					PushButton{
						AssignTo: &ui.inventoryTrace, Text: "追溯入库来源", Enabled: false,
						MinSize: Size{Width: 108, Height: 30}, Accessibility: Accessibility{Name: "查看选中库存的来源入库单和批次"},
						OnClicked: ui.showSelectedInventorySource,
					},
					PushButton{
						AssignTo: &ui.inventoryExport, Text: "导出当前筛选", MinSize: Size{Width: 108, Height: 30},
						Accessibility: Accessibility{Name: "导出当前库存筛选的全部结果到 Excel"}, OnClicked: ui.exportInventoryQuery,
					},
					PushButton{
						AssignTo: &ui.inventoryExportStop, Text: "取消导出", Enabled: false, MinSize: Size{Width: 88, Height: 30},
						Accessibility: Accessibility{Name: "取消当前库存导出并清理未完成文件"}, OnClicked: ui.cancelInventoryExport,
					},
					Label{Text: "每页"},
					ComboBox{AssignTo: &ui.inventorySize, Model: pageSizeLabels, CurrentIndex: ui.initialPageSizeIndex("inventory", len(pageSizeLabels)), MinSize: Size{Width: 92}, OnCurrentIndexChanged: func() {
						if ui.window != nil && ui.inventorySize != nil && ui.inventorySize.CurrentIndex() >= 0 {
							ui.inventoryPage = 1
							ui.loadInventory()
						}
					}},
					PushButton{AssignTo: &ui.inventoryPrev, Text: "上一页", OnClicked: func() {
						if ui.inventoryPage > 1 {
							ui.inventoryPage--
							ui.loadInventory()
						}
					}},
					PushButton{AssignTo: &ui.inventoryNext, Text: "下一页", OnClicked: func() { ui.inventoryPage++; ui.loadInventory() }},
					PushButton{Text: "跳转页", Accessibility: Accessibility{Name: "跳转到指定库存结果页"}, OnClicked: func() {
						if page, ok := promptPageNumber(ui.window, ui.inventoryPage, ui.inventoryTotal, selectedPageSize(ui.inventorySize)); ok {
							ui.inventoryPage = page
							ui.loadInventory()
						}
					}},
				},
			},
		},
	}
}

func (ui *mainUI) resetInventoryFilters() {
	ui.inventoryMode.SetCurrentIndex(0)
	ui.inventoryType.SetCurrentIndex(0)
	ui.inventoryName.SetText("")
	ui.inventoryModel.SetText("")
	ui.inventoryWarehouse.SetCurrentIndex(0)
	ui.updateInventoryZones()
	ui.inventoryPage = 1
	ui.loadInventory()
}

func (ui *mainUI) loadMaterials() {
	if ui.materialCancel != nil {
		ui.materialCancel()
	}
	ctx, cancel := context.WithCancel(context.Background())
	ui.materialCancel = cancel
	page := ui.materialPage
	size := selectedPageSize(ui.materialSize)
	generation := ui.materialGeneration
	filters := api.MaterialFilters{
		CategoryID:       selectedOptionID(ui.materialCategory, ui.materialCategoryOptions),
		Name:             ui.materialName.Text(),
		Model:            ui.materialModel.Text(),
		Specification:    ui.materialSpecification.Text(),
		Material:         ui.materialMaterial.Text(),
		SurfaceTreatment: ui.materialSurfaceTreatment.Text(),
		StrengthGrade:    ui.materialStrengthGrade.Text(),
	}
	ui.materialInfo.SetText("正在加载线上物料数据……")
	ui.materialPrev.SetEnabled(false)
	ui.materialNext.SetEnabled(false)
	ui.materialQuery.SetEnabled(false)
	ui.materialReset.SetEnabled(false)
	guardedGo(func() {
		result, err := ui.session.Client.Materials(ctx, page, size, filters)
		if ctx.Err() != nil {
			return
		}
		ui.window.Synchronize(func() {
			if generation != ui.materialGeneration || ui.materialTable == nil {
				return
			}
			ui.materialQuery.SetEnabled(true)
			ui.materialReset.SetEnabled(true)
			if err != nil {
				ui.materialInfo.SetText(requestFailureText(err))
				return
			}
			rows := make([]materialRow, 0, len(result.List))
			for _, item := range result.List {
				rows = append(rows, materialRow{
					Category: item.CategoryName, Name: item.Name, Model: item.Model,
					HasDrawing: materialDrawingStatus(item),
					Material:   item.Material, Specification: item.Specification,
					Surface: item.SurfaceTreatment, Strength: item.StrengthGrade,
					SafeQuantity: fmt.Sprintf("%g %s", item.Quantity, item.Unit), Detail: item,
				})
			}
			ui.materialRows = rows
			if modelErr := ui.materialTable.SetModel(ui.materialRows); modelErr != nil {
				ui.materialRows = nil
				ui.materialInfo.SetText("表格数据错误：" + modelErr.Error())
				return
			}
			ui.materialTotal = result.Total
			ui.materialInfo.SetText(fmt.Sprintf("第 %d 页 | 本页 %d 条 | 共 %d 条", page, len(rows), result.Total))
			ui.materialPrev.SetEnabled(page > 1)
			ui.materialNext.SetEnabled(int64(page*size) < result.Total)
		})
	})
}

func (ui *mainUI) loadInventory() {
	if ui.inventoryCancel != nil {
		ui.inventoryCancel()
	}
	ctx, cancel := context.WithCancel(context.Background())
	ui.inventoryCancel = cancel
	page := ui.inventoryPage
	size := selectedPageSize(ui.inventorySize)
	generation := ui.inventoryGeneration
	filters := api.InventoryFilters{
		MaterialName:    ui.inventoryName.Text(),
		MaterialModel:   ui.inventoryModel.Text(),
		WarehouseID:     selectedNodeID(ui.inventoryWarehouse, ui.inventoryWarehouseNodes),
		WarehouseZoneID: selectedNodeID(ui.inventoryZone, ui.inventoryZoneNodes),
		WarehouseRackID: selectedNodeID(ui.inventoryRack, ui.inventoryRackNodes),
		WarehouseBinID:  selectedNodeID(ui.inventoryBin, ui.inventoryBinNodes),
	}
	if ui.inventoryType.CurrentIndex() > 0 {
		filters.Type = ui.inventoryType.Text()
	}
	ui.inventoryInfo.SetText("正在加载线上库存数据……")
	ui.inventoryPrev.SetEnabled(false)
	ui.inventoryNext.SetEnabled(false)
	ui.inventoryQuery.SetEnabled(false)
	ui.inventoryReset.SetEnabled(false)
	ui.inventoryRows = nil
	ui.updateInventoryTraceButton()
	if ui.inventoryExport != nil {
		ui.inventoryExport.SetEnabled(false)
	}
	historyMode := ui.inventoryMode != nil && ui.inventoryMode.CurrentIndex() == 1
	guardedGo(func() {
		var result api.InventoryPage
		var err error
		if historyMode {
			result, err = ui.session.Client.InventoryHistory(ctx, page, size, filters)
		} else {
			result, err = ui.session.Client.Inventory(ctx, page, size, filters)
		}
		if ctx.Err() != nil {
			return
		}
		ui.window.Synchronize(func() {
			if generation != ui.inventoryGeneration || ui.inventoryTable == nil {
				return
			}
			ui.inventoryQuery.SetEnabled(true)
			ui.inventoryReset.SetEnabled(true)
			if ui.inventoryExport != nil {
				ui.inventoryExport.SetEnabled(!ui.inventoryExportBusy)
			}
			if err != nil {
				ui.inventoryInfo.SetText(requestFailureText(err))
				return
			}
			rows := make([]inventoryRow, 0, len(result.List))
			for _, item := range result.List {
				location := fmt.Sprintf("%s / %s / %s", item.WarehouseZoneName, item.WarehouseRackName, item.WarehouseBinName)
				rows = append(rows, inventoryRow{
					Type: item.Type, ReceiptCode: item.ReceiptCode, ReceiveCode: item.ReceiveCode,
					Warehouse: item.WarehouseName, Location: location,
					Name: item.Name, Model: item.Model,
					Quantity:  fmt.Sprintf("%g %s", item.Quantity, item.Unit),
					Available: fmt.Sprintf("%g", item.AvailableQuantity),
					Locked:    fmt.Sprintf("%g", item.LockedQuantity),
					Frozen:    fmt.Sprintf("%g", item.FrozenQuantity),
					Detail:    item,
				})
			}
			if modelErr := ui.inventoryTable.SetModel(rows); modelErr != nil {
				ui.inventoryInfo.SetText("表格数据错误：" + modelErr.Error())
				return
			}
			ui.inventoryTotal = result.Total
			ui.inventoryRows = rows
			ui.updateInventoryTraceButton()
			modeLabel := "当前库存"
			if historyMode {
				modeLabel = "库存批次历史"
			}
			ui.inventoryInfo.SetText(fmt.Sprintf("%s | 第 %d 页 | 本页 %d 条 | 共 %d 条 | 可用合计 %g",
				modeLabel, page, len(rows), result.Total, result.Quantity))
			ui.inventoryPrev.SetEnabled(page > 1)
			ui.inventoryNext.SetEnabled(int64(page*size) < result.Total)
		})
	})
}

func (ui *mainUI) loadFilterOptions() {
	loadCategories := ui.materialCategory != nil && (!ui.categoryReady || ui.categoryFailed) && !ui.categoryLoading
	loadWarehouses := ui.inventoryWarehouse != nil && (!ui.warehouseReady || ui.warehouseFailed) && !ui.warehouseLoading
	loadSuppliers := ui.inboundSupplier != nil && (!ui.supplierReady || ui.supplierFailed) && !ui.supplierLoading
	loadCustomers := ui.inboundCustomer != nil && (!ui.customerReady || ui.customerFailed) && !ui.customerLoading
	if !loadCategories && !loadWarehouses && !loadSuppliers && !loadCustomers {
		return
	}
	ui.categoryLoading = ui.categoryLoading || loadCategories
	ui.warehouseLoading = ui.warehouseLoading || loadWarehouses
	ui.supplierLoading = ui.supplierLoading || loadSuppliers
	ui.customerLoading = ui.customerLoading || loadCustomers
	guardedGo(func() {
		var (
			categories  []api.MaterialCategory
			warehouses  []api.WarehouseNode
			suppliers   []api.Supplier
			customers   []api.Customer
			errorLabels []string
			categoryOK  = !loadCategories
			warehouseOK = !loadWarehouses
			supplierOK  = !loadSuppliers
			customerOK  = !loadCustomers
		)

		if loadCategories {
			var err error
			categories, err = ui.session.Client.MaterialCategories(context.Background())
			categoryOK = err == nil
			if err != nil {
				errorLabels = append(errorLabels, "物料分类")
			}
		}
		if loadWarehouses {
			var err error
			warehouses, err = ui.session.Client.WarehouseTree(context.Background())
			warehouseOK = err == nil
			if err != nil {
				errorLabels = append(errorLabels, "仓库位置")
			}
		}
		if loadSuppliers {
			var err error
			suppliers, err = ui.session.Client.Suppliers(context.Background())
			supplierOK = err == nil
			if err != nil {
				errorLabels = append(errorLabels, "供应商")
			}
		}
		if loadCustomers {
			var err error
			customers, err = ui.session.Client.Customers(context.Background())
			customerOK = err == nil
			if err != nil {
				errorLabels = append(errorLabels, "客户")
			}
		}

		ui.window.Synchronize(func() {
			if loadCategories {
				ui.categoryLoading = false
				ui.categoryReady = true
				ui.categoryFailed = !categoryOK
				if categoryOK {
					ui.materialCategoryOptions = flattenCategoryOptions(categories, "")
				}
				ui.applyMaterialCategoryOptions()
			}
			if loadWarehouses {
				ui.warehouseLoading = false
				ui.warehouseReady = true
				ui.warehouseFailed = !warehouseOK
				if warehouseOK {
					ui.inventoryWarehouseNodes = warehouses
				}
				ui.applyWarehouseOptions()
			}
			if loadSuppliers {
				ui.supplierLoading = false
				ui.supplierReady = true
				ui.supplierFailed = !supplierOK
				if supplierOK {
					ui.inboundSupplierOptions = make([]selectOption, 0, len(suppliers))
					for _, supplier := range suppliers {
						optionLabel := supplier.Name
						if supplier.Code != "" {
							optionLabel += " · " + supplier.Code
						}
						ui.inboundSupplierOptions = append(ui.inboundSupplierOptions, selectOption{ID: supplier.ID, Label: optionLabel})
					}
				}
				ui.applySupplierOptions()
			}
			if loadCustomers {
				ui.customerLoading = false
				ui.customerReady = true
				ui.customerFailed = !customerOK
				if customerOK {
					ui.inboundCustomerOptions = make([]selectOption, 0, len(customers))
					for _, customer := range customers {
						ui.inboundCustomerOptions = append(ui.inboundCustomerOptions, selectOption{
							ID: customer.ID, Label: businessOptionLabel(customer.Name, customer.Code),
						})
					}
				}
				ui.applyCustomerOptions()
			}
			if len(errorLabels) == 0 {
				ui.status.SetText(fmt.Sprintf("已连接线上 API · 当前页面筛选选项已就绪 · v%s", clientVersion))
				ui.status.SetTextColor(successTextColor())
			} else {
				ui.status.SetText("已连接线上 API · 以下筛选选项加载失败，可在当前页刷新重试：" + strings.Join(errorLabels, "、"))
				ui.status.SetTextColor(warningTextColor())
			}
		})
	})
}

func flattenCategoryOptions(categories []api.MaterialCategory, parent string) []selectOption {
	result := make([]selectOption, 0)
	for _, category := range categories {
		label := category.Name
		if parent != "" {
			label = parent + " / " + category.Name
		}
		result = append(result, selectOption{ID: category.ID, Label: label})
		result = append(result, flattenCategoryOptions(category.Children, label)...)
	}
	return result
}

func optionLabels(allLabel string, options []selectOption) []string {
	labels := make([]string, 1, len(options)+1)
	labels[0] = allLabel
	for _, option := range options {
		labels = append(labels, option.Label)
	}
	return labels
}

func nodeLabels(allLabel string, nodes []api.WarehouseNode) []string {
	labels := make([]string, 1, len(nodes)+1)
	labels[0] = allLabel
	for _, node := range nodes {
		labels = append(labels, node.Name)
	}
	return labels
}

func selectedOptionID(combo *walk.ComboBox, options []selectOption) string {
	if combo == nil {
		return ""
	}
	index := combo.CurrentIndex() - 1
	if index < 0 || index >= len(options) {
		return ""
	}
	return options[index].ID
}

func selectedNodeID(combo *walk.ComboBox, nodes []api.WarehouseNode) string {
	if combo == nil {
		return ""
	}
	index := combo.CurrentIndex() - 1
	if index < 0 || index >= len(nodes) {
		return ""
	}
	return nodes[index].ID
}

func selectedNodeChildren(combo *walk.ComboBox, nodes []api.WarehouseNode) []api.WarehouseNode {
	if combo == nil {
		return nil
	}
	index := combo.CurrentIndex() - 1
	if index < 0 || index >= len(nodes) {
		return nil
	}
	return nodes[index].Children
}

func selectedPageSize(combo *walk.ComboBox) int {
	if combo == nil {
		return 20
	}
	index := combo.CurrentIndex()
	if index < 0 || index >= len(pageSizes) {
		return 20
	}
	return pageSizes[index]
}

func (ui *mainUI) updateInventoryZones() {
	if ui.inventoryZone == nil {
		return
	}
	ui.inventoryZoneNodes = selectedNodeChildren(ui.inventoryWarehouse, ui.inventoryWarehouseNodes)
	_ = ui.inventoryZone.SetModel(nodeLabels("全部库区", ui.inventoryZoneNodes))
	ui.inventoryZone.SetCurrentIndex(0)
	ui.updateInventoryRacks()
}

func (ui *mainUI) updateInventoryRacks() {
	if ui.inventoryRack == nil {
		return
	}
	ui.inventoryRackNodes = selectedNodeChildren(ui.inventoryZone, ui.inventoryZoneNodes)
	_ = ui.inventoryRack.SetModel(nodeLabels("全部货架", ui.inventoryRackNodes))
	ui.inventoryRack.SetCurrentIndex(0)
	ui.updateInventoryBins()
}

func (ui *mainUI) updateInventoryBins() {
	if ui.inventoryBin == nil {
		return
	}
	ui.inventoryBinNodes = selectedNodeChildren(ui.inventoryRack, ui.inventoryRackNodes)
	_ = ui.inventoryBin.SetModel(nodeLabels("全部货位", ui.inventoryBinNodes))
	ui.inventoryBin.SetCurrentIndex(0)
}
