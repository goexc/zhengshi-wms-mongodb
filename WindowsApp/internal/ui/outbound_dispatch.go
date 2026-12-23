package ui

import (
	"context"
	"fmt"
	"math"
	"path/filepath"
	"strings"
	"time"

	"github.com/lxn/walk"
	. "github.com/lxn/walk/declarative"

	"zhengshi-wms-windowsapp/internal/api"
	"zhengshi-wms-windowsapp/internal/config"
)

func (ui *mainUI) printDeliverySlipByOrder(order api.OutboundOrder) {
	ui.setOutboundOperationBusy(true, "正在生成 A5 送货单与二维码……")
	guardedGo(func() {
		materials, err := ui.session.Client.OutboundMaterials(context.Background(), order.Code)
		safeSync(ui.window, func() {
			ui.setOutboundOperationBusy(false, "")
			if err != nil {
				walk.MsgBox(ui.window, "加载物料失败", requestFailureText(err), walk.MsgBoxIconError)
				return
			}
			doc := outboundDeliveryDocument(order, materials)
			if _, printErr := printNativeDocument(ui.window.Handle(), doc); printErr != nil {
				walk.MsgBox(ui.window, "打印送货单失败", printErr.Error(), walk.MsgBoxIconError)
			}
		})
	})
}

func (ui *mainUI) printSelectedDeliverySlip() {
	order, ok := ui.selectedOutbound()
	if !ok {
		return
	}
	ui.printDeliverySlipByOrder(order)
}

func (ui *mainUI) showSelectedOutboundQRCode() {
	order, ok := ui.selectedOutbound()
	if !ok {
		return
	}
	ShowOrderQRCode(ui.window, order, func() {
		ui.printDeliverySlipByOrder(order)
	})
}

func (ui *mainUI) receiptSelectedOutbound() {
	order, ok := ui.selectedOutbound()
	if !ok {
		return
	}
	if ShowOutboundReceipt(ui.window, ui.session.Client, order) {
		ui.loadOutbound()
		ui.loadDashboard()
	}
}

func (ui *mainUI) financeApproveSelectedOutbound() {
	order, ok := ui.selectedOutbound()
	if !ok {
		return
	}
	if ShowOutboundFinanceApprove(ui.window, ui.session.Client, order) {
		ui.loadOutbound()
		ui.loadDashboard()
	}
}

func ShowOutboundReceipt(owner walk.Form, client *api.Client, order api.OutboundOrder) bool {
	type receiptLine struct {
		Index        string
		Model        string
		Name         string
		Planned      string
		Actual       string
		Unit         string
		MaterialID   string
		PlannedValue float64
		ActualValue  float64
	}
	var dlg *walk.Dialog
	var timeEdit, fileEdit, remarkEdit *walk.LineEdit
	var markCheck *walk.CheckBox
	var table *walk.TableView
	var submit *walk.PushButton
	var filePaths []string
	var lines []receiptLine
	var success bool

	refreshTable := func() {
		for i := range lines {
			lines[i].Index = fmt.Sprint(i + 1)
			if lines[i].PlannedValue > 0 {
				lines[i].Planned = fmt.Sprintf("%g %s", lines[i].PlannedValue, lines[i].Unit)
			} else {
				lines[i].Planned = "现场新增"
			}
			lines[i].Actual = fmt.Sprintf("%g %s", lines[i].ActualValue, lines[i].Unit)
		}
		_ = table.SetModel(append([]receiptLine(nil), lines...))
	}

	updateAttachmentDisplay := func() {
		if len(filePaths) == 0 {
			fileEdit.SetText("")
			return
		}
		names := make([]string, 0, len(filePaths))
		for _, p := range filePaths {
			names = append(names, filepath.Base(p))
		}
		fileEdit.SetText(fmt.Sprintf("已选 %d 张：%s", len(names), strings.Join(names, "、")))
	}

	editLineQty := func() {
		idx := table.CurrentIndex()
		if idx < 0 || idx >= len(lines) {
			return
		}
		row := &lines[idx]
		qty, ok := promptDispatchQuantity(dlg, row.Name, row.Model, row.Unit, row.ActualValue)
		if !ok {
			return
		}
		row.ActualValue = qty
		refreshTable()
	}

	banner := "核对实交物料与数量后上传客户签字回单照片并提交；签收后自动流转至财务【待核价】。"
	if strings.TrimSpace(order.RejectReason) != "" {
		banner = "【财务退回原因】" + order.RejectReason
	}

	err := Dialog{
		AssignTo: &dlg,
		Title:    "确认签收 - " + order.Code + " (" + order.CustomerName + ")",
		MinSize:  Size{Width: 740, Height: 520},
		Size:     Size{Width: 820, Height: 560},
		Layout:   VBox{Margins: Margins{Left: 16, Top: 14, Right: 16, Bottom: 14}, Spacing: 8},
		Children: []Widget{
			Label{Text: banner, Font: Font{Bold: true}, TextColor: walk.RGB(180, 60, 30)},
			Composite{Layout: Grid{Columns: 4, Spacing: 8}, Children: []Widget{
				Label{Text: "签收时间 *"},
				LineEdit{AssignTo: &timeEdit, Text: time.Now().In(businessLocation()).Format("2006-01-02 15:04:05"), ColumnSpan: 3},
				Label{Text: "签字回单"},
				LineEdit{AssignTo: &fileEdit, ReadOnly: true, CueBanner: "支持多选照片（上传至送货回单目录）"},
				PushButton{Text: "添加回单照", OnClicked: func() {
					fd := new(walk.FileDialog)
					fd.Title = "选择客户签字回单照片（支持多选）"
					fd.Filter = "图片文件 (*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif"
					ok, openErr := fd.ShowOpenMultiple(dlg)
					if openErr != nil {
						walk.MsgBox(dlg, "无法选择文件", openErr.Error(), walk.MsgBoxIconError)
						return
					}
					if !ok || len(fd.FilePaths) == 0 {
						return
					}
					existing := make(map[string]bool, len(filePaths))
					for _, p := range filePaths {
						existing[p] = true
					}
					for _, p := range fd.FilePaths {
						if !existing[p] {
							filePaths = append(filePaths, p)
							existing[p] = true
						}
					}
					updateAttachmentDisplay()
				}},
				PushButton{Text: "清空", OnClicked: func() {
					filePaths = nil
					updateAttachmentDisplay()
				}},
			}},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				Label{Text: "实交物料明细（双击修改实交数量）", Font: Font{Bold: true}},
				HSpacer{},
				PushButton{Text: "现场增料", OnClicked: func() {
					m, ok := selectOutboundMaterial(dlg, client)
					if !ok {
						return
					}
					qty, ok := promptDispatchQuantity(dlg, m.Name, m.Model, m.Unit, 1)
					if !ok {
						return
					}
					for i := range lines {
						if lines[i].MaterialID == m.ID {
							lines[i].ActualValue = qty
							refreshTable()
							return
						}
					}
					lines = append(lines, receiptLine{
						MaterialID: m.ID, Name: m.Name, Model: m.Model, Unit: m.Unit,
						PlannedValue: 0, ActualValue: qty,
					})
					refreshTable()
				}},
				PushButton{Text: "改实交量", OnClicked: editLineQty},
				PushButton{Text: "移除行", OnClicked: func() {
					idx := table.CurrentIndex()
					if idx >= 0 && idx < len(lines) {
						lines = append(lines[:idx], lines[idx+1:]...)
						refreshTable()
					}
				}},
			}},
			TableView{
				AssignTo:         &table,
				Model:            []receiptLine{},
				AlternatingRowBG: true,
				StretchFactor:    1,
				Columns: []TableViewColumn{
					{Title: "序", DataMember: "Index", Width: 45},
					{Title: "型号", DataMember: "Model", Width: 150},
					{Title: "物料名称", DataMember: "Name", Width: 200},
					{Title: "原发数量", DataMember: "Planned", Width: 120},
					{Title: "实交数量", DataMember: "Actual", Width: 120},
				},
				OnItemActivated: editLineQty,
			},
			CheckBox{AssignTo: &markCheck, Text: "纸质送货单上有现场涂改/手写批注，请财务重点核对"},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				Label{Text: "交付备注"},
				LineEdit{AssignTo: &remarkEdit, Text: order.DeliveryRemark, CueBanner: "选填"},
			}},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				HSpacer{},
				PushButton{Text: "取消", OnClicked: func() { dlg.Cancel() }},
				PushButton{AssignTo: &submit, Text: "确认签收"},
			}},
		},
	}.Create(owner)
	if err != nil {
		walk.MsgBox(owner, "签收窗口错误", err.Error(), walk.MsgBoxIconError)
		return false
	}

	guardedGo(func() {
		mats, mErr := client.OutboundMaterials(context.Background(), order.Code)
		safeSync(dlg, func() {
			if mErr != nil {
				return
			}
			planned := make(map[string]float64, len(order.DispatchMaterials))
			for _, d := range order.DispatchMaterials {
				planned[d.MaterialID] = d.Quantity
			}
			lines = make([]receiptLine, 0, len(mats))
			for _, m := range mats {
				pq := m.Quantity
				if len(order.DispatchMaterials) > 0 {
					pq = planned[m.MaterialID]
				}
				lines = append(lines, receiptLine{
					MaterialID: m.MaterialID, Name: m.Name, Model: m.Model, Unit: m.Unit,
					PlannedValue: pq, ActualValue: m.Quantity,
				})
			}
			refreshTable()
		})
	})

	var submitting bool
	submit.Clicked().Attach(func() {
		if submitting {
			return
		}
		operationTime, parseErr := parseOperationTime(timeEdit.Text())
		if parseErr != nil {
			walk.MsgBox(dlg, "签收时间格式错误", parseErr.Error(), walk.MsgBoxIconWarning)
			return
		}
		if len(lines) == 0 {
			walk.MsgBox(dlg, "实交明细为空", "请至少保留一项实交物料。", walk.MsgBoxIconWarning)
			return
		}
		matPayload := make([]api.OutboundDispatchMaterial, 0, len(lines))
		for _, l := range lines {
			matPayload = append(matPayload, api.OutboundDispatchMaterial{MaterialID: l.MaterialID, Quantity: l.ActualValue})
		}
		selectedFiles := append([]string(nil), filePaths...)
		hasMark := markCheck.Checked()
		remark := strings.TrimSpace(remarkEdit.Text())

		submitting = true
		submit.SetEnabled(false)
		submit.SetText("正在提交……")
		guardedGo(func() {
			annex := make([]string, 0, len(selectedFiles))
			var requestErr error
			for _, fp := range selectedFiles {
				var imageURL string
				imageURL, requestErr = client.UploadScopedImage(context.Background(), fp, "outbound_receipt")
				if requestErr != nil {
					break
				}
				annex = append(annex, imageURL)
			}
			if requestErr == nil {
				requestErr = client.ReceiptOutbound(context.Background(), api.OutboundReceiptRequest{
					Code:            order.Code,
					RevisionNo:      order.RevisionNo,
					ReceiptTime:     operationTime,
					Annex:           annex,
					Materials:       matPayload,
					DeliveryHasMark: hasMark,
					DeliveryRemark:  remark,
				})
			}
			safeSync(dlg, func() {
				submitting = false
				if requestErr != nil {
					submit.SetEnabled(true)
					submit.SetText("确认签收")
					walk.MsgBox(dlg, "签收失败", requestFailureText(requestErr), walk.MsgBoxIconWarning)
					return
				}
				success = true
				dlg.Accept()
			})
		})
	})
	dlg.Run()
	return success
}

// ShowOutboundFinanceApprove 桌面端财务核价入账与退回重签窗口。
func ShowOutboundFinanceApprove(owner walk.Form, client *api.Client, order api.OutboundOrder) bool {
	type approveLine struct {
		Index      string
		Model      string
		Name       string
		Diff       string
		QtyText    string
		PriceText  string
		RefHint    string
		TaxLabel   string
		Subtotal   string
		MaterialID string
		Unit       string
		PlannedQty float64
		HasPlanned bool
		Qty        float64
		Price      float64
		TaxMode    string
	}
	var dlg *walk.Dialog
	var typeCombo *walk.ComboBox
	var taxCheck *walk.CheckBox
	var carrierEdit, otherEdit, remarkEdit *walk.LineEdit
	var summaryLabel *walk.Label
	var table *walk.TableView
	var approveBtn, rejectBtn *walk.PushButton
	var lines []approveLine
	var success bool

	refreshTable := func() {
		var totalAmt, taxableAmt float64
		unpriced := 0
		for i := range lines {
			l := &lines[i]
			l.Index = fmt.Sprint(i + 1)
			l.QtyText = fmt.Sprintf("%g %s", l.Qty, l.Unit)
			l.PriceText = fmt.Sprintf("%.3f", l.Price)
			if l.TaxMode == "tax_excluded" {
				l.TaxLabel = "未税"
			} else {
				l.TaxLabel = "含税"
			}
			sub := l.Qty * l.Price
			l.Subtotal = fmt.Sprintf("%.2f", sub)
			totalAmt += sub
			if l.TaxMode != "tax_excluded" {
				taxableAmt += sub
			}
			if l.Price <= 0 {
				unpriced++
			}
			if !l.HasPlanned {
				l.Diff = "现场新增"
			} else if math.Abs(l.PlannedQty-l.Qty) > 1e-6 {
				l.Diff = fmt.Sprintf("原发 %g", l.PlannedQty)
			} else {
				l.Diff = "一致"
			}
		}
		_ = table.SetModel(append([]approveLine(nil), lines...))
		summaryLabel.SetText(fmt.Sprintf("合计金额：%.3f 元 | 开票池：%.3f 元 | 未定价：%d 行（允许新物料暂填 0 先审核，应收暂挂 pending）", totalAmt, taxableAmt, unpriced))
	}

	editLine := func() {
		idx := table.CurrentIndex()
		if idx < 0 || idx >= len(lines) {
			return
		}
		l := &lines[idx]
		var eDlg *walk.Dialog
		var qEdit, pEdit *walk.LineEdit
		var tCheck *walk.CheckBox
		var okBtn *walk.PushButton
		if err := (Dialog{
			AssignTo: &eDlg,
			Title:    "核价编辑 - " + l.Name,
			MinSize:  Size{Width: 420, Height: 240},
			Layout:   VBox{Margins: Margins{Left: 16, Top: 14, Right: 16, Bottom: 14}, Spacing: 8},
			Children: []Widget{
				Label{Text: fmt.Sprintf("%s / %s (%s)", l.Model, l.Name, l.RefHint), Font: Font{Bold: true}},
				Composite{Layout: Grid{Columns: 2, Spacing: 8}, Children: []Widget{
					Label{Text: "实交数量 *"},
					LineEdit{AssignTo: &qEdit, Text: fmt.Sprintf("%g", l.Qty), ReadOnly: order.InventoryDeducted},
					Label{Text: "单价 (元) *"},
					LineEdit{AssignTo: &pEdit, Text: fmt.Sprintf("%g", l.Price)},
				}},
				CheckBox{AssignTo: &tCheck, Text: "含税需开票", Checked: l.TaxMode != "tax_excluded"},
				Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
					HSpacer{},
					PushButton{Text: "取消", OnClicked: func() { eDlg.Cancel() }},
					PushButton{AssignTo: &okBtn, Text: "应用"},
				}},
			},
		}).Create(dlg); err != nil {
			return
		}
		okBtn.Clicked().Attach(func() {
			q, qErr := parsePositiveNumber(qEdit.Text(), "实交数量")
			if qErr != nil {
				walk.MsgBox(eDlg, "数量错误", qErr.Error(), walk.MsgBoxIconWarning)
				return
			}
			p, pErr := parseNonNegativeNumber(pEdit.Text(), "单价")
			if pErr != nil {
				walk.MsgBox(eDlg, "单价错误", pErr.Error(), walk.MsgBoxIconWarning)
				return
			}
			l.Qty = q
			l.Price = p
			if tCheck.Checked() {
				l.TaxMode = "tax_included"
			} else {
				l.TaxMode = "tax_excluded"
			}
			eDlg.Accept()
			refreshTable()
		})
		eDlg.Run()
	}

	banner := "实交明细与开单一致；系统已自动拉取该客户最新参考单价，双击行可调整单价或数量。"
	if order.DeliveryHasMark {
		banner = "【警告】发货员标记纸单有现场涂改！请先点「查看签字回单照片」对照核验！"
	} else if order.DeliveryChanged {
		banner = "【提示】现场实交明细相对原单有变更，请对照签字回单照片核对差异行。"
	}
	canReject := order.FinanceStatus == "pending_review" && order.ArStatus != "posted"

	err := Dialog{
		AssignTo: &dlg,
		Title:    "财务核价入账 - " + order.Code + " (" + order.CustomerName + ")",
		MinSize:  Size{Width: 920, Height: 600},
		Size:     Size{Width: 1000, Height: 640},
		Layout:   VBox{Margins: Margins{Left: 16, Top: 14, Right: 16, Bottom: 14}, Spacing: 8},
		Children: []Widget{
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				Label{Text: banner, Font: Font{Bold: true}, TextColor: walk.RGB(180, 60, 30)},
				HSpacer{},
				PushButton{
					Text:    fmt.Sprintf("查看签字回单照片 (%d)", len(order.Annex)),
					Enabled: len(order.Annex) > 0,
					OnClicked: func() {
						ShowOrderAttachments(dlg, client, config.ImageBaseURL(), "签字回单 "+order.Code, order.Annex)
					},
				},
			}},
			Composite{Layout: Grid{Columns: 8, Spacing: 8}, Children: []Widget{
				Label{Text: "出库类型"},
				ComboBox{AssignTo: &typeCombo, Model: outboundCreateTypes, CurrentIndex: maxInt(0, stringIndex(outboundCreateTypes, order.Type))},
				Label{Text: "运费"},
				LineEdit{AssignTo: &carrierEdit, Text: fmt.Sprintf("%g", order.CarrierCost)},
				Label{Text: "其他费用"},
				LineEdit{AssignTo: &otherEdit, Text: fmt.Sprintf("%g", order.OtherCost)},
				CheckBox{AssignTo: &taxCheck, Text: "整单含税", Checked: order.TaxMode != "tax_excluded", ColumnSpan: 2, OnCheckedChanged: func() {
					mode := "tax_excluded"
					if taxCheck.Checked() {
						mode = "tax_included"
					}
					for i := range lines {
						lines[i].TaxMode = mode
					}
					refreshTable()
				}},
				Label{Text: "财务备注"},
				LineEdit{AssignTo: &remarkEdit, Text: order.Remark, ColumnSpan: 7},
			}},
			TableView{
				AssignTo:         &table,
				Model:            []approveLine{},
				AlternatingRowBG: true,
				StretchFactor:    1,
				Columns: []TableViewColumn{
					{Title: "序", DataMember: "Index", Width: 42},
					{Title: "型号", DataMember: "Model", Width: 130},
					{Title: "物料名称", DataMember: "Name", Width: 160},
					{Title: "差异", DataMember: "Diff", Width: 85},
					{Title: "实交数量", DataMember: "QtyText", Width: 100},
					{Title: "单价", DataMember: "PriceText", Width: 90},
					{Title: "参考价来源", DataMember: "RefHint", Width: 165},
					{Title: "计税", DataMember: "TaxLabel", Width: 55},
					{Title: "小计", DataMember: "Subtotal", Width: 95},
				},
				OnItemActivated: editLine,
			},
			Label{AssignTo: &summaryLabel, Text: "正在加载物料与客户参考价……", Font: Font{Bold: true}},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				PushButton{Text: "编辑选中行", OnClicked: editLine},
				HSpacer{},
				PushButton{Text: "取消", OnClicked: func() { dlg.Cancel() }},
				PushButton{AssignTo: &rejectBtn, Text: "退回重签", Visible: canReject},
				PushButton{AssignTo: &approveBtn, Text: "审核通过并入账"},
			}},
		},
	}.Create(owner)
	if err != nil {
		walk.MsgBox(owner, "核价窗口错误", err.Error(), walk.MsgBoxIconError)
		return false
	}

	guardedGo(func() {
		mats, mErr := client.OutboundMaterials(context.Background(), order.Code)
		if mErr != nil {
			safeSync(dlg, func() { summaryLabel.SetText("加载物料失败：" + requestFailureText(mErr)) })
			return
		}
		matIDs := make([]string, 0, len(mats))
		for _, m := range mats {
			matIDs = append(matIDs, m.MaterialID)
		}
		refMap := make(map[string]api.MaterialLatestPriceItem, len(matIDs))
		if order.CustomerID != "" && len(matIDs) > 0 {
			if refs, rErr := client.LatestMaterialPrices(context.Background(), order.CustomerID, matIDs); rErr == nil {
				for _, r := range refs {
					refMap[r.MaterialID] = r
				}
			}
		}
		safeSync(dlg, func() {
			planned := make(map[string]float64, len(order.DispatchMaterials))
			for _, d := range order.DispatchMaterials {
				planned[d.MaterialID] = d.Quantity
			}
			hasSnap := len(order.DispatchMaterials) > 0
			defaultTax := "tax_included"
			if order.TaxMode == "tax_excluded" {
				defaultTax = "tax_excluded"
			}
			lines = make([]approveLine, 0, len(mats))
			for _, m := range mats {
				price := m.Price
				refHint := "暂无历史价(可暂填0)"
				if r, ok := refMap[m.MaterialID]; ok && r.HasPrice && r.Price > 0 {
					src := "历史价"
					if r.SourceType == "material_quote" {
						src = "报价单"
					}
					refHint = fmt.Sprintf("%s ¥%.3f", src, r.Price)
					if price <= 0 && order.Type != "赠品出库" {
						price = r.Price
					}
				}
				tm := m.TaxMode
				if tm == "" {
					tm = defaultTax
				}
				pq, hasP := planned[m.MaterialID]
				if !hasSnap {
					pq = m.Quantity
					hasP = true
				}
				lines = append(lines, approveLine{
					MaterialID: m.MaterialID, Name: m.Name, Model: m.Model, Unit: m.Unit,
					PlannedQty: pq, HasPlanned: hasP, Qty: m.Quantity, Price: price,
					TaxMode: tm, RefHint: refHint,
				})
			}
			refreshTable()
		})
	})

	rejectBtn.Clicked().Attach(func() {
		reason, ok := promptRejectReason(dlg)
		if !ok {
			return
		}
		rejectBtn.SetEnabled(false)
		approveBtn.SetEnabled(false)
		guardedGo(func() {
			rErr := client.FinanceRejectOutbound(context.Background(), api.OutboundFinanceRejectRequest{
				Code: order.Code, RevisionNo: order.RevisionNo, Reason: reason,
			})
			safeSync(dlg, func() {
				if rErr != nil {
					rejectBtn.SetEnabled(true)
					approveBtn.SetEnabled(true)
					walk.MsgBox(dlg, "退回失败", requestFailureText(rErr), walk.MsgBoxIconWarning)
					return
				}
				success = true
				dlg.Accept()
			})
		})
	})

	approveBtn.Clicked().Attach(func() {
		if len(lines) == 0 {
			return
		}
		carrierCost, cErr := parseNonNegativeNumber(carrierEdit.Text(), "运费")
		if cErr != nil {
			walk.MsgBox(dlg, "运费错误", cErr.Error(), walk.MsgBoxIconWarning)
			return
		}
		otherCost, oErr := parseNonNegativeNumber(otherEdit.Text(), "其他费用")
		if oErr != nil {
			walk.MsgBox(dlg, "其他费用错误", oErr.Error(), walk.MsgBoxIconWarning)
			return
		}
		taxMode := "tax_excluded"
		if taxCheck.Checked() {
			taxMode = "tax_included"
		}
		reqMats := make([]api.OutboundCorrectMaterial, 0, len(lines))
		for _, l := range lines {
			reqMats = append(reqMats, api.OutboundCorrectMaterial{
				MaterialID: l.MaterialID, Quantity: l.Qty, Price: l.Price, TaxMode: l.TaxMode,
			})
		}
		if walk.MsgBox(dlg, "确认核价入账", fmt.Sprintf("确认审核通过并入账？\r\n%s", summaryLabel.Text()), walk.MsgBoxYesNo|walk.MsgBoxIconQuestion) != walk.DlgCmdYes {
			return
		}
		approveBtn.SetEnabled(false)
		rejectBtn.SetEnabled(false)
		req := api.OutboundFinanceApproveRequest{
			Code:        order.Code,
			RevisionNo:  order.RevisionNo,
			Type:        strings.TrimSpace(typeCombo.Text()),
			TaxMode:     taxMode,
			CarrierCost: carrierCost,
			OtherCost:   otherCost,
			Remark:      strings.TrimSpace(remarkEdit.Text()),
			Materials:   reqMats,
		}
		guardedGo(func() {
			aErr := client.FinanceApproveOutbound(context.Background(), req)
			safeSync(dlg, func() {
				if aErr != nil {
					approveBtn.SetEnabled(true)
					rejectBtn.SetEnabled(true)
					walk.MsgBox(dlg, "核价入账失败", requestFailureText(aErr), walk.MsgBoxIconWarning)
					return
				}
				success = true
				dlg.Accept()
			})
		})
	})

	dlg.Run()
	return success
}

func promptRejectReason(owner walk.Form) (string, bool) {
	var dlg *walk.Dialog
	var edit *walk.LineEdit
	var reason string
	var accepted bool
	if err := (Dialog{
		AssignTo: &dlg,
		Title:    "退回重签",
		MinSize:  Size{Width: 420, Height: 170},
		Layout:   VBox{Margins: Margins{Left: 16, Top: 14, Right: 16, Bottom: 14}, Spacing: 10},
		Children: []Widget{
			Label{Text: "请填写退回原因（发货员在三端可见）："},
			LineEdit{AssignTo: &edit, CueBanner: "例如：签字回单照片模糊，请重拍"},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				HSpacer{},
				PushButton{Text: "取消", OnClicked: func() { dlg.Cancel() }},
				PushButton{Text: "确认退回", OnClicked: func() {
					v := strings.TrimSpace(edit.Text())
					if v == "" {
						walk.MsgBox(dlg, "提示", "退回原因不能为空", walk.MsgBoxIconWarning)
						return
					}
					reason = v
					accepted = true
					dlg.Accept()
				}},
			}},
		},
	}).Create(owner); err != nil {
		return "", false
	}
	dlg.Run()
	return reason, accepted
}

func maxInt(a, b int) int {
	if a > b {
		return a
	}
	return b
}

func parseOperationTime(text string) (int64, error) {
	value, err := time.ParseInLocation("2006-01-02 15:04:05", strings.TrimSpace(text), businessLocation())
	if err != nil {
		return 0, fmt.Errorf("请使用 YYYY-MM-DD HH:mm:ss")
	}
	return value.Unix(), nil
}

func verifyOutboundStatus(client *api.Client, code, expected string) error {
	order, err := client.FindOutboundByCode(context.Background(), code)
	if err != nil {
		return err
	}
	if strings.TrimSpace(order.Status) != expected {
		return fmt.Errorf("服务端状态为“%s”，未变为“%s”", order.Status, expected)
	}
	return nil
}

func unknownWriteResultMessage(err error) string {
	return fmt.Sprintf("请求未拿到明确响应（%s）。\r\n\r\n服务端可能已经完成写入，客户端不会自动重试。请先刷新列表核对最新状态，确认未变更后再决定是否重新提交。", requestFailureText(err))
}
