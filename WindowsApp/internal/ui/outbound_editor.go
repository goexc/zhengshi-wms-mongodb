package ui

import (
	"context"
	"fmt"
	"strconv"
	"strings"
	"sync/atomic"
	"time"

	"github.com/lxn/walk"
	. "github.com/lxn/walk/declarative"

	"zhengshi-wms-windowsapp/internal/api"
)

var outboundCreateTypes = []string{
	"销售出库", "样品出库", "赠品出库",
}

func outboundTypeRequiresCustomer(orderType string) bool {
	switch strings.TrimSpace(orderType) {
	case "销售出库", "样品出库", "赠品出库":
		return true
	default:
		return false
	}
}

// outboundEditorMaterial 仍供「极速签收」（fast_outbound.go）复用。
type outboundEditorMaterial struct {
	Index         string
	Name          string
	Model         string
	Specification string
	Unit          string
	Price         string
	Quantity      string
	Amount        string
	Reference     string
	Material      api.Material
	Request       api.OutboundMaterialRequest
}

type dispatchLineRow struct {
	Index         string
	Name          string
	Model         string
	Specification string
	Quantity      string
	Unit          string
	MaterialID    string
	QtyValue      float64
}

type outboundEditorUI struct {
	tab              *walk.TabPage
	titleLabel       *walk.Label
	code             *walk.LineEdit
	orderType        *walk.ComboBox
	customer         *walk.ComboBox
	departureDate    *walk.LineEdit
	remark           *walk.LineEdit
	materials        *walk.TableView
	frequentMaterial *walk.PushButton
	addMaterial      *walk.PushButton
	editMaterial     *walk.PushButton
	removeMaterial   *walk.PushButton
	info             *walk.Label
	saveOnly         *walk.PushButton
	saveAndPrint     *walk.PushButton
	cancelButton     *walk.PushButton

	editingOrder    *api.OutboundOrder
	rows            []dispatchLineRow
	customerOptions []selectOption
	dirty           bool
	initializing    bool
	busy            bool
	submitted       bool
	ctx             context.Context
	cancel          context.CancelFunc
	closed          atomic.Bool
}

func newOutboundEditorUI(editing *api.OutboundOrder) *outboundEditorUI {
	ctx, cancel := context.WithCancel(context.Background())
	var copyOrder *api.OutboundOrder
	if editing != nil {
		v := *editing
		copyOrder = &v
	}
	return &outboundEditorUI{ctx: ctx, cancel: cancel, initializing: true, editingOrder: copyOrder}
}

func (state *outboundEditorUI) dispose() {
	if state == nil || state.closed.Swap(true) {
		return
	}
	state.cancel()
}

func (state *outboundEditorUI) refreshRows() {
	for i := range state.rows {
		state.rows[i].Index = fmt.Sprint(i + 1)
		state.rows[i].Quantity = fmt.Sprintf("%g %s", state.rows[i].QtyValue, state.rows[i].Unit)
	}
}

func (ui *mainUI) outboundEditorPageWidget(state *outboundEditorUI) TabPage {
	titleText := "极速开单（无单价 · 直达待签收）"
	tabTitle := "极速开单"
	if state.editingOrder != nil {
		titleText = "修改未签收送货单 - " + state.editingOrder.Code
		tabTitle = "改单:" + state.editingOrder.Code
	}
	return TabPage{
		AssignTo: &state.tab,
		Title:    closableTabTitle(tabTitle),
		Layout:   VBox{Margins: Margins{Left: 14, Top: 14, Right: 14, Bottom: 12}, Spacing: 10},
		Children: []Widget{
			Label{AssignTo: &state.titleLabel, Text: titleText, Font: Font{Family: "Microsoft YaHei UI", PointSize: 15, Bold: true}},
			Label{
				Text:      "仓库/发货专用：仅填客户、物料和发货数量（无单价、不记应收），保存后直达【待签收（已出库）】并可立即打印 A5 激光二维码送货单；未最终签收前随时可修改。",
				TextColor: secondaryTextColor(), Accessibility: Accessibility{Name: "极速开单说明"},
			},
			GroupBox{
				Title:  "基本信息",
				Layout: Grid{Columns: 6, Margins: Margins{Left: 14, Top: 10, Right: 14, Bottom: 12}, Spacing: 8},
				Children: []Widget{
					Label{Text: "客户 *"},
					ComboBox{AssignTo: &state.customer, Model: []string{"正在加载客户……"}, CurrentIndex: 0, MinSize: Size{Width: 220, Height: 28}},
					Label{Text: "出库类型 *"},
					ComboBox{AssignTo: &state.orderType, Model: outboundCreateTypes, CurrentIndex: 0, MinSize: Size{Width: 140, Height: 28}},
					Label{Text: "送货单号"},
					LineEdit{AssignTo: &state.code, MinSize: Size{Width: 190, Height: 28}, CueBanner: "留空自动生成 D-YYYYMMDD-001", ReadOnly: state.editingOrder != nil},
					Label{Text: "出库日期"},
					LineEdit{AssignTo: &state.departureDate, MinSize: Size{Width: 140, Height: 28}, CueBanner: "YYYY-MM-DD（默认今天）"},
					Label{Text: "备注"},
					LineEdit{AssignTo: &state.remark, ColumnSpan: 3, CueBanner: "可选，将打印在送货单底部"},
				},
			},
			GroupBox{
				Title:         "发货物料明细 *",
				StretchFactor: 1,
				Layout:        VBox{Margins: Margins{Left: 12, Top: 10, Right: 12, Bottom: 12}, Spacing: 8},
				Children: []Widget{
					Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
						Label{Text: "建议先点「客户常购物料」快速勾选常用件，或从全库搜索添加。", TextColor: secondaryTextColor()},
						HSpacer{},
						PushButton{AssignTo: &state.frequentMaterial, Text: "客户常购物料", MinSize: Size{Width: 112, Height: 30}, OnClicked: ui.addFrequentDispatchMaterial},
						PushButton{AssignTo: &state.addMaterial, Text: "全库添加物料", MinSize: Size{Width: 112, Height: 30}, OnClicked: ui.addDispatchMaterial},
						PushButton{AssignTo: &state.editMaterial, Text: "修改数量", Enabled: false, MinSize: Size{Width: 88, Height: 30}, OnClicked: ui.editDispatchMaterial},
						PushButton{AssignTo: &state.removeMaterial, Text: "移除行", Enabled: false, MinSize: Size{Width: 80, Height: 30}, OnClicked: ui.removeDispatchMaterial},
					}},
					TableView{
						AssignTo:         &state.materials,
						Model:            state.rows,
						AlternatingRowBG: true,
						StretchFactor:    1,
						Columns: []TableViewColumn{
							{Title: "序号", DataMember: "Index", Width: 55},
							{Title: "型号", DataMember: "Model", Width: 160},
							{Title: "物料名称", DataMember: "Name", Width: 210},
							{Title: "规格", DataMember: "Specification", Width: 170},
							{Title: "发货数量", DataMember: "Quantity", Width: 130},
						},
						OnCurrentIndexChanged: ui.updateOutboundEditorSelection,
						OnItemActivated:       ui.editDispatchMaterial,
					},
				},
			},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				Label{AssignTo: &state.info, Text: "请先选择客户并添加发货物料。"},
				HSpacer{},
				PushButton{AssignTo: &state.cancelButton, Text: "取消", MinSize: Size{Width: 80, Height: 30}, OnClicked: func() { ui.closeOutboundEditor(false) }},
				PushButton{AssignTo: &state.saveOnly, Text: "仅保存", MinSize: Size{Width: 92, Height: 30}, OnClicked: func() { ui.submitOutboundDispatch(false) }},
				PushButton{AssignTo: &state.saveAndPrint, Text: "保存并打印 A5 送货单", MinSize: Size{Width: 158, Height: 30}, OnClicked: func() { ui.submitOutboundDispatch(true) }},
			}},
		},
	}
}

func (ui *mainUI) newOutboundOrder() {
	ui.openDispatchEditor(nil)
}

func (ui *mainUI) editSelectedDispatchOutbound() {
	order, ok := ui.selectedOutbound()
	if !ok {
		return
	}
	if order.Status != "已出库" {
		walk.MsgBox(ui.window, "无法修改", "仅待签收（已出库）状态的送货单允许修改。", walk.MsgBoxIconWarning)
		return
	}
	ui.openDispatchEditor(&order)
}

func (ui *mainUI) openDispatchEditor(editing *api.OutboundOrder) {
	if editing == nil && !canDispatchOutboundButton(ui.session.Perms.Buttons) {
		walk.MsgBox(ui.window, "没有权限", "当前账号没有极速开单权限。", walk.MsgBoxIconWarning)
		return
	}
	if editing != nil && !canEditUnsignedOutboundButton(ui.session.Perms.Buttons) {
		walk.MsgBox(ui.window, "没有权限", "当前账号没有修改未签收出库单的权限。", walk.MsgBoxIconWarning)
		return
	}
	if ui.outboundEditor != nil {
		if editing == nil && ui.outboundEditor.editingOrder == nil {
			_ = ui.tabs.SetCurrentIndex(ui.tabs.Pages().Index(ui.outboundEditor.tab))
			return
		}
		ui.closeOutboundEditor(false)
		if ui.outboundEditor != nil {
			return
		}
	}
	state := newOutboundEditorUI(editing)
	pageDecl := ui.outboundEditorPageWidget(state)
	if err := pageDecl.Create(NewBuilder(nil)); err != nil {
		state.dispose()
		walk.MsgBox(ui.window, "无法打开极速开单页", err.Error(), walk.MsgBoxIconError)
		return
	}
	ui.outboundEditor = state
	ui.outboundEditorTab = state.tab
	insertAt := ui.tabs.Pages().Len()
	if ui.outboundTab != nil {
		if index := ui.tabs.Pages().Index(ui.outboundTab); index >= 0 {
			insertAt = index + 1
		}
	}
	if err := ui.tabs.Pages().Insert(insertAt, state.tab); err != nil {
		state.tab.Dispose()
		state.dispose()
		ui.outboundEditor = nil
		ui.outboundEditorTab = nil
		walk.MsgBox(ui.window, "无法打开极速开单页", err.Error(), walk.MsgBoxIconError)
		return
	}
	_ = ui.tabs.SetCurrentIndex(ui.tabs.Pages().Index(state.tab))
	ui.initializeOutboundEditor(state)
}

func (ui *mainUI) closeOutboundEditor(force bool) {
	state := ui.outboundEditor
	if state == nil {
		return
	}
	if !force && state.busy {
		walk.MsgBox(ui.window, "正在提交", "开单请求正在处理中，请稍候。", walk.MsgBoxIconInformation)
		return
	}
	if !force && state.dirty {
		if walk.MsgBox(ui.window, "放弃修改", "当前有尚未保存的内容，确认关闭？", walk.MsgBoxYesNo|walk.MsgBoxIconQuestion) != walk.DlgCmdYes {
			return
		}
	}
	state.dispose()
	tab := state.tab
	ui.outboundEditor = nil
	ui.outboundEditorTab = nil
	if tab != nil {
		if idx := ui.tabs.Pages().Index(tab); idx >= 0 {
			_ = ui.tabs.Pages().RemoveAt(idx)
		}
		tab.Dispose()
	}
}

func (ui *mainUI) initializeOutboundEditor(state *outboundEditorUI) {
	state.orderType.SetCurrentIndex(0)
	if state.editingOrder != nil {
		state.code.SetText(state.editingOrder.Code)
		state.remark.SetText(state.editingOrder.Remark)
		if state.editingOrder.DepartureTime > 0 {
			state.departureDate.SetText(time.Unix(state.editingOrder.DepartureTime, 0).Format("2006-01-02"))
		}
		if idx := stringIndex(outboundCreateTypes, state.editingOrder.Type); idx >= 0 {
			state.orderType.SetCurrentIndex(idx)
		}
	} else {
		state.departureDate.SetText(time.Now().Format("2006-01-02"))
	}
	markDirty := func() {
		if state.initializing || state.busy || state.submitted {
			return
		}
		state.dirty = true
	}
	state.code.TextChanged().Attach(markDirty)
	state.departureDate.TextChanged().Attach(markDirty)
	state.remark.TextChanged().Attach(markDirty)
	state.orderType.CurrentIndexChanged().Attach(markDirty)
	state.customer.CurrentIndexChanged().Attach(markDirty)

	guardedGo(func() {
		customers, customerErr := ui.session.Client.Customers(state.ctx)
		var existingMats []api.OutboundMaterial
		var matErr error
		if state.editingOrder != nil {
			existingMats, matErr = ui.session.Client.OutboundMaterials(state.ctx, state.editingOrder.Code)
		}
		if state.ctx.Err() != nil || state.closed.Load() {
			return
		}
		safeSync(ui.window, func() {
			if state != ui.outboundEditor || state.closed.Load() {
				return
			}
			if customerErr != nil {
				state.info.SetText("加载客户失败：" + requestFailureText(customerErr))
			} else {
				options := make([]selectOption, 0, len(customers))
				for _, c := range customers {
					options = append(options, selectOption{ID: c.ID, Label: businessOptionLabel(c.Name, c.Code)})
				}
				state.customerOptions = options
				_ = state.customer.SetModel(optionLabels("请选择客户", options))
				if state.editingOrder != nil {
					state.customer.SetCurrentIndex(optionIndexByID(options, state.editingOrder.CustomerID))
				} else {
					state.customer.SetCurrentIndex(0)
				}
			}
			if matErr == nil && len(existingMats) > 0 {
				rows := make([]dispatchLineRow, 0, len(existingMats))
				for _, m := range existingMats {
					rows = append(rows, dispatchLineRow{
						MaterialID: m.MaterialID, Name: m.Name, Model: m.Model,
						Specification: m.Specification, Unit: m.Unit, QtyValue: m.Quantity,
					})
				}
				state.rows = rows
				ui.refreshDispatchTable()
			}
			state.initializing = false
			state.dirty = false
		})
	})
}

func (ui *mainUI) refreshDispatchTable() {
	state := ui.outboundEditor
	if state == nil || state.materials == nil {
		return
	}
	state.refreshRows()
	_ = state.materials.SetModel(append([]dispatchLineRow(nil), state.rows...))
	ui.updateOutboundEditorSelection()
}

func (ui *mainUI) updateOutboundEditorSelection() {
	state := ui.outboundEditor
	if state == nil || state.materials == nil {
		return
	}
	idx := state.materials.CurrentIndex()
	valid := !state.busy && !state.submitted && idx >= 0 && idx < len(state.rows)
	if state.editMaterial != nil {
		state.editMaterial.SetEnabled(valid)
	}
	if state.removeMaterial != nil {
		state.removeMaterial.SetEnabled(valid)
	}
}

func (ui *mainUI) addFrequentDispatchMaterial() {
	state := ui.outboundEditor
	if state == nil || state.busy {
		return
	}
	customerID := selectedOptionID(state.customer, state.customerOptions)
	if customerID == "" {
		walk.MsgBox(ui.window, "请先选择客户", "选择客户后才能加载该客户的历史常购物料。", walk.MsgBoxIconInformation)
		return
	}
	item, qty, ok := selectCustomerFrequentMaterial(ui.window, ui.session.Client, customerID)
	if !ok {
		return
	}
	for i := range state.rows {
		if state.rows[i].MaterialID == item.MaterialID {
			state.rows[i].QtyValue = qty
			state.dirty = true
			ui.refreshDispatchTable()
			return
		}
	}
	state.rows = append(state.rows, dispatchLineRow{
		MaterialID: item.MaterialID, Name: item.Name, Model: item.Model,
		Specification: item.Specification, Unit: item.Unit, QtyValue: qty,
	})
	state.dirty = true
	ui.refreshDispatchTable()
}

func (ui *mainUI) addDispatchMaterial() {
	state := ui.outboundEditor
	if state == nil || state.busy {
		return
	}
	material, ok := selectOutboundMaterial(ui.window, ui.session.Client)
	if !ok {
		return
	}
	qty, ok := promptDispatchQuantity(ui.window, material.Name, material.Model, material.Unit, 1)
	if !ok {
		return
	}
	for i := range state.rows {
		if state.rows[i].MaterialID == material.ID {
			state.rows[i].QtyValue = qty
			state.dirty = true
			ui.refreshDispatchTable()
			return
		}
	}
	state.rows = append(state.rows, dispatchLineRow{
		MaterialID: material.ID, Name: material.Name, Model: material.Model,
		Specification: material.Specification, Unit: material.Unit, QtyValue: qty,
	})
	state.dirty = true
	ui.refreshDispatchTable()
}

func (ui *mainUI) editDispatchMaterial() {
	state := ui.outboundEditor
	if state == nil || state.busy || state.materials == nil {
		return
	}
	idx := state.materials.CurrentIndex()
	if idx < 0 || idx >= len(state.rows) {
		return
	}
	row := &state.rows[idx]
	qty, ok := promptDispatchQuantity(ui.window, row.Name, row.Model, row.Unit, row.QtyValue)
	if !ok {
		return
	}
	row.QtyValue = qty
	state.dirty = true
	ui.refreshDispatchTable()
}

func (ui *mainUI) removeDispatchMaterial() {
	state := ui.outboundEditor
	if state == nil || state.busy || state.materials == nil {
		return
	}
	idx := state.materials.CurrentIndex()
	if idx < 0 || idx >= len(state.rows) {
		return
	}
	state.rows = append(state.rows[:idx], state.rows[idx+1:]...)
	state.dirty = true
	ui.refreshDispatchTable()
}

func (ui *mainUI) submitOutboundEditor() {
	ui.submitOutboundDispatch(false)
}

func (ui *mainUI) submitOutboundDispatch(andPrint bool) {
	state := ui.outboundEditor
	if state == nil || state.busy || state.submitted {
		return
	}
	customerID := selectedOptionID(state.customer, state.customerOptions)
	if customerID == "" {
		state.info.SetText("请先选择客户。")
		return
	}
	orderType := strings.TrimSpace(state.orderType.Text())
	if len(state.rows) == 0 {
		state.info.SetText("请至少添加一项发货物料。")
		return
	}
	mats := make([]api.OutboundDispatchMaterial, 0, len(state.rows))
	for _, r := range state.rows {
		mats = append(mats, api.OutboundDispatchMaterial{MaterialID: r.MaterialID, Quantity: r.QtyValue})
	}
	codeText := strings.TrimSpace(state.code.Text())
	remarkText := strings.TrimSpace(state.remark.Text())
	var depTime int64
	if depText := strings.TrimSpace(state.departureDate.Text()); depText != "" {
		parsed, err := parseOutboundFilterDate(depText, false)
		if err != nil {
			state.info.SetText("出库日期格式错误：" + err.Error())
			return
		}
		depTime = parsed
	}

	state.busy = true
	state.saveOnly.SetEnabled(false)
	state.saveAndPrint.SetEnabled(false)
	state.info.SetText("正在提交到线上服务……")

	guardedGo(func() {
		var resultCode string
		var reqErr error
		if state.editingOrder != nil {
			resultCode = state.editingOrder.Code
			reqErr = ui.session.Client.UpdateDispatchOutbound(state.ctx, api.OutboundDispatchUpdateRequest{
				Code:          state.editingOrder.Code,
				RevisionNo:    state.editingOrder.RevisionNo,
				Type:          orderType,
				CustomerID:    customerID,
				DepartureTime: depTime,
				Remark:        remarkText,
				Materials:     mats,
			})
		} else {
			res, err := ui.session.Client.DispatchOutbound(state.ctx, api.OutboundDispatchRequest{
				Code:          codeText,
				Type:          orderType,
				CustomerID:    customerID,
				DepartureTime: depTime,
				Remark:        remarkText,
				Materials:     mats,
			})
			reqErr = err
			resultCode = res.Code
		}
		var printDoc *printDocument
		if reqErr == nil && andPrint && resultCode != "" {
			if order, found, err := ui.session.Client.FindOutbound(state.ctx, "", resultCode); err == nil && found {
				if orderMats, mErr := ui.session.Client.OutboundMaterials(state.ctx, resultCode); mErr == nil {
					printDoc = outboundDeliveryDocument(order, orderMats)
				}
			}
		}
		if state.ctx.Err() != nil || state.closed.Load() {
			return
		}
		safeSync(ui.window, func() {
			if state != ui.outboundEditor || state.closed.Load() {
				return
			}
			state.busy = false
			if reqErr != nil {
				state.saveOnly.SetEnabled(true)
				state.saveAndPrint.SetEnabled(true)
				state.info.SetText("提交失败：" + requestFailureText(reqErr))
				walk.MsgBox(ui.window, "提交失败", requestFailureText(reqErr), walk.MsgBoxIconError)
				return
			}
			state.dirty = false
			state.submitted = true
			ui.notifyStatusSuccess("送货单 " + resultCode + " 已保存（状态：已出库/待签收）。")
			ui.loadOutbound()
			ui.loadDashboard()
			ui.closeOutboundEditor(true)
			if andPrint && printDoc != nil {
				if _, pErr := printNativeDocument(ui.window.Handle(), printDoc); pErr != nil {
					walk.MsgBox(ui.window, "打印送货单失败", pErr.Error(), walk.MsgBoxIconError)
				}
			}
		})
	})
}

func promptDispatchQuantity(owner walk.Form, name, model, unit string, initial float64) (float64, bool) {
	var dlg *walk.Dialog
	var qtyEdit *walk.LineEdit
	var info *walk.Label
	var okBtn *walk.PushButton
	var value float64
	var accepted bool

	err := Dialog{
		AssignTo: &dlg,
		Title:    "输入发货数量 - " + name,
		MinSize:  Size{Width: 420, Height: 200},
		Size:     Size{Width: 460, Height: 220},
		Layout:   VBox{Margins: Margins{Left: 16, Top: 14, Right: 16, Bottom: 14}, Spacing: 10},
		Children: []Widget{
			Label{Text: fmt.Sprintf("%s（型号：%s，单位：%s）", name, displayMaterialValue(model), unit), Font: Font{Bold: true}},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				Label{Text: "发货数量 *"},
				LineEdit{AssignTo: &qtyEdit, Text: fmt.Sprintf("%g", initial)},
			}},
			Label{AssignTo: &info, Text: "输入大于 0 的数字后按回车确认。", TextColor: secondaryTextColor()},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				HSpacer{},
				PushButton{Text: "取消", OnClicked: func() { dlg.Cancel() }},
				PushButton{AssignTo: &okBtn, Text: "确定"},
			}},
		},
	}.Create(owner)
	if err != nil {
		return 0, false
	}
	apply := func() {
		v, pErr := parsePositiveNumber(qtyEdit.Text(), "发货数量")
		if pErr != nil {
			info.SetText(pErr.Error())
			qtyEdit.SetFocus()
			return
		}
		value = v
		accepted = true
		dlg.Accept()
	}
	okBtn.Clicked().Attach(apply)
	qtyEdit.KeyDown().Attach(func(key walk.Key) {
		if key == walk.KeyReturn {
			apply()
		}
	})
	dlg.Run()
	return value, accepted
}

func selectCustomerFrequentMaterial(owner walk.Form, client *api.Client, customerID string) (api.OutboundCustomerMaterialItem, float64, bool) {
	type freqRow struct {
		Model         string
		Name          string
		Specification string
		Unit          string
		Count         string
	}
	var dlg *walk.Dialog
	var kwEdit *walk.LineEdit
	var table *walk.TableView
	var info *walk.Label
	var pickBtn *walk.PushButton
	var items []api.OutboundCustomerMaterialItem
	var chosen api.OutboundCustomerMaterialItem
	var chosenQty float64
	var accepted bool

	load := func(keyword string) {
		info.SetText("正在加载客户常购物料……")
		guardedGo(func() {
			list, err := client.OutboundCustomerMaterials(context.Background(), customerID, keyword, 120)
			safeSync(dlg, func() {
				if err != nil {
					info.SetText("加载失败：" + requestFailureText(err))
					return
				}
				items = list
				rows := make([]freqRow, 0, len(list))
				for _, m := range list {
					rows = append(rows, freqRow{
						Model: m.Model, Name: m.Name, Specification: m.Specification,
						Unit: m.Unit, Count: fmt.Sprintf("%d 次", m.DeliveryCount),
					})
				}
				_ = table.SetModel(rows)
				info.SetText(fmt.Sprintf("共 %d 项客户常购物料，双击即可填入发货数量。", len(rows)))
			})
		})
	}

	chooseCurrent := func() {
		idx := table.CurrentIndex()
		if idx < 0 || idx >= len(items) {
			return
		}
		m := items[idx]
		qty, ok := promptDispatchQuantity(dlg, m.Name, m.Model, m.Unit, 1)
		if !ok {
			return
		}
		chosen = m
		chosenQty = qty
		accepted = true
		dlg.Accept()
	}

	err := Dialog{
		AssignTo: &dlg,
		Title:    "选择客户常购物料",
		MinSize:  Size{Width: 680, Height: 440},
		Size:     Size{Width: 760, Height: 500},
		Layout:   VBox{Margins: Margins{Left: 14, Top: 14, Right: 14, Bottom: 12}, Spacing: 8},
		Children: []Widget{
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				LineEdit{AssignTo: &kwEdit, CueBanner: "输入型号/名称/规格筛选"},
				PushButton{Text: "搜索", OnClicked: func() { load(kwEdit.Text()) }},
			}},
			TableView{
				AssignTo:         &table,
				Model:            []freqRow{},
				AlternatingRowBG: true,
				StretchFactor:    1,
				Columns: []TableViewColumn{
					{Title: "型号", DataMember: "Model", Width: 150},
					{Title: "物料名称", DataMember: "Name", Width: 190},
					{Title: "规格", DataMember: "Specification", Width: 150},
					{Title: "单位", DataMember: "Unit", Width: 65},
					{Title: "发货频次", DataMember: "Count", Width: 85},
				},
				OnItemActivated: chooseCurrent,
			},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				Label{AssignTo: &info, Text: "正在加载……"},
				HSpacer{},
				PushButton{Text: "取消", OnClicked: func() { dlg.Cancel() }},
				PushButton{AssignTo: &pickBtn, Text: "选择并填数量", OnClicked: chooseCurrent},
			}},
		},
	}.Create(owner)
	if err != nil {
		return api.OutboundCustomerMaterialItem{}, 0, false
	}
	kwEdit.KeyDown().Attach(func(key walk.Key) {
		if key == walk.KeyReturn {
			load(kwEdit.Text())
		}
	})
	load("")
	dlg.Run()
	return chosen, chosenQty, accepted
}

func editOutboundMaterialDetails(owner walk.Form, client *api.Client, row *outboundEditorMaterial) bool {
	var dlg *walk.Dialog
	var priceEdit, quantityEdit *walk.LineEdit
	var info *walk.Label
	var applyButton *walk.PushButton
	accepted := false
	apply := func() {}
	err := Dialog{
		AssignTo: &dlg,
		Title:    "编辑出库物料 - " + row.Name,
		MinSize:  Size{Width: 540, Height: 280},
		Size:     Size{Width: 650, Height: 340},
		Layout:   VBox{Margins: Margins{Left: 16, Top: 16, Right: 16, Bottom: 14}, Spacing: 10},
		Children: []Widget{
			Label{Text: row.Name, Font: Font{Family: "Microsoft YaHei UI", PointSize: 14, Bold: true}},
			Label{Text: fmt.Sprintf("型号：%s    规格：%s    单位：%s", displayMaterialValue(row.Model), displayMaterialValue(row.Specification), displayMaterialValue(row.Unit)), TextColor: secondaryTextColor()},
			GroupBox{
				Title:  "本次出库",
				Layout: Grid{Columns: 2, Margins: Margins{Left: 12, Top: 10, Right: 12, Bottom: 12}, Spacing: 8},
				Children: []Widget{
					Label{Text: "单价 *"},
					LineEdit{AssignTo: &priceEdit, Text: fmt.Sprintf("%g", row.Request.Price), CueBanner: "非负数字", Accessibility: Accessibility{Name: "物料单价"}},
					Label{Text: "出库数量 *"},
					LineEdit{AssignTo: &quantityEdit, Text: fmt.Sprintf("%g", row.Request.Quantity), CueBanner: "大于 0", Accessibility: Accessibility{Name: "物料出库数量"}},
				},
			},
			Label{AssignTo: &info, Text: "单价可以为 0；最终合法性仍由服务端校验。", TextColor: secondaryTextColor()},
			VSpacer{},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				PushButton{Text: "历史价格", MinSize: Size{Width: 92, Height: 30}, OnClicked: func() { ShowMaterialPriceHistory(dlg, client, row.Material) }},
				HSpacer{},
				PushButton{Text: "取消", MinSize: Size{Width: 80, Height: 30}, OnClicked: func() { dlg.Cancel() }},
				PushButton{AssignTo: &applyButton, Text: "应用", MinSize: Size{Width: 88, Height: 30}},
			}},
		},
	}.Create(owner)
	if err != nil {
		walk.MsgBox(owner, "无法编辑物料", err.Error(), walk.MsgBoxIconError)
		return false
	}
	apply = func() {
		price, err := parseNonNegativeNumber(priceEdit.Text(), "单价")
		if err != nil {
			info.SetText(err.Error())
			priceEdit.SetFocus()
			return
		}
		quantity, err := parsePositiveNumber(quantityEdit.Text(), "出库数量")
		if err != nil {
			info.SetText(err.Error())
			quantityEdit.SetFocus()
			return
		}
		row.Request.Price = price
		row.Request.Quantity = quantity
		accepted = true
		dlg.Accept()
	}
	applyButton.Clicked().Attach(apply)
	priceEdit.KeyDown().Attach(func(key walk.Key) {
		if key == walk.KeyReturn {
			quantityEdit.SetFocus()
		}
	})
	quantityEdit.KeyDown().Attach(func(key walk.Key) {
		if key == walk.KeyReturn {
			apply()
		}
	})
	dlg.Run()
	return accepted
}

func parsePositiveNumber(text, field string) (float64, error) {
	value, err := strconv.ParseFloat(strings.TrimSpace(text), 64)
	if err != nil || !isFiniteFloat(value) || value <= 0 {
		return 0, fmt.Errorf("%s必须是大于 0 的数字", field)
	}
	return value, nil
}

func latestValidMaterialPrice(prices []api.MaterialPrice) (float64, bool) {
	var latest api.MaterialPrice
	found := false
	for _, price := range prices {
		if !price.SourceValid {
			continue
		}
		if !found || price.Since > latest.Since {
			latest = price
			found = true
		}
	}
	return latest.Price, found
}
