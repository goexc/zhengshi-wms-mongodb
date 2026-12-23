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

type inboundQueueSpec struct {
	Label          string
	FinanceStatus  string
	PendingFinance int
}

var inboundQueues = []inboundQueueSpec{
	{Label: "待财务核价", FinanceStatus: "pending_review", PendingFinance: 1},
	{Label: "已核验入账", FinanceStatus: "approved"},
	{Label: "全部单据"},
}

var inboundQueueLabels = []string{"待财务核价", "已核验入账", "全部单据"}
var inboundTypes = []string{"全部类型", "采购入库", "外协入库", "退货入库", "生产入库"}
var inboundNewTypes = []string{"采购入库", "外协入库", "退货入库"}

func inboundQueueIndexByLabel(label string) int {
	for i, q := range inboundQueues {
		if q.Label == label {
			return i
		}
	}
	return -1
}

type inboundRow struct {
	Code          string
	Type          string
	FinanceStatus string
	BusinessName  string
	ReceiveDate   string
	MaterialInfo  string
	Amount        string
	LockInfo      string
	Remark        string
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
	inboundApprove          *walk.PushButton
	inboundRevise           *walk.PushButton
	inboundLock             *walk.PushButton
	inboundDelete           *walk.PushButton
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
	showPrice := canViewInboundPrice(ui.session.Perms.Buttons)
	columns := []TableViewColumn{
		{Title: "入库单号", DataMember: "Code", Width: 155},
		{Title: "类型", DataMember: "Type", Width: 88},
		{Title: "核验状态", DataMember: "FinanceStatus", Width: 100},
		{Title: "供应商/客户", DataMember: "BusinessName", Width: 155},
		{Title: "入库日期", DataMember: "ReceiveDate", Width: 100},
		{Title: "物料/数量", DataMember: "MaterialInfo", Width: 125},
	}
	if showPrice {
		columns = append(columns, TableViewColumn{Title: "物料金额", DataMember: "Amount", Width: 98})
	}
	columns = append(columns,
		TableViewColumn{Title: "锁定", DataMember: "LockInfo", Width: 90},
		TableViewColumn{Title: "备注", DataMember: "Remark", Width: 170},
	)

	return TabPage{
		AssignTo: &ui.inboundTab,
		Title:    closableTabTitle("入库工作台"),
		Layout:   VBox{Margins: Margins{Left: 14, Top: 14, Right: 14, Bottom: 12}, Spacing: 10},
		Children: []Widget{
			Label{Text: "入库工作台（精简闭环）", Font: Font{Family: "Microsoft YaHei UI", PointSize: 15, Bold: true}},
			Label{Text: "仓管无价一步入库 → 财务核价入账（采购/外协自动记供应商应付，退货冲减客户应收）；付款请在供应商流水中手工记录。", TextColor: secondaryTextColor()},
			GroupBox{
				Title:  "队列与筛选",
				Layout: Grid{Columns: 8, Margins: Margins{Left: 14, Top: 12, Right: 14, Bottom: 14}, Spacing: 8},
				Children: []Widget{
					Label{Text: "入库单号"},
					LineEdit{AssignTo: &ui.inboundSearch, MinSize: Size{Width: 180, Height: 28}, CueBanner: "单号关键字", Accessibility: Accessibility{Name: "入库单号筛选"}},
					Label{Text: "工作队列"},
					ComboBox{AssignTo: &ui.inboundStatus, Model: inboundQueueLabels, CurrentIndex: ui.initialWorkspaceFilterIndex("inbound_status", len(inboundQueueLabels)), MinSize: Size{Width: 130, Height: 28}, Accessibility: Accessibility{Name: "入库队列筛选"}},
					Label{Text: "类型"},
					ComboBox{AssignTo: &ui.inboundType, Model: inboundTypes, CurrentIndex: ui.initialWorkspaceFilterIndex("inbound_type", len(inboundTypes)), MinSize: Size{Width: 130, Height: 28}, Accessibility: Accessibility{Name: "入库类型筛选"}},
					Label{Text: "供应商"},
					ComboBox{AssignTo: &ui.inboundSupplier, Model: []string{"全部供应商（正在加载）"}, CurrentIndex: 0, MinSize: Size{Width: 190, Height: 28}, Accessibility: Accessibility{Name: "入库供应商筛选"}},
					Label{Text: "客户"},
					ComboBox{
						AssignTo: &ui.inboundCustomer, Model: []string{"全部客户（正在加载）"}, CurrentIndex: 0,
						MinSize: Size{Width: 190, Height: 28}, ToolTipText: "退货入库按客户筛选", Accessibility: Accessibility{Name: "入库客户筛选"},
					},
					HSpacer{ColumnSpan: 6},
					Composite{
						ColumnSpan: 8,
						Layout:     HBox{Spacing: 8},
						Children: []Widget{
							HSpacer{},
							PushButton{AssignTo: &ui.inboundReset, Text: "重置", MinSize: Size{Width: 88, Height: 30}, OnClicked: ui.resetInboundFilters},
							PushButton{AssignTo: &ui.inboundQuery, Text: "查询", MinSize: Size{Width: 96, Height: 30}, OnClicked: func() {
								ui.inboundPage = 1
								ui.loadInbound()
							}},
						},
					},
				},
			},
			TableView{
				AssignTo:              &ui.inboundTable,
				AlternatingRowBG:      true,
				ColumnsOrderable:      true,
				StretchFactor:         1,
				Accessibility:         Accessibility{Name: "入库单列表"},
				Columns:               columns,
				OnCurrentIndexChanged: ui.updateInboundActionButtons,
				OnItemActivated:       ui.showInboundDetail,
			},
			Label{
				AssignTo: &ui.inboundActionHint, Text: "选择一张入库单后，可按权限与核验状态执行操作。",
				TextColor: secondaryTextColor(),
			},
			Composite{Layout: VBox{Spacing: 6}, Children: []Widget{
				Composite{Layout: HBox{Spacing: 6}, Children: []Widget{
					Label{Text: "当前单据操作", Font: Font{Bold: true}},
					PushButton{AssignTo: &ui.inboundAdd, Text: "一步入库", Enabled: hasButton(ui.session.Perms.Buttons, "inbound:receipt:add"), OnClicked: ui.newInboundReceipt},
					PushButton{AssignTo: &ui.inboundEdit, Text: "修改", Enabled: false, OnClicked: ui.editSelectedInbound},
					PushButton{AssignTo: &ui.inboundApprove, Text: "核价入账", Enabled: false, OnClicked: ui.approveSelectedInbound},
					PushButton{AssignTo: &ui.inboundRevise, Text: "调价", Enabled: false, OnClicked: ui.reviseSelectedInbound},
					PushButton{AssignTo: &ui.inboundLock, Text: "锁定/解锁", Enabled: false, OnClicked: ui.lockSelectedInbound},
					PushButton{Text: "详情/附件", OnClicked: ui.showInboundDetail},
					PushButton{AssignTo: &ui.inboundDelete, Text: "删除", Enabled: false, OnClicked: ui.deleteSelectedInbound},
					HSpacer{},
					PushButton{AssignTo: &ui.inboundExport, Text: "导出当前筛选", MinSize: Size{Width: 108, Height: 30}, OnClicked: ui.exportInboundQuery},
					PushButton{AssignTo: &ui.inboundExportStop, Text: "取消导出", Enabled: false, MinSize: Size{Width: 88, Height: 30}, OnClicked: ui.cancelInboundExport},
				}},
				Composite{Layout: HBox{Spacing: 6}, Children: []Widget{
					Label{AssignTo: &ui.inboundInfo, Text: "尚未加载"},
					HSpacer{},
					Label{Text: "每页"},
					ComboBox{AssignTo: &ui.inboundSize, Model: pageSizeLabels, CurrentIndex: ui.initialPageSizeIndex("inbound", len(pageSizeLabels)), MinSize: Size{Width: 92}, OnCurrentIndexChanged: func() {
						if ui.window != nil && ui.inboundSize != nil && ui.inboundSize.CurrentIndex() >= 0 {
							ui.inboundPage = 1
							ui.loadInbound()
						}
					}},
					PushButton{AssignTo: &ui.inboundPrev, Text: "上一页", OnClicked: func() {
						if ui.inboundPage > 1 {
							ui.inboundPage--
							ui.loadInbound()
						}
					}},
					PushButton{AssignTo: &ui.inboundNext, Text: "下一页", OnClicked: func() { ui.inboundPage++; ui.loadInbound() }},
					PushButton{Text: "跳转页", OnClicked: func() {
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

func (ui *mainUI) currentInboundFilters() api.InboundFilters {
	filters := api.InboundFilters{Code: ui.inboundSearch.Text()}
	if idx := ui.inboundStatus.CurrentIndex(); idx >= 0 && idx < len(inboundQueues) {
		q := inboundQueues[idx]
		filters.FinanceStatus = q.FinanceStatus
		filters.PendingFinance = q.PendingFinance
	}
	if ui.inboundType.CurrentIndex() > 0 {
		filters.Type = ui.inboundType.Text()
	}
	filters.SupplierID = selectedOptionID(ui.inboundSupplier, ui.inboundSupplierOptions)
	filters.CustomerID = selectedOptionID(ui.inboundCustomer, ui.inboundCustomerOptions)
	return filters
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
	filters := ui.currentInboundFilters()
	showPrice := canViewInboundPrice(ui.session.Perms.Buttons)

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
				qty := 0.0
				for _, material := range receipt.Materials {
					q := material.Quantity
					if q <= 0 {
						q = material.ActualQuantity
					}
					if q <= 0 {
						q = material.EstimatedQuantity
					}
					qty += q
				}
				business := receipt.SupplierName
				if business == "" {
					business = receipt.CustomerName
				}
				recDate := ""
				if receipt.ReceivingDate > 0 {
					recDate = time.Unix(receipt.ReceivingDate, 0).Format("2006-01-02")
				}
				finLabel := "已核验"
				if receipt.FinanceStatus == "pending_review" {
					finLabel = "待核价"
					if strings.TrimSpace(receipt.RejectReason) != "" {
						finLabel = "退回待改"
					}
				}
				amtText := ""
				if showPrice {
					if receipt.FinanceStatus == "pending_review" {
						amtText = "待核价"
					} else {
						amtText = fmt.Sprintf("%.2f", receipt.TotalAmount)
					}
				}
				lockText := "未锁"
				if len(receipt.LockFlags) > 0 {
					lockText = strings.Join(receipt.LockFlags, "/")
				}
				rows = append(rows, inboundRow{
					Code:          receipt.Code,
					Type:          receipt.Type,
					FinanceStatus: finLabel,
					BusinessName:  business,
					ReceiveDate:   recDate,
					MaterialInfo:  fmt.Sprintf("%d项 · 共%g", len(receipt.Materials), qty),
					Amount:        amtText,
					LockInfo:      lockText,
					Remark:        receipt.Remark,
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
	ShowInboundDetailWithPrice(ui.window, ui.session.Client, config.ImageBaseURL(), receipt, canViewInboundPrice(ui.session.Perms.Buttons))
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
