package ui

import (
	"context"
	"fmt"
	"path/filepath"
	"strings"
	"time"

	"github.com/lxn/walk"
	. "github.com/lxn/walk/declarative"

	"zhengshi-wms-windowsapp/internal/api"
)

func (ui *mainUI) departSelectedOutbound() {
	order, ok := ui.selectedOutbound()
	if !ok {
		return
	}
	ui.setOutboundOperationBusy(true, "正在加载承运商选项……")
	guardedGo(func() {
		carriers, err := ui.session.Client.Carriers(context.Background())
		safeSync(ui.window, func() {
			ui.setOutboundOperationBusy(false, "")
			if err != nil {
				walk.MsgBox(ui.window, "承运商加载失败", "仍可不选择承运商继续出库：\r\n"+err.Error(), walk.MsgBoxIconWarning)
				carriers = nil
			}
			ShowOutboundDeparture(ui.window, ui.session.Client, order, carriers)
			ui.loadOutbound()
		})
	})
}

func ShowOutboundDeparture(owner walk.Form, client *api.Client, order api.OutboundOrder, carriers []api.Carrier) bool {
	var dlg *walk.Dialog
	var timeEdit, carrierCostEdit, otherCostEdit *walk.LineEdit
	var carrierCombo *walk.ComboBox
	var submit *walk.PushButton
	labels := make([]string, 1, len(carriers)+1)
	labels[0] = "不选择承运商"
	for _, carrier := range carriers {
		labels = append(labels, businessOptionLabel(carrier.Name, carrier.Code))
	}
	var success bool
	err := Dialog{
		AssignTo: &dlg,
		Title:    "确认出库 - " + order.Code,
		MinSize:  Size{Width: 580, Height: 360},
		Size:     Size{Width: 640, Height: 410},
		Layout:   VBox{Margins: Margins{Left: 18, Top: 16, Right: 18, Bottom: 16}, Spacing: 10},
		Children: []Widget{
			Label{Text: "线上写操作", Font: Font{Bold: true}, TextColor: walk.RGB(190, 45, 35)},
			Composite{Layout: Grid{Columns: 2, Spacing: 8}, Children: []Widget{
				Label{Text: "出库时间"},
				LineEdit{AssignTo: &timeEdit, Text: time.Now().In(businessLocation()).Format("2006-01-02 15:04:05")},
				Label{Text: "承运商"},
				ComboBox{AssignTo: &carrierCombo, Model: labels, CurrentIndex: 0},
				Label{Text: "运费"},
				LineEdit{AssignTo: &carrierCostEdit, Text: "0", CueBanner: "非负数字"},
				Label{Text: "其他费用"},
				LineEdit{AssignTo: &otherCostEdit, Text: "0", CueBanner: "非负数字"},
			}},
			Label{Text: "提交后不会自动重试；若网络中断，请返回队列刷新状态。", TextColor: secondaryTextColor()},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				HSpacer{},
				PushButton{Text: "取消", OnClicked: func() { dlg.Cancel() }},
				PushButton{AssignTo: &submit, Text: "核对并提交"},
			}},
		},
	}.Create(owner)
	if err != nil {
		walk.MsgBox(owner, "出库窗口错误", err.Error(), walk.MsgBoxIconError)
		return false
	}
	var submitting bool
	dlg.Closing().Attach(func(canceled *bool, reason walk.CloseReason) {
		if submitting {
			*canceled = true
			walk.MsgBox(dlg, "正在提交", "出库发货请求正在提交中，请等待服务端响应后再关闭。", walk.MsgBoxIconInformation)
		}
	})
	submit.Clicked().Attach(func() {
		if submitting {
			return
		}
		operationTime, parseErr := parseOperationTime(timeEdit.Text())
		if parseErr != nil {
			walk.MsgBox(dlg, "出库时间格式错误", parseErr.Error(), walk.MsgBoxIconWarning)
			return
		}
		carrierCost, numberErr := parseNonNegativeNumber(carrierCostEdit.Text(), "运费")
		if numberErr != nil {
			walk.MsgBox(dlg, "运费格式错误", numberErr.Error(), walk.MsgBoxIconWarning)
			return
		}
		otherCost, numberErr := parseNonNegativeNumber(otherCostEdit.Text(), "其他费用")
		if numberErr != nil {
			walk.MsgBox(dlg, "其他费用格式错误", numberErr.Error(), walk.MsgBoxIconWarning)
			return
		}
		carrierID := ""
		if index := carrierCombo.CurrentIndex() - 1; index >= 0 && index < len(carriers) {
			carrierID = carriers[index].ID
		}
		request := api.OutboundDepartureRequest{
			Code: order.Code, DepartureTime: operationTime, CarrierID: carrierID,
			CarrierCost: carrierCost, OtherCost: otherCost,
		}
		if walk.MsgBox(dlg, "确认线上出库", fmt.Sprintf(
			"出库单：%s\r\n运费：%.2f\r\n其他费用：%.2f\r\n\r\n是否提交？",
			order.Code, carrierCost, otherCost,
		), walk.MsgBoxYesNo|walk.MsgBoxIconWarning) != walk.DlgCmdYes {
			return
		}
		submitting = true
		submit.SetEnabled(false)
		submit.SetText("正在提交，请勿关闭……")
		guardedGo(func() {
			current, preflightErr := client.FindOutboundByCode(context.Background(), order.Code)
			if preflightErr == nil && !canDepartOutbound(current) {
				preflightErr = fmt.Errorf("服务端最新状态为“%s”，已停止提交", current.Status)
			}
			if preflightErr != nil {
				safeSync(dlg, func() {
					submitting = false
					submit.SetEnabled(true)
					submit.SetText("核对并提交")
					walk.MsgBox(dlg, "提交前刷新失败", preflightErr.Error(), walk.MsgBoxIconWarning)
				})
				return
			}
			requestErr := client.DepartOutbound(context.Background(), request)
			var verifyErr error
			if requestErr == nil {
				verifyErr = verifyOutboundStatus(client, order.Code, "已出库")
			}
			safeSync(dlg, func() {
				submitting = false
				if requestErr != nil {
					if isDeterministicClientError(requestErr) {
						submit.SetEnabled(true)
						submit.SetText("核对并提交")
						walk.MsgBox(dlg, "提交未通过", requestErr.Error(), walk.MsgBoxIconWarning)
						return
					}
					walk.MsgBox(dlg, "操作结果未知", unknownWriteResultMessage(requestErr), walk.MsgBoxIconError)
					dlg.Cancel()
					return
				}
				success = true
				if verifyErr != nil {
					walk.MsgBox(dlg, "服务端已受理但回读异常", verifyErr.Error(), walk.MsgBoxIconWarning)
				}
				dlg.Accept()
			})
		})
	})
	dlg.Run()
	return success
}

func (ui *mainUI) receiptSelectedOutbound() {
	order, ok := ui.selectedOutbound()
	if !ok {
		return
	}
	ShowOutboundReceipt(ui.window, ui.session.Client, order)
	ui.loadOutbound()
}

func ShowOutboundReceipt(owner walk.Form, client *api.Client, order api.OutboundOrder) bool {
	var dlg *walk.Dialog
	var timeEdit, fileEdit *walk.LineEdit
	var submit *walk.PushButton
	var filePaths []string
	var success bool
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
	err := Dialog{
		AssignTo: &dlg,
		Title:    "确认签收 - " + order.Code,
		MinSize:  Size{Width: 640, Height: 320},
		Size:     Size{Width: 740, Height: 360},
		Layout:   VBox{Margins: Margins{Left: 18, Top: 16, Right: 18, Bottom: 16}, Spacing: 10},
		Children: []Widget{
			Label{Text: "线上写操作", Font: Font{Bold: true}, TextColor: walk.RGB(190, 45, 35)},
			Composite{Layout: Grid{Columns: 4, Spacing: 8}, Children: []Widget{
				Label{Text: "签收时间"},
				LineEdit{
					AssignTo: &timeEdit, Text: time.Now().In(businessLocation()).Format("2006-01-02 15:04:05"),
					ColumnSpan: 3,
				},
				Label{Text: "签收附件"},
				LineEdit{AssignTo: &fileEdit, ReadOnly: true, CueBanner: "可选，支持多选图片附件"},
				PushButton{Text: "添加图片", OnClicked: func() {
					fileDialog := new(walk.FileDialog)
					fileDialog.Title = "选择签收附件（支持多选）"
					fileDialog.Filter = "图片文件 (*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif"
					ok, openErr := fileDialog.ShowOpenMultiple(dlg)
					if openErr != nil {
						walk.MsgBox(dlg, "无法选择文件", openErr.Error(), walk.MsgBoxIconError)
						return
					}
					if !ok || len(fileDialog.FilePaths) == 0 {
						return
					}
					existing := make(map[string]bool, len(filePaths))
					for _, p := range filePaths {
						existing[p] = true
					}
					for _, p := range fileDialog.FilePaths {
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
			Label{Text: "若选择附件，将依次上传所有图片后提交签收（与原附件自动合并）。写请求不会自动重试。", TextColor: secondaryTextColor()},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				HSpacer{},
				PushButton{Text: "取消", OnClicked: func() { dlg.Cancel() }},
				PushButton{AssignTo: &submit, Text: "核对并提交"},
			}},
		},
	}.Create(owner)
	if err != nil {
		walk.MsgBox(owner, "签收窗口错误", err.Error(), walk.MsgBoxIconError)
		return false
	}
	var submitting bool
	dlg.Closing().Attach(func(canceled *bool, reason walk.CloseReason) {
		if submitting {
			*canceled = true
			walk.MsgBox(dlg, "正在提交", "签收请求正在提交中，请等待服务端响应后再关闭。", walk.MsgBoxIconInformation)
		}
	})
	submit.Clicked().Attach(func() {
		if submitting {
			return
		}
		operationTime, parseErr := parseOperationTime(timeEdit.Text())
		if parseErr != nil {
			walk.MsgBox(dlg, "签收时间格式错误", parseErr.Error(), walk.MsgBoxIconWarning)
			return
		}
		attachment := "无"
		if len(filePaths) > 0 {
			attachment = fmt.Sprintf("%d 张图片", len(filePaths))
		}
		selectedFiles := append([]string(nil), filePaths...)
		if walk.MsgBox(dlg, "确认线上签收", fmt.Sprintf(
			"出库单：%s\r\n签收附件：%s\r\n\r\n是否提交？", order.Code, attachment,
		), walk.MsgBoxYesNo|walk.MsgBoxIconWarning) != walk.DlgCmdYes {
			return
		}
		submitting = true
		submit.SetEnabled(false)
		submit.SetText("正在提交，请勿关闭……")
		guardedGo(func() {
			current, preflightErr := client.FindOutboundByCode(context.Background(), order.Code)
			if preflightErr == nil && !canReceiptOutbound(current) {
				preflightErr = fmt.Errorf("服务端最新状态为“%s”，已停止提交", current.Status)
			}
			if preflightErr != nil {
				safeSync(dlg, func() {
					submitting = false
					submit.SetEnabled(true)
					submit.SetText("核对并提交")
					walk.MsgBox(dlg, "提交前刷新失败", preflightErr.Error(), walk.MsgBoxIconWarning)
				})
				return
			}
			annex := make([]string, 0, len(selectedFiles))
			var requestErr error
			for _, fp := range selectedFiles {
				var imageURL string
				imageURL, requestErr = client.UploadImage(context.Background(), fp)
				if requestErr != nil {
					break
				}
				annex = append(annex, imageURL)
			}
			if requestErr == nil {
				requestErr = client.ReceiptOutbound(context.Background(), api.OutboundReceiptRequest{
					Code: order.Code, ReceiptTime: operationTime, Annex: annex,
				})
			}
			var verifyErr error
			if requestErr == nil {
				verifyErr = verifyOutboundStatus(client, order.Code, "已签收")
			}
			safeSync(dlg, func() {
				submitting = false
				if requestErr != nil {
					if isDeterministicClientError(requestErr) {
						submit.SetEnabled(true)
						submit.SetText("核对并提交")
						walk.MsgBox(dlg, "提交未通过", requestErr.Error(), walk.MsgBoxIconWarning)
						return
					}
					walk.MsgBox(dlg, "操作结果未知", unknownWriteResultMessage(requestErr), walk.MsgBoxIconError)
					dlg.Cancel()
					return
				}
				success = true
				if verifyErr != nil {
					walk.MsgBox(dlg, "服务端已受理但回读异常", verifyErr.Error(), walk.MsgBoxIconWarning)
				}
				dlg.Accept()
			})
		})
	})
	dlg.Run()
	return success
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
		return fmt.Errorf("写入已返回成功，但重新查询订单失败：%w", err)
	}
	if order.Status != expected {
		return fmt.Errorf("写入已返回成功，但服务端最新状态为“%s”，预期为“%s”；请人工复核", order.Status, expected)
	}
	return nil
}

func unknownWriteResultMessage(err error) string {
	return "服务端未确认操作完成：\r\n" + err.Error() +
		"\r\n\r\n客户端不会自动重试。窗口关闭后请刷新队列，确认服务端状态后再决定下一步。"
}

func inventoryLocation(inventory api.Inventory) string {
	parts := []string{
		strings.TrimSpace(inventory.WarehouseName),
		strings.TrimSpace(inventory.WarehouseZoneName),
		strings.TrimSpace(inventory.WarehouseRackName),
		strings.TrimSpace(inventory.WarehouseBinName),
	}
	filtered := make([]string, 0, len(parts))
	for _, part := range parts {
		if part != "" {
			filtered = append(filtered, part)
		}
	}
	return strings.Join(filtered, " / ")
}
