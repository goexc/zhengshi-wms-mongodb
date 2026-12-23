package ui

import (
	"context"
	"fmt"
	"strings"
	"sync/atomic"

	"github.com/lxn/walk"
	. "github.com/lxn/walk/declarative"

	"zhengshi-wms-windowsapp/internal/api"
	"zhengshi-wms-windowsapp/internal/config"
)

func canViewInboundPrice(buttons []api.Button) bool {
	return hasButton(buttons, "inbound:price:view") ||
		hasButton(buttons, "inbound:receipt:finance_approve") ||
		hasButton(buttons, "inbound:receipt:revise") ||
		hasButton(buttons, "inbound:receipt:fast")
}

func canEditInbound(receipt api.InboundReceipt) bool {
	return receipt.FinanceStatus == "pending_review" && len(receipt.LockFlags) == 0
}

func canApproveInbound(receipt api.InboundReceipt) bool {
	return receipt.FinanceStatus == "pending_review" && receipt.Type != "生产入库" && len(receipt.LockFlags) == 0
}

func canReviseInbound(receipt api.InboundReceipt) bool {
	return receipt.FinanceStatus != "pending_review" && receipt.Type != "生产入库" && len(receipt.LockFlags) == 0
}

func canDeleteInbound(receipt api.InboundReceipt) bool {
	return len(receipt.LockFlags) == 0 && !receipt.HasLegacyRecords
}

func (ui *mainUI) updateInboundActionButtons() {
	if ui.inboundAdd == nil {
		return
	}
	busy := ui.inboundOperationBusy
	btns := ui.session.Perms.Buttons
	ui.inboundAdd.SetEnabled(!busy && hasButton(btns, "inbound:receipt:add"))
	ui.inboundEdit.SetEnabled(false)
	ui.inboundApprove.SetEnabled(false)
	ui.inboundRevise.SetEnabled(false)
	ui.inboundLock.SetEnabled(false)
	ui.inboundDelete.SetEnabled(false)
	if ui.inboundTable == nil {
		return
	}
	index := ui.inboundTable.CurrentIndex()
	if index < 0 || index >= len(ui.inboundRows) {
		if ui.inboundActionHint != nil {
			ui.inboundActionHint.SetText("选择一张入库单后，可按权限和当前核验状态执行操作。")
		}
		return
	}
	receipt := ui.inboundRows[index]
	canEditPerm := hasButton(btns, "inbound:receipt:edit") || hasButton(btns, "inbound:receipt:add")
	canApprovePerm := hasButton(btns, "inbound:receipt:finance_approve") || hasButton(btns, "inbound:receipt:revise")
	canRevisePerm := hasButton(btns, "inbound:receipt:revise") || hasButton(btns, "inbound:receipt:finance_approve")
	ui.inboundEdit.SetEnabled(!busy && canEditPerm && canEditInbound(receipt))
	ui.inboundApprove.SetEnabled(!busy && canApprovePerm && canApproveInbound(receipt))
	ui.inboundRevise.SetEnabled(!busy && canRevisePerm && canReviseInbound(receipt))
	ui.inboundLock.SetEnabled(!busy && canRevisePerm)
	ui.inboundDelete.SetEnabled(!busy && hasButton(btns, "inbound:receipt:delete") && canDeleteInbound(receipt))
	if ui.inboundActionHint != nil {
		if busy {
			ui.inboundActionHint.SetText("正在同步线上状态或提交操作，请等待完成。")
		} else {
			fin := "已核验入账"
			if receipt.FinanceStatus == "pending_review" {
				fin = "待财务核价"
			}
			hint := fmt.Sprintf("当前选择：%s · %s · %s", receipt.Code, receipt.Type, fin)
			if strings.TrimSpace(receipt.RejectReason) != "" {
				hint += "（退回原因：" + receipt.RejectReason + "）"
			}
			ui.inboundActionHint.SetText(hint)
		}
	}
}

func (ui *mainUI) setInboundOperationBusy(busy bool) {
	ui.inboundOperationBusy = busy
	ui.updateInboundActionButtons()
}

func (ui *mainUI) approveSelectedInbound() {
	receipt, ok := ui.selectedInbound()
	if !ok {
		return
	}
	if !canApproveInbound(receipt) {
		walk.MsgBox(ui.window, "当前不可核价", "只有未锁定的待财务核价入库单可执行核价入账。", walk.MsgBoxIconWarning)
		return
	}
	ui.setInboundOperationBusy(true)
	guardedGo(func() {
		current, found, err := ui.session.Client.FindInboundReceipt(context.Background(), receipt.ID, receipt.Code)
		ui.window.Synchronize(func() {
			ui.setInboundOperationBusy(false)
			switch {
			case err != nil:
				walk.MsgBox(ui.window, "核价前读取失败", err.Error(), walk.MsgBoxIconError)
			case !found:
				walk.MsgBox(ui.window, "入库单不存在", "该入库单可能已被删除，请刷新列表。", walk.MsgBoxIconWarning)
				ui.loadInbound()
			case !canApproveInbound(current):
				walk.MsgBox(ui.window, "状态已变化", "该入库单已完成核验或已锁定。", walk.MsgBoxIconWarning)
				ui.loadInbound()
			default:
				if showInboundFinanceApproveDialog(ui.window, ui.session.Client, config.ImageBaseURL(), current) {
					ui.loadInbound()
					ui.loadDashboard()
				}
			}
		})
	})
}

func showInboundFinanceApproveDialog(owner walk.Form, client *api.Client, imageBaseURL string, receipt api.InboundReceipt) bool {
	var dlg *walk.Dialog
	var taxCombo *walk.ComboBox
	var carrierCostEdit, otherCostEdit, remarkEdit *walk.LineEdit
	var info *walk.Label
	var approveBtn, rejectBtn, cancelBtn *walk.PushButton
	var priceEdits []*walk.LineEdit
	var qtyEdits []*walk.LineEdit
	var changed, busy bool
	var closed atomic.Bool
	ctx, cancel := context.WithCancel(context.Background())

	isReturn := receipt.Type == "退货入库"
	matWidgets := make([]Widget, 0, len(receipt.Materials)*4+4)
	matWidgets = append(matWidgets,
		Label{Text: "物料 / 型号", Font: Font{Bold: true}},
		Label{Text: "实收数量 *", Font: Font{Bold: true}},
		Label{Text: "核定单价（0为暂未定价）", Font: Font{Bold: true}},
		Label{Text: "单位", Font: Font{Bold: true}},
	)
	priceEdits = make([]*walk.LineEdit, len(receipt.Materials))
	qtyEdits = make([]*walk.LineEdit, len(receipt.Materials))
	for i, m := range receipt.Materials {
		idx := i
		q := m.Quantity
		if q <= 0 {
			q = m.ActualQuantity
		}
		if q <= 0 {
			q = m.EstimatedQuantity
		}
		matWidgets = append(matWidgets,
			Label{Text: fmt.Sprintf("%d. %s / %s", idx+1, m.Name, displayMaterialValue(m.Model))},
			LineEdit{AssignTo: &qtyEdits[idx], Text: fmt.Sprintf("%g", q), MinSize: Size{Width: 100, Height: 26}},
			LineEdit{AssignTo: &priceEdits[idx], Text: fmt.Sprintf("%g", m.Price), MinSize: Size{Width: 110, Height: 26}},
			Label{Text: m.Unit},
		)
	}

	taxIdx := 0
	if receipt.TaxMode == "tax_excluded" {
		taxIdx = 1
	}
	business := receipt.SupplierName
	if isReturn {
		business = receipt.CustomerName
	}
	ledgerHint := "全定价核验通过后自动增加供应商应付（仅计物料金额，不含第三方运费）。"
	if isReturn {
		ledgerHint = "全定价核验通过后自动冲减客户应收。"
	}

	err := Dialog{
		AssignTo: &dlg,
		Title:    "财务核价入账 - " + receipt.Code,
		MinSize:  Size{Width: 740, Height: 520},
		Size:     Size{Width: 860, Height: 620},
		Layout:   VBox{Margins: Margins{Left: 14, Top: 14, Right: 14, Bottom: 12}, Spacing: 10},
		Children: []Widget{
			Label{Text: fmt.Sprintf("单号：%s  |  类型：%s  |  往来单位：%s", receipt.Code, receipt.Type, displayMaterialValue(business)), Font: Font{Bold: true}},
			Label{Text: ledgerHint, TextColor: secondaryTextColor()},
			GroupBox{
				Title:  "财务设置",
				Layout: Grid{Columns: 6, Margins: Margins{Left: 10, Top: 8, Right: 10, Bottom: 10}, Spacing: 8},
				Children: []Widget{
					Label{Text: "计税方式"},
					ComboBox{AssignTo: &taxCombo, Model: []string{"含税（入开票池）", "未税（不入票池）"}, CurrentIndex: taxIdx},
					Label{Text: "运费(独立)"},
					LineEdit{AssignTo: &carrierCostEdit, Text: fmt.Sprintf("%g", receipt.CarrierCost)},
					Label{Text: "其他费用"},
					LineEdit{AssignTo: &otherCostEdit, Text: fmt.Sprintf("%g", receipt.OtherCost)},
					Label{Text: "备注"},
					LineEdit{AssignTo: &remarkEdit, ColumnSpan: 5, Text: receipt.Remark},
				},
			},
			ScrollView{
				StretchFactor: 1,
				Layout:        VBox{MarginsZero: true},
				Children: []Widget{
					GroupBox{
						Title:  "物料核价明细（已自动尝试带出历史参考价）",
						Layout: Grid{Columns: 4, Margins: Margins{Left: 10, Top: 8, Right: 10, Bottom: 10}, Spacing: 6},
						Children: matWidgets,
					},
				},
			},
			Label{AssignTo: &info, Text: "正在读取历史参考单价……", TextColor: secondaryTextColor()},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				PushButton{
					Text: fmt.Sprintf("查看送货单附件 (%d)", len(receipt.Annex)), Enabled: len(receipt.Annex) > 0,
					OnClicked: func() {
						ShowOrderAttachments(dlg, client, imageBaseURL, "入库单 "+receipt.Code, receipt.Annex)
					},
				},
				PushButton{AssignTo: &rejectBtn, Text: "退回待修改", MinSize: Size{Width: 96, Height: 30}},
				HSpacer{},
				PushButton{AssignTo: &cancelBtn, Text: "取消", MinSize: Size{Width: 80, Height: 30}, OnClicked: func() { dlg.Cancel() }},
				PushButton{AssignTo: &approveBtn, Text: "核价通过并入账", MinSize: Size{Width: 130, Height: 30}},
			}},
		},
	}.Create(owner)
	if err != nil {
		cancel()
		walk.MsgBox(owner, "无法打开核价窗口", err.Error(), walk.MsgBoxIconError)
		return false
	}
	dlg.Disposing().Attach(func() { closed.Store(true); cancel() })

	// 后台拉取参考价自动回填
	guardedGo(func() {
		ids := make([]string, 0, len(receipt.Materials))
		for _, m := range receipt.Materials {
			ids = append(ids, m.ID)
		}
		refs, refErr := client.InboundLatestPrices(ctx, api.InboundLatestPricesRequest{
			Type: receipt.Type, SupplierID: receipt.SupplierID, CustomerID: receipt.CustomerID, MaterialIDs: ids,
		})
		if ctx.Err() != nil || closed.Load() {
			return
		}
		dlg.Synchronize(func() {
			if closed.Load() {
				return
			}
			if refErr != nil {
				info.SetText("参考价加载失败（可手工录入）：" + refErr.Error())
				return
			}
			refMap := make(map[string]api.InboundLatestPriceItem, len(refs))
			for _, r := range refs {
				refMap[r.MaterialID] = r
			}
			filled := 0
			for i, m := range receipt.Materials {
				if ref, ok := refMap[m.ID]; ok && ref.Price > 0 && strings.TrimSpace(priceEdits[i].Text()) == "0" {
					priceEdits[i].SetText(fmt.Sprintf("%g", ref.Price))
					filled++
				}
			}
			if filled > 0 {
				info.SetText(fmt.Sprintf("已自动回填 %d 项历史参考单价，请核对后入账。", filled))
			} else {
				info.SetText("请核对数量与单价后点击「核价通过并入账」。")
			}
		})
	})

	rejectBtn.Clicked().Attach(func() {
		if busy {
			return
		}
		reason, ok := promptTextReason(dlg, "退回待修改", "请填写退回原因（将提示仓管人员核改）：")
		if !ok {
			return
		}
		busy = true
		approveBtn.SetEnabled(false)
		rejectBtn.SetEnabled(false)
		info.SetText("正在提交退回……")
		guardedGo(func() {
			reqErr := client.FinanceRejectInbound(ctx, api.InboundFinanceRejectRequest{
				ID: receipt.ID, RevisionNo: receipt.RevisionNo, Reason: reason,
			})
			if ctx.Err() != nil || closed.Load() {
				return
			}
			dlg.Synchronize(func() {
				busy = false
				if reqErr != nil {
					approveBtn.SetEnabled(true)
					rejectBtn.SetEnabled(true)
					info.SetText("退回失败：" + reqErr.Error())
					return
				}
				changed = true
				walk.MsgBox(dlg, "已退回待修改", "已记录退回原因，请通知仓管修改。", walk.MsgBoxIconInformation)
				dlg.Accept()
			})
		})
	})

	approveBtn.Clicked().Attach(func() {
		if busy {
			return
		}
		carrierCost, err := parseNonNegativeNumber(carrierCostEdit.Text(), "运费")
		if err != nil {
			info.SetText(err.Error())
			return
		}
		otherCost, err := parseNonNegativeNumber(otherCostEdit.Text(), "其他费用")
		if err != nil {
			info.SetText(err.Error())
			return
		}
		taxMode := "tax_included"
		if taxCombo.CurrentIndex() == 1 {
			taxMode = "tax_excluded"
		}
		matReqs := make([]api.InboundPricedMaterial, 0, len(receipt.Materials))
		totalAmt := 0.0
		for i, m := range receipt.Materials {
			q, err := parsePositiveInboundNumber(qtyEdits[i].Text(), m.Name+"数量", false)
			if err != nil {
				info.SetText(err.Error())
				return
			}
			p, err := parsePositiveInboundNumber(priceEdits[i].Text(), m.Name+"单价", true)
			if err != nil {
				info.SetText(err.Error())
				return
			}
			totalAmt += q * p
			matReqs = append(matReqs, api.InboundPricedMaterial{
				MaterialID: m.ID, Quantity: q, Price: p, TaxMode: taxMode,
			})
		}
		confirmMsg := fmt.Sprintf("入库单：%s\r\n物料总额：￥%.2f\r\n\r\n确认核价通过并入账？", receipt.Code, totalAmt)
		if walk.MsgBox(dlg, "确认核价入账", confirmMsg, walk.MsgBoxYesNo|walk.MsgBoxIconQuestion) != walk.DlgCmdYes {
			return
		}
		busy = true
		approveBtn.SetEnabled(false)
		rejectBtn.SetEnabled(false)
		cancelBtn.SetEnabled(false)
		info.SetText("正在提交财务核价入账……")
		guardedGo(func() {
			reqErr := client.FinanceApproveInbound(ctx, api.InboundFinanceApproveRequest{
				ID:          receipt.ID,
				RevisionNo:  receipt.RevisionNo,
				Type:        receipt.Type,
				SupplierID:  receipt.SupplierID,
				CustomerID:  receipt.CustomerID,
				TaxMode:     taxMode,
				CarrierCost: carrierCost,
				OtherCost:   otherCost,
				Remark:      strings.TrimSpace(remarkEdit.Text()),
				Materials:   matReqs,
			})
			if ctx.Err() != nil || closed.Load() {
				return
			}
			dlg.Synchronize(func() {
				busy = false
				if reqErr != nil {
					approveBtn.SetEnabled(true)
					rejectBtn.SetEnabled(true)
					cancelBtn.SetEnabled(true)
					info.SetText("核价失败：" + reqErr.Error())
					return
				}
				changed = true
				walk.MsgBox(dlg, "核价成功", "入库单已完成财务核验与往来记账。", walk.MsgBoxIconInformation)
				dlg.Accept()
			})
		})
	})

	dlg.Run()
	return changed
}

func (ui *mainUI) reviseSelectedInbound() {
	receipt, ok := ui.selectedInbound()
	if !ok {
		return
	}
	if !canReviseInbound(receipt) {
		walk.MsgBox(ui.window, "当前不可调价", "仅未锁定的已核验入库单可调价。", walk.MsgBoxIconWarning)
		return
	}
	if showInboundReviseDialog(ui.window, ui.session.Client, receipt) {
		ui.loadInbound()
		ui.loadDashboard()
	}
}

func showInboundReviseDialog(owner walk.Form, client *api.Client, receipt api.InboundReceipt) bool {
	var dlg *walk.Dialog
	var taxCombo *walk.ComboBox
	var reasonEdit *walk.LineEdit
	var info *walk.Label
	var saveBtn, cancelBtn *walk.PushButton
	var priceEdits []*walk.LineEdit
	var changed, busy bool
	var closed atomic.Bool
	ctx, cancel := context.WithCancel(context.Background())

	matWidgets := make([]Widget, 0, len(receipt.Materials)*3+3)
	matWidgets = append(matWidgets,
		Label{Text: "物料 / 型号", Font: Font{Bold: true}},
		Label{Text: "实收数量", Font: Font{Bold: true}},
		Label{Text: "新单价", Font: Font{Bold: true}},
	)
	priceEdits = make([]*walk.LineEdit, len(receipt.Materials))
	for i, m := range receipt.Materials {
		idx := i
		q := m.Quantity
		if q <= 0 {
			q = m.ActualQuantity
		}
		if q <= 0 {
			q = m.EstimatedQuantity
		}
		matWidgets = append(matWidgets,
			Label{Text: fmt.Sprintf("%d. %s / %s", idx+1, m.Name, displayMaterialValue(m.Model))},
			Label{Text: fmt.Sprintf("%g %s", q, m.Unit)},
			LineEdit{AssignTo: &priceEdits[idx], Text: fmt.Sprintf("%g", m.Price), MinSize: Size{Width: 110, Height: 26}},
		)
	}
	taxIdx := 0
	if receipt.TaxMode == "tax_excluded" {
		taxIdx = 1
	}

	err := Dialog{
		AssignTo: &dlg,
		Title:    "入库单调价与计税修正 - " + receipt.Code,
		MinSize:  Size{Width: 640, Height: 440},
		Size:     Size{Width: 740, Height: 520},
		Layout:   VBox{Margins: Margins{Left: 14, Top: 14, Right: 14, Bottom: 12}, Spacing: 10},
		Children: []Widget{
			Label{Text: "调价会同步更新开票池并自动追加供应商应付调差 / 客户应收调差。", TextColor: secondaryTextColor()},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				Label{Text: "计税方式"},
				ComboBox{AssignTo: &taxCombo, Model: []string{"含税（入开票池）", "未税（不入票池）"}, CurrentIndex: taxIdx, MinSize: Size{Width: 170}},
				Label{Text: "调价原因"},
				LineEdit{AssignTo: &reasonEdit, CueBanner: "可选", StretchFactor: 1},
			}},
			ScrollView{
				StretchFactor: 1,
				Layout:        VBox{MarginsZero: true},
				Children: []Widget{
					GroupBox{
						Title:  "物料单价",
						Layout: Grid{Columns: 3, Margins: Margins{Left: 10, Top: 8, Right: 10, Bottom: 10}, Spacing: 6},
						Children: matWidgets,
					},
				},
			},
			Label{AssignTo: &info, Text: "请核对调整后的单价与计税方式。", TextColor: secondaryTextColor()},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				HSpacer{},
				PushButton{AssignTo: &cancelBtn, Text: "取消", MinSize: Size{Width: 80, Height: 30}, OnClicked: func() { dlg.Cancel() }},
				PushButton{AssignTo: &saveBtn, Text: "保存调价", MinSize: Size{Width: 100, Height: 30}},
			}},
		},
	}.Create(owner)
	if err != nil {
		cancel()
		walk.MsgBox(owner, "无法打开调价窗口", err.Error(), walk.MsgBoxIconError)
		return false
	}
	dlg.Disposing().Attach(func() { closed.Store(true); cancel() })

	saveBtn.Clicked().Attach(func() {
		if busy {
			return
		}
		taxMode := "tax_included"
		if taxCombo.CurrentIndex() == 1 {
			taxMode = "tax_excluded"
		}
		mats := make([]api.InboundReviseMaterial, 0, len(receipt.Materials))
		for i, m := range receipt.Materials {
			p, parseErr := parsePositiveInboundNumber(priceEdits[i].Text(), m.Name+"单价", true)
			if parseErr != nil {
				info.SetText(parseErr.Error())
				return
			}
			mats = append(mats, api.InboundReviseMaterial{Index: m.Index, ID: m.ID, Price: p, TaxMode: taxMode})
		}
		busy = true
		saveBtn.SetEnabled(false)
		info.SetText("正在提交调价……")
		guardedGo(func() {
			reqErr := client.ReviseInbound(ctx, api.InboundReviseRequest{
				ID: receipt.ID, RevisionNo: receipt.RevisionNo, TaxMode: taxMode,
				Reason: strings.TrimSpace(reasonEdit.Text()), Materials: mats,
			})
			if ctx.Err() != nil || closed.Load() {
				return
			}
			dlg.Synchronize(func() {
				busy = false
				if reqErr != nil {
					saveBtn.SetEnabled(true)
					info.SetText("调价失败：" + reqErr.Error())
					return
				}
				changed = true
				walk.MsgBox(dlg, "调价成功", "入库单单价与往来调差已更新。", walk.MsgBoxIconInformation)
				dlg.Accept()
			})
		})
	})
	dlg.Run()
	return changed
}

func (ui *mainUI) lockSelectedInbound() {
	receipt, ok := ui.selectedInbound()
	if !ok {
		return
	}
	isLocked := len(receipt.LockFlags) > 0
	if !isLocked {
		if walk.MsgBox(ui.window, "锁定入库单", fmt.Sprintf("确认将入库单 %s 标记锁定（已对账）？锁定后将禁止改价、修正或删除。", receipt.Code), walk.MsgBoxYesNo|walk.MsgBoxIconQuestion) != walk.DlgCmdYes {
			return
		}
		ui.setInboundOperationBusy(true)
		guardedGo(func() {
			err := ui.session.Client.LockInbound(context.Background(), api.DocumentLockRequest{
				IDs: []string{receipt.ID}, Action: "lock", Flags: []string{"reconciled"}, Remark: "桌面端锁定",
			})
			ui.window.Synchronize(func() {
				ui.setInboundOperationBusy(false)
				if err != nil {
					walk.MsgBox(ui.window, "锁定失败", err.Error(), walk.MsgBoxIconError)
					return
				}
				ui.notifyStatusSuccess("入库单已锁定。")
				ui.loadInbound()
			})
		})
		return
	}
	reason, ok := promptTextReason(ui.window, "解锁入库单 - "+receipt.Code, "请输入解锁原因（必填）：")
	if !ok {
		return
	}
	ui.setInboundOperationBusy(true)
	guardedGo(func() {
		err := ui.session.Client.LockInbound(context.Background(), api.DocumentLockRequest{
			IDs: []string{receipt.ID}, Action: "unlock", Remark: reason,
		})
		ui.window.Synchronize(func() {
			ui.setInboundOperationBusy(false)
			if err != nil {
				walk.MsgBox(ui.window, "解锁失败", err.Error(), walk.MsgBoxIconError)
				return
			}
			ui.notifyStatusSuccess("入库单已解锁。")
			ui.loadInbound()
		})
	})
}

func (ui *mainUI) deleteSelectedInbound() {
	receipt, ok := ui.selectedInbound()
	if !ok {
		return
	}
	if !hasButton(ui.session.Perms.Buttons, "inbound:receipt:delete") || !canDeleteInbound(receipt) {
		walk.MsgBox(ui.window, "当前不可删除", "已锁定或关联历史分批记录的入库单禁止直接删除。", walk.MsgBoxIconWarning)
		return
	}
	ui.setInboundOperationBusy(true)
	ui.inboundActionHint.SetText("正在读取删除影响预览……")
	guardedGo(func() {
		preview, err := ui.session.Client.PreviewDeleteInbound(context.Background(), receipt.ID)
		ui.window.Synchronize(func() {
			ui.setInboundOperationBusy(false)
			if err != nil {
				walk.MsgBox(ui.window, "删除预览失败", err.Error(), walk.MsgBoxIconError)
				return
			}
			if !preview.Allowed {
				walk.MsgBox(ui.window, "禁止删除", preview.BlockReason, walk.MsgBoxIconWarning)
				return
			}
			balLabel := "供应商应付"
			if preview.PartnerType == "customer" {
				balLabel = "客户应收"
			}
			msg := fmt.Sprintf(
				"入库单：%s（%s）\r\n往来单位：%s\r\n将移除关联流水：%d 条（影响金额：%.2f）\r\n%s余额：%.2f → %.2f\r\n\r\n手工付款/回款流水不受影响。确认永久删除？",
				preview.Code, preview.Type, displayMaterialValue(preview.PartnerName),
				preview.TransactionCount, preview.LedgerImpact,
				balLabel, preview.BalanceBefore, preview.BalanceAfter,
			)
			if walk.MsgBox(ui.window, "确认删除入库单", msg, walk.MsgBoxYesNo|walk.MsgBoxIconWarning) != walk.DlgCmdYes {
				return
			}
			ui.executeInboundDelete(receipt, preview.PreviewToken)
		})
	})
}

func (ui *mainUI) executeInboundDelete(receipt api.InboundReceipt, previewToken string) {
	ui.setInboundOperationBusy(true)
	ui.inboundActionHint.SetText("正在删除入库单并回滚关联流水……")
	guardedGo(func() {
		err := ui.session.Client.DeleteInboundReceiptWithToken(context.Background(), receipt.ID, previewToken)
		ui.window.Synchronize(func() {
			ui.setInboundOperationBusy(false)
			if err != nil {
				walk.MsgBox(ui.window, "删除失败", err.Error(), walk.MsgBoxIconError)
				return
			}
			ui.notifyStatusSuccess("入库单已删除，关联应付/退货流水已同步重算。")
			ui.loadInbound()
			ui.loadDashboard()
		})
	})
}

func promptTextReason(owner walk.Form, title, labelText string) (string, bool) {
	var dlg *walk.Dialog
	var edit *walk.LineEdit
	var info *walk.Label
	var result string
	var ok bool
	err := Dialog{
		AssignTo: &dlg,
		Title:    title,
		MinSize:  Size{Width: 460, Height: 180},
		Layout:   VBox{Margins: Margins{Left: 14, Top: 14, Right: 14, Bottom: 12}, Spacing: 8},
		Children: []Widget{
			Label{Text: labelText},
			LineEdit{AssignTo: &edit, CueBanner: "请填写具体原因"},
			Label{AssignTo: &info, TextColor: secondaryTextColor()},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				HSpacer{},
				PushButton{Text: "取消", OnClicked: func() { dlg.Cancel() }},
				PushButton{Text: "确认", OnClicked: func() {
					v := strings.TrimSpace(edit.Text())
					if v == "" {
						info.SetText("原因不能为空")
						return
					}
					result = v
					ok = true
					dlg.Accept()
				}},
			}},
		},
	}.Create(owner)
	if err != nil {
		return "", false
	}
	dlg.Run()
	return result, ok
}
