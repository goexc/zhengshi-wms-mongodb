package ui

import (
	"context"
	"fmt"

	"github.com/lxn/walk"
	. "github.com/lxn/walk/declarative"

	"zhengshi-wms-windowsapp/internal/api"
)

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

type inventoryListState struct {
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

func (ui *mainUI) loadInventory() {
	if ui.inventoryName == nil || ui.inventoryTable == nil {
		return
	}
	if ui.inventoryCancel != nil {
		ui.inventoryCancel()
	}
	ctx, cancel := context.WithCancel(context.Background())
	ui.inventoryCancel = cancel
	page := ui.inventoryPage
	size := selectedPageSize(ui.inventorySize)
	ui.inventoryGeneration++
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
