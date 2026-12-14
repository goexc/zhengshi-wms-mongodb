package ui

import (
	"context"
	"fmt"
	"strings"
	"time"

	"github.com/lxn/walk"
	. "github.com/lxn/walk/declarative"

	"zhengshi-wms-windowsapp/internal/api"
	"zhengshi-wms-windowsapp/internal/config"
)

var inboundStatuses = []string{"全部状态", "待审核", "审核不通过", "审核通过", "未发货", "在途", "部分入库", "作废", "入库完成"}
var inboundTypes = []string{"全部类型", "采购入库", "外协入库", "生产入库", "退货入库"}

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

type inboundListState struct {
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
}

func (ui *mainUI) inboundPageWidget() TabPage {
	return TabPage{
		AssignTo: &ui.inboundTab,
		Title:    closableTabTitle("入库工作台"),
		Layout:   VBox{Margins: Margins{Left: 14, Top: 14, Right: 14, Bottom: 12}, Spacing: 10},
		Children: []Widget{
			Label{Text: "入库工作台", Font: Font{Family: "Microsoft YaHei UI", PointSize: 15, Bold: true}},
			Label{Text: "按 Web 端单据筛选条件查询，选中入库单后可查看详情、收货记录或执行批次收货。", TextColor: secondaryTextColor()},
			GroupBox{
				Title:  "筛选条件",
				Layout: Grid{Columns: 8, Margins: Margins{Left: 14, Top: 12, Right: 14, Bottom: 14}, Spacing: 8},
				Children: []Widget{
					Label{Text: "入库单号"},
					LineEdit{AssignTo: &ui.inboundSearch, MinSize: Size{Width: 180, Height: 28}, ToolTipText: "现有接口按完整单号查询", Accessibility: Accessibility{Name: "入库单号筛选"}},
					Label{Text: "状态"},
					ComboBox{AssignTo: &ui.inboundStatus, Model: inboundStatuses, CurrentIndex: ui.initialWorkspaceFilterIndex("inbound_status", len(inboundStatuses)), MinSize: Size{Width: 130, Height: 28}, Accessibility: Accessibility{Name: "入库状态筛选"}},
					Label{Text: "类型"},
					ComboBox{AssignTo: &ui.inboundType, Model: inboundTypes, CurrentIndex: ui.initialWorkspaceFilterIndex("inbound_type", len(inboundTypes)), MinSize: Size{Width: 130, Height: 28}, Accessibility: Accessibility{Name: "入库类型筛选"}},
					Label{Text: "供应商"},
					ComboBox{AssignTo: &ui.inboundSupplier, Model: []string{"全部供应商（正在加载）"}, CurrentIndex: 0, MinSize: Size{Width: 190, Height: 28}, Accessibility: Accessibility{Name: "入库供应商筛选"}},
					Label{Text: "客户"},
					ComboBox{
						AssignTo: &ui.inboundCustomer, Model: []string{"全部客户（正在加载）"}, CurrentIndex: 0,
						MinSize: Size{Width: 190, Height: 28}, ToolTipText: "退货入库按客户筛选；全部类型时也可单独使用", Accessibility: Accessibility{Name: "入库客户筛选"},
					},
					HSpacer{ColumnSpan: 6},
					Composite{
						ColumnSpan: 8,
						Layout:     HBox{Spacing: 8},
						Children: []Widget{
							HSpacer{},
							PushButton{AssignTo: &ui.inboundReset, Text: "重置", MinSize: Size{Width: 88, Height: 30}, Accessibility: Accessibility{Name: "重置入库筛选条件"}, OnClicked: ui.resetInboundFilters},
							PushButton{AssignTo: &ui.inboundQuery, Text: "查询", MinSize: Size{Width: 96, Height: 30}, Accessibility: Accessibility{Name: "查询入库单"}, OnClicked: func() {
								ui.inboundPage = 1
								ui.loadInbound()
							}},
						},
					},
				},
			},
			TableView{
				AssignTo:         &ui.inboundTable,
				AlternatingRowBG: true,
				ColumnsOrderable: true,
				StretchFactor:    1,
				Accessibility:    Accessibility{Name: "入库单查询结果表格", Description: "选择后可查看详情或执行有权限的入库操作"},
				Columns: []TableViewColumn{
					{Title: "入库单号", DataMember: "Code", Width: 145},
					{Title: "类型", DataMember: "Type", Width: 90},
					{Title: "状态", DataMember: "Status", Width: 90},
					{Title: "供应商/客户", DataMember: "BusinessName", Width: 150},
					{Title: "计划日期", DataMember: "PlanDate", Width: 100},
					{Title: "物料进度", DataMember: "MaterialInfo", Width: 150},
					{Title: "金额", DataMember: "Amount", Width: 90},
					{Title: "备注", DataMember: "Remark", Width: 180},
				},
				OnCurrentIndexChanged: ui.updateInboundActionButtons,
				OnItemActivated:       ui.showInboundDetail,
			},
			Label{
				AssignTo: &ui.inboundActionHint, Text: "选择一张入库单后，可按权限和当前状态执行操作。",
				TextColor: secondaryTextColor(), Accessibility: Accessibility{Name: "入库单操作提示"},
			},
			Composite{Layout: VBox{Spacing: 6}, Children: []Widget{
				Composite{Layout: HBox{Spacing: 6}, Children: []Widget{
					Label{Text: "当前单据操作", Font: Font{Bold: true}},
					PushButton{AssignTo: &ui.inboundAdd, Text: "新建", Enabled: hasButton(ui.session.Perms.Buttons, "inbound:receipt:add"), Accessibility: Accessibility{Name: "新建入库单"}, OnClicked: ui.newInboundReceipt},
					PushButton{AssignTo: &ui.inboundEdit, Text: "编辑", Enabled: false, Accessibility: Accessibility{Name: "编辑选中的入库单"}, OnClicked: ui.editSelectedInbound},
					PushButton{AssignTo: &ui.inboundCheck, Text: "审核", Enabled: false, Accessibility: Accessibility{Name: "审核选中的入库单"}, OnClicked: ui.checkSelectedInbound},
					PushButton{AssignTo: &ui.inboundDelete, Text: "删除", Enabled: false, Accessibility: Accessibility{Name: "删除选中的入库单"}, OnClicked: ui.deleteSelectedInbound},
					PushButton{Text: "详情/收货记录", Accessibility: Accessibility{Name: "查看选中入库单详情和收货记录"}, OnClicked: ui.showInboundDetail},
					PushButton{AssignTo: &ui.inboundReceive, Text: "批次收货", Enabled: false, Accessibility: Accessibility{Name: "对选中的入库单执行批次收货"}, OnClicked: ui.receiveSelectedInbound},
					HSpacer{},
					PushButton{
						AssignTo: &ui.inboundExport, Text: "导出当前筛选", MinSize: Size{Width: 108, Height: 30},
						Accessibility: Accessibility{Name: "导出当前入库筛选的全部结果到 Excel"}, OnClicked: ui.exportInboundQuery,
					},
					PushButton{
						AssignTo: &ui.inboundExportStop, Text: "取消导出", Enabled: false, MinSize: Size{Width: 88, Height: 30},
						Accessibility: Accessibility{Name: "取消当前入库导出并清理未完成文件"}, OnClicked: ui.cancelInboundExport,
					},
				}},
				Composite{Layout: HBox{Spacing: 6}, Children: []Widget{
					Label{AssignTo: &ui.inboundInfo, Text: "尚未加载", Accessibility: Accessibility{Name: "入库查询分页状态"}},
					HSpacer{},
					Label{Text: "每页"},
					ComboBox{AssignTo: &ui.inboundSize, Model: pageSizeLabels, CurrentIndex: ui.initialPageSizeIndex("inbound", len(pageSizeLabels)), MinSize: Size{Width: 92}, Accessibility: Accessibility{Name: "入库结果每页数量"}, OnCurrentIndexChanged: func() {
						if ui.window != nil && ui.inboundSize != nil && ui.inboundSize.CurrentIndex() >= 0 {
							ui.inboundPage = 1
							ui.loadInbound()
						}
					}},
					PushButton{AssignTo: &ui.inboundPrev, Text: "上一页", Accessibility: Accessibility{Name: "上一页入库结果"}, OnClicked: func() {
						if ui.inboundPage > 1 {
							ui.inboundPage--
							ui.loadInbound()
						}
					}},
					PushButton{AssignTo: &ui.inboundNext, Text: "下一页", Accessibility: Accessibility{Name: "下一页入库结果"}, OnClicked: func() { ui.inboundPage++; ui.loadInbound() }},
					PushButton{Text: "跳转页", Accessibility: Accessibility{Name: "跳转到指定入库结果页"}, OnClicked: func() {
						if page, ok := promptPageNumber(ui.window, ui.inboundPage, ui.inboundTotal, selectedPageSize(ui.inboundSize)); ok {
							ui.inboundPage = page
							ui.loadInbound()
						}
					}},
				}},
			}},
		},
	}
}

func hasButton(buttons []api.Button, permission string) bool {
	for _, button := range buttons {
		if button.Perms == permission {
			return true
		}
	}
	return false
}

func (ui *mainUI) selectedInbound() (api.InboundReceipt, bool) {
	index := ui.inboundTable.CurrentIndex()
	if index < 0 || index >= len(ui.inboundRows) {
		walk.MsgBox(ui.window, "请选择入库单", "请先在列表中选择一张入库单。", walk.MsgBoxIconInformation)
		return api.InboundReceipt{}, false
	}
	return ui.inboundRows[index], true
}

func (ui *mainUI) loadInbound() {
	if ui.inboundSearch == nil || ui.inboundTable == nil {
		return
	}
	if ui.inboundCancel != nil {
		ui.inboundCancel()
	}
	ctx, cancel := context.WithCancel(context.Background())
	ui.inboundCancel = cancel
	page := ui.inboundPage
	size := selectedPageSize(ui.inboundSize)
	ui.inboundGeneration++
	generation := ui.inboundGeneration
	filters := api.InboundFilters{Code: ui.inboundSearch.Text()}
	if ui.inboundStatus.CurrentIndex() > 0 {
		filters.Status = ui.inboundStatus.Text()
	}
	if ui.inboundType.CurrentIndex() > 0 {
		filters.Type = ui.inboundType.Text()
	}
	filters.SupplierID = selectedOptionID(ui.inboundSupplier, ui.inboundSupplierOptions)
	filters.CustomerID = selectedOptionID(ui.inboundCustomer, ui.inboundCustomerOptions)
	ui.inboundInfo.SetText("正在加载线上入库单……")
	ui.inboundPrev.SetEnabled(false)
	ui.inboundNext.SetEnabled(false)
	ui.inboundQuery.SetEnabled(false)
	ui.inboundReset.SetEnabled(false)
	if ui.inboundExport != nil {
		ui.inboundExport.SetEnabled(false)
	}
	ui.setInboundOperationBusy(true)
	guardedGo(func() {
		result, err := ui.session.Client.InboundReceipts(ctx, page, size, filters)
		if ctx.Err() != nil {
			return
		}
		ui.window.Synchronize(func() {
			if generation != ui.inboundGeneration || ui.inboundTable == nil {
				return
			}
			ui.setInboundOperationBusy(false)
			ui.inboundQuery.SetEnabled(true)
			ui.inboundReset.SetEnabled(true)
			if ui.inboundExport != nil {
				ui.inboundExport.SetEnabled(!ui.inboundExportBusy)
			}
			if err != nil {
				ui.inboundInfo.SetText(requestFailureText(err))
				return
			}
			rows := make([]inboundRow, 0, len(result.List))
			for _, receipt := range result.List {
				estimated, actual := 0.0, 0.0
				for _, material := range receipt.Materials {
					estimated += material.EstimatedQuantity
					actual += material.ActualQuantity
				}
				business := receipt.SupplierName
				if business == "" {
					business = receipt.CustomerName
				}
				planDate := ""
				if receipt.ReceivingDate > 0 {
					planDate = time.Unix(receipt.ReceivingDate, 0).Format("2006-01-02")
				}
				rows = append(rows, inboundRow{
					Code: receipt.Code, Type: receipt.Type, Status: receipt.Status,
					BusinessName: business, PlanDate: planDate,
					MaterialInfo: fmt.Sprintf("%g / %g", actual, estimated),
					Amount:       fmt.Sprintf("%.2f", receipt.TotalAmount), Remark: receipt.Remark,
				})
			}
			if modelErr := ui.inboundTable.SetModel(rows); modelErr != nil {
				ui.inboundInfo.SetText("表格数据错误：" + modelErr.Error())
				return
			}
			ui.inboundRows = result.List
			ui.inboundTotal = result.Total
			ui.updateInboundActionButtons()
			ui.inboundInfo.SetText(fmt.Sprintf("第 %d 页 | 本页 %d 条 | 共 %d 条", page, len(rows), result.Total))
			ui.inboundPrev.SetEnabled(page > 1)
			ui.inboundNext.SetEnabled(int64(page*size) < result.Total)
		})
	})
}

func (ui *mainUI) resetInboundFilters() {
	ui.inboundSearch.SetText("")
	ui.inboundStatus.SetCurrentIndex(0)
	ui.inboundType.SetCurrentIndex(0)
	ui.inboundSupplier.SetCurrentIndex(0)
	ui.inboundCustomer.SetCurrentIndex(0)
	ui.inboundPage = 1
	ui.loadInbound()
}

func (ui *mainUI) showInboundDetail() {
	receipt, ok := ui.selectedInbound()
	if !ok {
		return
	}
	ShowInboundDetail(ui.window, ui.session.Client, config.ImageBaseURL(), receipt)
}

func (ui *mainUI) receiveSelectedInbound() {
	receipt, ok := ui.selectedInbound()
	if !ok {
		return
	}
	if !canReceiveInbound(receipt.Status) {
		walk.MsgBox(ui.window, "当前状态不可收货", fmt.Sprintf("入库单状态为“%s”，服务端不会允许批次收货。", receipt.Status), walk.MsgBoxIconWarning)
		return
	}
	if ReceiveInbound(ui.window, ui.session.Client, receipt) {
		ui.loadInbound()
	}
}

func hasMenu(menus []api.Menu, namePart, pathPart string) bool {
	for _, menu := range menus {
		if strings.Contains(menu.Name, namePart) || strings.Contains(menu.Path, pathPart) {
			return true
		}
		if hasMenu(menu.Children, namePart, pathPart) {
			return true
		}
	}
	return false
}

func hasMenuPath(menus []api.Menu, path string) bool {
	path = normalizeMenuPath(path)
	for _, menu := range menus {
		if normalizeMenuPath(menu.Path) == path || hasMenuPath(menu.Children, path) {
			return true
		}
	}
	return false
}

func hasAnyMenuPath(menus []api.Menu, paths ...string) bool {
	for _, path := range paths {
		if hasMenuPath(menus, path) {
			return true
		}
	}
	return false
}

func normalizeMenuPath(path string) string {
	path = strings.TrimSpace(path)
	if len(path) > 1 {
		path = strings.TrimRight(path, "/")
	}
	return strings.ToLower(path)
}
