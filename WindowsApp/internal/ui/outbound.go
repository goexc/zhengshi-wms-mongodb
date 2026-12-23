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

type outboundStage struct {
	Label          string
	Status         string
	PendingFinance int
}

var outboundStages = []outboundStage{
	{Label: "待签收（已出库）", Status: "已出库"},
	{Label: "待核价", Status: "已签收", PendingFinance: 1},
	{Label: "已签收", Status: "已签收"},
	{Label: "全部队列", Status: ""},
}

var outboundPageSizeLabels = []string{"10 条/页", "20 条/页", "50 条/页"}

type outboundRow struct {
	Code      string
	Type      string
	Status    string
	Progress  string
	Business  string
	Amount    string
	Departure string
	Receipt   string
	Remark    string
}

type outboundMaterialRow struct {
	Index         string
	Name          string
	Model         string
	Specification string
	Quantity      string
	Price         string
}

type outboundUI struct {
	splitter    *walk.Splitter
	search      *walk.LineEdit
	model       *walk.LineEdit
	chooseModel *walk.PushButton
	stage       *walk.ComboBox
	orderType   *walk.ComboBox
	customer    *walk.ComboBox
	startDate   *walk.LineEdit
	endDate     *walk.LineEdit
	table       *walk.TableView
	materials   *walk.TableView
	info        *walk.Label
	actionHint  *walk.Label
	query       *walk.PushButton
	reset       *walk.PushButton
	prev        *walk.PushButton
	next        *walk.PushButton
	pageSize    *walk.ComboBox
	add         *walk.PushButton
	editOrder   *walk.PushButton
	printSlip   *walk.PushButton
	qrCode      *walk.PushButton
	fast        *walk.PushButton
	delete      *walk.PushButton
	export      *walk.PushButton
	exportStop  *walk.PushButton
	detail      *walk.PushButton
	attachments *walk.PushButton
	receipt     *walk.PushButton
	approve     *walk.PushButton
	revise      *walk.PushButton

	page               int
	total              int64
	rows               []api.OutboundOrder
	selectedOrderCode  string
	selectedMaterials  []api.OutboundMaterial
	customerOptions    []selectOption
	generation         int
	materialGeneration int
	exportGeneration   int
	cancel             context.CancelFunc
	exportCancel       context.CancelFunc
	materialCancel     context.CancelFunc
	operationBusy      bool
	exportBusy         bool
}

func newOutboundUI() *outboundUI {
	return &outboundUI{page: 1}
}

func outboundStageLabels() []string {
	labels := make([]string, len(outboundStages))
	for index, stage := range outboundStages {
		labels[index] = stage.Label
	}
	return labels
}

func canViewOutboundPrice(buttons []api.Button) bool {
	return hasButton(buttons, "outbound:price:view") ||
		hasButton(buttons, "outbound:order:finance_approve") ||
		hasButton(buttons, "outbound:order:revise") ||
		hasButton(buttons, "outbound:order:fast")
}

func canDispatchOutboundButton(buttons []api.Button) bool {
	return hasButton(buttons, "outbound:order:dispatch") ||
		hasButton(buttons, "outbound:order:add") ||
		hasButton(buttons, "outbound:order:list")
}

func canReceiptOutboundButton(buttons []api.Button) bool {
	return hasButton(buttons, "outbound:order:receipt") ||
		hasButton(buttons, "outbound:order:dispatch")
}

// 未最终签收（已出库）的单据允许仓管及发货人员随时修正
func canEditUnsignedOutboundButton(buttons []api.Button) bool {
	return canDispatchOutboundButton(buttons) || canReceiptOutboundButton(buttons)
}

func canFinanceApproveButton(buttons []api.Button) bool {
	return hasButton(buttons, "outbound:order:finance_approve") ||
		hasButton(buttons, "outbound:order:revise") ||
		hasButton(buttons, "outbound:price:view")
}

func (ui *mainUI) outboundPageWidget() TabPage {
	if ui.outbound == nil {
		ui.outbound = newOutboundUI()
	}
	state := ui.outbound
	types := []string{"全部类型", "销售出库", "样品出库", "赠品出库"}
	showPrice := canViewOutboundPrice(ui.session.Perms.Buttons)
	orderCols := []TableViewColumn{
		{Title: "送货单号", DataMember: "Code", Width: 165},
		{Title: "类型", DataMember: "Type", Width: 85},
		{Title: "状态", DataMember: "Status", Width: 75},
		{Title: "核验/变更进度", DataMember: "Progress", Width: 145},
		{Title: "客户", DataMember: "Business", Width: 200},
	}
	if showPrice {
		orderCols = append(orderCols, TableViewColumn{Title: "金额", DataMember: "Amount", Width: 90})
	}
	orderCols = append(orderCols,
		TableViewColumn{Title: "出库时间", DataMember: "Departure", Width: 125},
		TableViewColumn{Title: "签收时间", DataMember: "Receipt", Width: 125},
		TableViewColumn{Title: "备注", DataMember: "Remark", Width: 160},
	)

	matCols := []TableViewColumn{
		{Title: "序号", DataMember: "Index", Width: 50},
		{Title: "型号", DataMember: "Model", Width: 140},
		{Title: "物料", DataMember: "Name", Width: 200},
		{Title: "规格", DataMember: "Specification", Width: 150},
		{Title: "数量", DataMember: "Quantity", Width: 100},
	}
	if showPrice {
		matCols = append(matCols, TableViewColumn{Title: "单价", DataMember: "Price", Width: 90})
	}

	return TabPage{
		AssignTo: &ui.outboundTab,
		Title:    closableTabTitle("出库执行"),
		Layout:   VBox{Margins: Margins{Left: 14, Top: 14, Right: 14, Bottom: 12}, Spacing: 8},
		Children: []Widget{
			Label{Text: "出库执行（极速开单 → 三端签收 → 财务核价）", Font: Font{Family: "Microsoft YaHei UI", PointSize: 15, Bold: true}},
			Label{
				Text:      "仓库点【极速开单】打印无价带码送货单；交付后在任意端【确认签收】；财务在【待核价】队列完成核价入账。",
				TextColor: secondaryTextColor(),
			},
			GroupBox{
				Title:  "筛选条件",
				Layout: Grid{Columns: 8, Margins: Margins{Left: 14, Top: 10, Right: 14, Bottom: 12}, Spacing: 8},
				Children: []Widget{
					Label{Text: "送货单号"},
					LineEdit{AssignTo: &state.search, MinSize: Size{Width: 160, Height: 28}, CueBanner: "扫码或输入单号"},
					Label{Text: "物料型号"},
					Composite{
						Layout: HBox{Spacing: 4},
						Children: []Widget{
							LineEdit{AssignTo: &state.model, ReadOnly: true, MinSize: Size{Width: 105, Height: 28}, CueBanner: "全部型号"},
							PushButton{AssignTo: &state.chooseModel, Text: "选择", MinSize: Size{Width: 50, Height: 28}, OnClicked: ui.selectOutboundFilterModel},
						},
					},
					Label{Text: "工作队列"},
					ComboBox{
						AssignTo: &state.stage, Model: outboundStageLabels(),
						CurrentIndex: ui.initialWorkspaceFilterIndex("outbound_stage", len(outboundStages)),
						MinSize:      Size{Width: 135, Height: 28},
						OnCurrentIndexChanged: func() {
							if ui.window != nil && state.stage != nil {
								state.page = 1
								ui.loadOutbound()
							}
						},
					},
					Label{Text: "出库类型"},
					ComboBox{AssignTo: &state.orderType, Model: types, CurrentIndex: 0, MinSize: Size{Width: 115, Height: 28}},
					Label{Text: "客户"},
					ComboBox{AssignTo: &state.customer, Model: []string{"全部客户"}, CurrentIndex: 0, MinSize: Size{Width: 160, Height: 28}},
					Label{Text: "签收起始"},
					LineEdit{AssignTo: &state.startDate, CueBanner: "YYYY-MM-DD", MinSize: Size{Width: 110, Height: 28}},
					Label{Text: "签收截止"},
					LineEdit{AssignTo: &state.endDate, CueBanner: "YYYY-MM-DD", MinSize: Size{Width: 110, Height: 28}},
					Composite{
						ColumnSpan: 2,
						Layout:     HBox{Spacing: 6},
						Children: []Widget{
							PushButton{AssignTo: &state.query, Text: "查询", MinSize: Size{Width: 70, Height: 28}, OnClicked: func() { state.page = 1; ui.loadOutbound() }},
							PushButton{AssignTo: &state.reset, Text: "重置", MinSize: Size{Width: 70, Height: 28}, OnClicked: ui.resetOutboundFilters},
						},
					},
				},
			},
			VSplitter{
				AssignTo:      &state.splitter,
				StretchFactor: 1,
				Children: []Widget{
					TableView{
						AssignTo:              &state.table,
						Model:                 []outboundRow{},
						AlternatingRowBG:      true,
						ColumnsOrderable:      true,
						StretchFactor:         3,
						OnCurrentIndexChanged: ui.outboundSelectionChanged,
						Columns:               orderCols,
					},
					Composite{
						StretchFactor: 2,
						Layout:        VBox{Margins: Margins{Left: 0, Top: 8, Right: 0, Bottom: 0}, Spacing: 6},
						Children: []Widget{
							Label{Text: "订单物料", Font: Font{Bold: true}},
							TableView{
								AssignTo:         &state.materials,
								Model:            []outboundMaterialRow{},
								AlternatingRowBG: true,
								StretchFactor:    1,
								Columns:          matCols,
							},
						},
					},
				},
			},
			Label{AssignTo: &state.actionHint, Text: "请选择一张出库单。", TextColor: secondaryTextColor()},
			Composite{
				Layout: VBox{Spacing: 6},
				Children: []Widget{
					Composite{Layout: HBox{Spacing: 6}, Children: []Widget{
						PushButton{
							AssignTo: &state.add, Text: "极速开单",
							Visible:   canDispatchOutboundButton(ui.session.Perms.Buttons),
							MinSize:   Size{Width: 92, Height: 30},
							OnClicked: ui.newOutboundOrder,
						},
						PushButton{
							AssignTo: &state.editOrder, Text: "修改单据", Enabled: false,
							Visible:   canEditUnsignedOutboundButton(ui.session.Perms.Buttons),
							MinSize:   Size{Width: 82, Height: 30},
							OnClicked: ui.editSelectedDispatchOutbound,
						},
						PushButton{
							AssignTo: &state.printSlip, Text: "打印 A5 送货单", Enabled: false,
							MinSize:   Size{Width: 112, Height: 30},
							OnClicked: ui.printSelectedDeliverySlip,
						},
						PushButton{
							AssignTo: &state.qrCode, Text: "单号二维码", Enabled: false,
							MinSize:   Size{Width: 90, Height: 30},
							OnClicked: ui.showSelectedOutboundQRCode,
						},
						PushButton{
							AssignTo: &state.receipt, Text: "确认签收", Enabled: false,
							Visible:   canReceiptOutboundButton(ui.session.Perms.Buttons),
							MinSize:   Size{Width: 88, Height: 30},
							OnClicked: ui.receiptSelectedOutbound,
						},
						PushButton{
							AssignTo: &state.approve, Text: "核价入账", Enabled: false,
							Visible:   canFinanceApproveButton(ui.session.Perms.Buttons),
							MinSize:   Size{Width: 88, Height: 30},
							OnClicked: ui.financeApproveSelectedOutbound,
						},
						PushButton{
							AssignTo: &state.revise, Text: "调价", Enabled: false,
							Visible:   canFinanceApproveButton(ui.session.Perms.Buttons),
							MinSize:   Size{Width: 68, Height: 30},
							OnClicked: ui.reviseSelectedOutbound,
						},
						PushButton{
							AssignTo: &state.fast, Text: "极速签收",
							Visible:     showPrice,
							MinSize:     Size{Width: 88, Height: 30},
							ToolTipText: "过渡期手写纸单补录：一步直达已签收并记应收",
							OnClicked:   ui.openFastOutbound,
						},
						PushButton{
							AssignTo: &state.attachments, Text: "查看回单", Enabled: false,
							MinSize:   Size{Width: 88, Height: 30},
							OnClicked: ui.showSelectedOutboundAttachments,
						},
						PushButton{
							AssignTo: &state.detail, Text: "详情", Enabled: false,
							MinSize:   Size{Width: 64, Height: 30},
							OnClicked: ui.showSelectedOutboundDetail,
						},
						PushButton{
							AssignTo: &state.delete, Text: "删除", Enabled: false,
							Visible:   hasButton(ui.session.Perms.Buttons, "outbound:order:delete"),
							MinSize:   Size{Width: 64, Height: 30},
							OnClicked: ui.deleteSelectedOutbound,
						},
						PushButton{
							AssignTo: &state.export, Text: "导出", MinSize: Size{Width: 64, Height: 30},
							OnClicked: ui.exportOutboundQuery,
						},
						PushButton{
							AssignTo: &state.exportStop, Text: "停止导出", Enabled: false, MinSize: Size{Width: 80, Height: 30},
							OnClicked: ui.cancelOutboundExport,
						},
						HSpacer{},
					}},
					Composite{Layout: HBox{Spacing: 6}, Children: []Widget{
						Label{AssignTo: &state.info, Text: "尚未加载"},
						HSpacer{},
						Label{Text: "每页"},
						ComboBox{
							AssignTo: &state.pageSize, Model: outboundPageSizeLabels,
							CurrentIndex: ui.initialPageSizeIndex("outbound", len(outboundPageSizeLabels)),
							MinSize:      Size{Width: 92},
							OnCurrentIndexChanged: func() {
								if ui.window != nil && state.pageSize != nil && state.pageSize.CurrentIndex() >= 0 {
									state.page = 1
									ui.loadOutbound()
								}
							},
						},
						PushButton{AssignTo: &state.prev, Text: "上一页", OnClicked: func() {
							if state.page > 1 {
								state.page--
								ui.loadOutbound()
							}
						}},
						PushButton{AssignTo: &state.next, Text: "下一页", OnClicked: func() {
							state.page++
							ui.loadOutbound()
						}},
						PushButton{Text: "跳转页", OnClicked: func() {
							if page, ok := promptPageNumber(ui.window, state.page, state.total, selectedPageSize(state.pageSize)); ok {
								state.page = page
								ui.loadOutbound()
							}
						}},
					}},
				},
			},
		},
	}
}

func businessOptionLabel(name, code string) string {
	name = strings.TrimSpace(name)
	code = strings.TrimSpace(code)
	if code == "" {
		return name
	}
	return name + "（" + code + "）"
}

func (ui *mainUI) initializeOutboundPage() {
	state := ui.outbound
	if ui.outboundTab == nil || state == nil || state.search == nil {
		return
	}
	state.generation++
	ui.attachOutboundEvents()
	ui.setOutboundActionButtons(nil)
	ui.loadOutbound()
}

func (ui *mainUI) releaseOutboundPage() {
	state := ui.outbound
	if state == nil {
		return
	}
	state.generation++
	state.materialGeneration++
	if state.cancel != nil {
		state.cancel()
	}
	if state.materialCancel != nil {
		state.materialCancel()
	}
	if state.exportCancel != nil {
		state.exportCancel()
	}
	ui.outboundTab = nil
	ui.outbound = newOutboundUI()
}

func (ui *mainUI) attachOutboundEvents() {
	state := ui.outbound
	if state == nil {
		return
	}
	onEnter := func(key walk.Key) {
		if key == walk.KeyReturn {
			state.page = 1
			ui.loadOutbound()
		}
	}
	state.search.KeyDown().Attach(onEnter)
	state.startDate.KeyDown().Attach(onEnter)
	state.endDate.KeyDown().Attach(onEnter)
	ui.loadOutboundCustomers()
}

func (ui *mainUI) loadOutboundCustomers() {
	state := ui.outbound
	if state == nil || state.customer == nil {
		return
	}
	guardedGo(func() {
		customers, err := ui.session.Client.Customers(context.Background())
		if err != nil {
			return
		}
		safeSync(ui.window, func() {
			if state != ui.outbound || state.customer == nil {
				return
			}
			opts := make([]selectOption, 0, len(customers))
			for _, c := range customers {
				opts = append(opts, selectOption{ID: c.ID, Label: businessOptionLabel(c.Name, c.Code)})
			}
			state.customerOptions = opts
			_ = state.customer.SetModel(optionLabels("全部客户", opts))
			state.customer.SetCurrentIndex(0)
		})
	})
}

func (ui *mainUI) loadOutbound() {
	state := ui.outbound
	if state == nil || state.table == nil {
		return
	}
	startTime, err := parseOutboundFilterDate(state.startDate.Text(), false)
	if err != nil {
		state.info.SetText("签收起始日期格式错误：" + err.Error())
		return
	}
	endTime, err := parseOutboundFilterDate(state.endDate.Text(), true)
	if err != nil {
		state.info.SetText("签收截止日期格式错误：" + err.Error())
		return
	}
	if startTime > 0 && endTime > 0 && startTime > endTime {
		state.info.SetText("签收起始日期不能晚于截止日期。")
		return
	}
	if state.cancel != nil {
		state.cancel()
	}
	ctx, cancel := context.WithCancel(context.Background())
	state.cancel = cancel
	page := state.page
	size := selectedPageSize(state.pageSize)
	state.generation++
	generation := state.generation
	stage := outboundStages[0]
	if index := state.stage.CurrentIndex(); index >= 0 && index < len(outboundStages) {
		stage = outboundStages[index]
	}
	filters := api.OutboundFilters{
		Code:           state.search.Text(),
		Model:          state.model.Text(),
		Status:         stage.Status,
		PendingFinance: stage.PendingFinance,
		CustomerID:     selectedOptionID(state.customer, state.customerOptions),
		StartTime:      startTime,
		EndTime:        endTime,
	}
	if state.orderType.CurrentIndex() > 0 {
		filters.Type = state.orderType.Text()
	}
	state.info.SetText("正在加载线上出库单……")
	state.query.SetEnabled(false)
	state.reset.SetEnabled(false)
	state.prev.SetEnabled(false)
	state.next.SetEnabled(false)
	ui.setOutboundActionButtons(nil)

	showPrice := canViewOutboundPrice(ui.session.Perms.Buttons)
	guardedGo(func() {
		result, requestErr := ui.session.Client.OutboundOrders(ctx, page, size, filters)
		if ctx.Err() != nil {
			return
		}
		safeSync(ui.window, func() {
			if state != ui.outbound || generation != state.generation || state.table == nil {
				return
			}
			state.query.SetEnabled(true)
			state.reset.SetEnabled(true)
			if requestErr != nil {
				state.info.SetText(requestFailureText(requestErr))
				return
			}
			rows := make([]outboundRow, 0, len(result.List))
			for _, order := range result.List {
				business := strings.TrimSpace(order.CustomerName)
				if business == "" {
					business = strings.TrimSpace(order.SupplierName)
				}
				amountStr := ""
				if showPrice {
					amountStr = fmt.Sprintf("%.2f", order.TotalAmount)
				}
				rows = append(rows, outboundRow{
					Code:      order.Code,
					Type:      order.Type,
					Status:    order.Status,
					Progress:  outboundProgress(order),
					Business:  business,
					Amount:    amountStr,
					Departure: formatUnixMinute(order.DepartureTime),
					Receipt:   formatUnixMinute(order.ReceiptTime),
					Remark:    order.Remark,
				})
			}
			if modelErr := state.table.SetModel(rows); modelErr != nil {
				state.info.SetText("表格数据错误：" + modelErr.Error())
				return
			}
			state.rows = result.List
			state.total = result.Total
			state.selectedMaterials = nil
			_ = state.materials.SetModel([]outboundMaterialRow{})
			state.info.SetText(fmt.Sprintf("%s | 第 %d 页 | 本页 %d 条 | 共 %d 条",
				stage.Label, page, len(rows), result.Total))
			state.prev.SetEnabled(page > 1)
			state.next.SetEnabled(int64(page*size) < result.Total)
			state.actionHint.SetText("请选择一张出库单查看物料和可执行操作。")
		})
	})
}

func parseOutboundFilterDate(text string, endOfDay bool) (int64, error) {
	text = strings.TrimSpace(text)
	if text == "" {
		return 0, nil
	}
	value, err := time.ParseInLocation("2006-01-02", text, businessLocation())
	if err != nil {
		return 0, fmt.Errorf("请使用 YYYY-MM-DD")
	}
	if endOfDay {
		value = value.Add(24*time.Hour - time.Second)
	}
	return value.Unix(), nil
}

func outboundProgress(order api.OutboundOrder) string {
	var parts []string
	if order.Status == "已出库" {
		parts = append(parts, "待签收")
		if strings.TrimSpace(order.RejectReason) != "" {
			parts = append(parts, "财务退回")
		}
	} else if order.Status == "已签收" {
		if order.FinanceStatus == "pending_review" {
			parts = append(parts, "待核价")
		} else if order.UnpricedLineCount > 0 && order.Type != "赠品出库" {
			parts = append(parts, fmt.Sprintf("待补价(%d)", order.UnpricedLineCount))
		} else {
			parts = append(parts, "已核验")
		}
		if order.DeliveryHasMark {
			parts = append(parts, "纸单涂改")
		} else if order.DeliveryChanged {
			parts = append(parts, "现场改数")
		}
	}
	return strings.Join(parts, " / ")
}

func formatUnixMinute(value int64) string {
	if value <= 0 {
		return ""
	}
	return time.Unix(value, 0).Format("2006-01-02 15:04")
}

func (ui *mainUI) resetOutboundFilters() {
	state := ui.outbound
	if state == nil {
		return
	}
	state.search.SetText("")
	state.model.SetText("")
	state.stage.SetCurrentIndex(0)
	state.orderType.SetCurrentIndex(0)
	state.customer.SetCurrentIndex(0)
	state.startDate.SetText("")
	state.endDate.SetText("")
	state.page = 1
	ui.loadOutbound()
}

func (ui *mainUI) selectOutboundFilterModel() {
	state := ui.outbound
	if state == nil || state.operationBusy {
		return
	}
	material, ok := selectOutboundMaterial(ui.window, ui.session.Client)
	if !ok {
		return
	}
	state.model.SetText(strings.TrimSpace(material.Model))
	state.page = 1
	ui.loadOutbound()
}

func (ui *mainUI) selectedOutbound() (api.OutboundOrder, bool) {
	state := ui.outbound
	if state == nil || state.table == nil {
		return api.OutboundOrder{}, false
	}
	index := state.table.CurrentIndex()
	if index < 0 || index >= len(state.rows) {
		walk.MsgBox(ui.window, "请选择出库单", "请先在出库队列中选择一张出库单。", walk.MsgBoxIconInformation)
		return api.OutboundOrder{}, false
	}
	return state.rows[index], true
}

func (ui *mainUI) outboundSelectionChanged() {
	state := ui.outbound
	if state == nil || state.table == nil {
		return
	}
	index := state.table.CurrentIndex()
	if index < 0 || index >= len(state.rows) {
		state.selectedOrderCode = ""
		state.selectedMaterials = nil
		_ = state.materials.SetModel([]outboundMaterialRow{})
		ui.setOutboundActionButtons(nil)
		return
	}
	order := state.rows[index]
	state.selectedOrderCode = ""
	state.selectedMaterials = nil
	_ = state.materials.SetModel([]outboundMaterialRow{})
	ui.setOutboundActionButtons(&order)
	state.actionHint.SetText(outboundActionHint(order))
	ui.loadSelectedOutboundMaterials(order)
}

func (ui *mainUI) loadSelectedOutboundMaterials(order api.OutboundOrder) {
	state := ui.outbound
	if state.materialCancel != nil {
		state.materialCancel()
	}
	ctx, cancel := context.WithCancel(context.Background())
	state.materialCancel = cancel
	state.materialGeneration++
	generation := state.materialGeneration
	state.actionHint.SetText("正在加载出库单物料……")
	showPrice := canViewOutboundPrice(ui.session.Perms.Buttons)
	guardedGo(func() {
		materials, err := ui.session.Client.OutboundMaterials(ctx, order.Code)
		if ctx.Err() != nil {
			return
		}
		ui.window.Synchronize(func() {
			if state != ui.outbound || generation != state.materialGeneration || state.materials == nil {
				return
			}
			if err != nil {
				state.actionHint.SetText("物料加载失败：" + err.Error())
				return
			}
			rows := make([]outboundMaterialRow, 0, len(materials))
			for _, material := range materials {
				priceText := ""
				if showPrice {
					priceText = fmt.Sprintf("%.3f", material.Price)
				}
				rows = append(rows, outboundMaterialRow{
					Index:         fmt.Sprint(material.Index),
					Name:          material.Name,
					Model:         material.Model,
					Specification: material.Specification,
					Quantity:      fmt.Sprintf("%g %s", material.Quantity, material.Unit),
					Price:         priceText,
				})
			}
			if modelErr := state.materials.SetModel(rows); modelErr != nil {
				state.actionHint.SetText("物料展示失败：" + modelErr.Error())
				return
			}
			state.selectedOrderCode = order.Code
			state.selectedMaterials = materials
			state.actionHint.SetText(outboundActionHint(order))
		})
	})
}

func outboundActionHint(order api.OutboundOrder) string {
	switch order.Status {
	case "已出库":
		if strings.TrimSpace(order.RejectReason) != "" {
			return fmt.Sprintf("当前：已出库（财务退回：%s），请修改或重新签收。", order.RejectReason)
		}
		return "当前：已出库（待签收），可打印送货单、改单或确认签收。"
	case "已签收":
		if order.FinanceStatus == "pending_review" || (order.UnpricedLineCount > 0 && order.Type != "赠品出库") {
			return "当前：已签收（待财务核价），可点【核价入账】核对回单照片并自动带价入账。"
		}
		return "当前：已签收（已核验），可查看回单、调价或打印。"
	default:
		return fmt.Sprintf("当前：%s。", order.Status)
	}
}

func canReceiptOutbound(order api.OutboundOrder) bool {
	return order.Status == "已出库"
}

func canFinanceApproveOutbound(order api.OutboundOrder) bool {
	return order.Status == "已签收"
}

func (ui *mainUI) setOutboundActionButtons(order *api.OutboundOrder) {
	state := ui.outbound
	if state == nil || state.receipt == nil {
		return
	}
	enabled := order != nil && !state.operationBusy
	var value api.OutboundOrder
	if order != nil {
		value = *order
	}
	if state.attachments != nil {
		state.attachments.SetEnabled(enabled && len(value.Annex) > 0)
		if len(value.Annex) > 0 {
			state.attachments.SetText(fmt.Sprintf("查看回单 (%d)", len(value.Annex)))
		} else {
			state.attachments.SetText("查看回单")
		}
	}
	if state.detail != nil {
		state.detail.SetEnabled(enabled)
	}
	if state.printSlip != nil {
		state.printSlip.SetEnabled(enabled)
	}
	if state.qrCode != nil {
		state.qrCode.SetEnabled(enabled)
	}
	if state.editOrder != nil {
		state.editOrder.SetEnabled(enabled && canEditUnsignedOutboundButton(ui.session.Perms.Buttons) && value.Status == "已出库" && !value.InventoryDeducted)
	}
	if state.add != nil {
		state.add.SetEnabled(!state.operationBusy && canDispatchOutboundButton(ui.session.Perms.Buttons))
	}
	if state.fast != nil {
		state.fast.SetEnabled(!state.operationBusy && canViewOutboundPrice(ui.session.Perms.Buttons))
	}
	if state.export != nil {
		state.export.SetEnabled(!state.operationBusy && !state.exportBusy)
	}
	if state.exportStop != nil {
		state.exportStop.SetEnabled(state.exportBusy)
	}
	state.receipt.SetEnabled(enabled && canReceiptOutboundButton(ui.session.Perms.Buttons) && canReceiptOutbound(value))
	if state.approve != nil {
		state.approve.SetEnabled(enabled && canFinanceApproveButton(ui.session.Perms.Buttons) && canFinanceApproveOutbound(value))
	}
	if state.revise != nil {
		state.revise.SetEnabled(enabled && canFinanceApproveButton(ui.session.Perms.Buttons) && value.Status == "已签收" && strings.TrimSpace(value.CustomerID) != "")
	}
	if state.delete != nil {
		state.delete.SetEnabled(enabled && hasButton(ui.session.Perms.Buttons, "outbound:order:delete") && canDeleteOutbound(value))
	}
}

func (ui *mainUI) showSelectedOutboundAttachments() {
	order, ok := ui.selectedOutbound()
	if !ok {
		return
	}
	ShowOrderAttachments(
		ui.window, ui.session.Client, config.ImageBaseURL(), "出库单 "+order.Code, order.Annex,
	)
}

func (ui *mainUI) setOutboundOperationBusy(busy bool, message string) {
	state := ui.outbound
	if state == nil {
		return
	}
	state.operationBusy = busy
	if message != "" {
		state.actionHint.SetText(message)
	}
	order, ok := ui.selectedOutboundWithoutMessage()
	if !ok {
		ui.setOutboundActionButtons(nil)
		return
	}
	ui.setOutboundActionButtons(&order)
}

func (ui *mainUI) selectedOutboundWithoutMessage() (api.OutboundOrder, bool) {
	state := ui.outbound
	if state == nil || state.table == nil {
		return api.OutboundOrder{}, false
	}
	index := state.table.CurrentIndex()
	if index < 0 || index >= len(state.rows) {
		return api.OutboundOrder{}, false
	}
	return state.rows[index], true
}
