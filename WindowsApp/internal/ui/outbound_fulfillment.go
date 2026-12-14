package ui

import (
	"context"
	"fmt"
	"time"

	"github.com/lxn/walk"
	. "github.com/lxn/walk/declarative"

	"zhengshi-wms-windowsapp/internal/api"
)

func (ui *mainUI) pickSelectedOutbound() {
	order, ok := ui.selectedOutbound()
	if !ok {
		return
	}
	showOutboundTimeAction(
		ui.window, ui.session.Client, order, "确认拣货", "拣货时间", "待拣货", "已拣货",
		canPickOutbound,
		func(ctx context.Context, operationTime int64) error {
			return ui.session.Client.PickOutbound(ctx, api.OutboundPickRequest{Code: order.Code, PickingTime: operationTime})
		},
	)
	ui.loadOutbound()
}

func (ui *mainUI) packSelectedOutbound() {
	order, ok := ui.selectedOutbound()
	if !ok {
		return
	}
	showOutboundTimeAction(
		ui.window, ui.session.Client, order, "确认打包", "打包时间", order.Status, "已打包",
		canPackOutbound,
		func(ctx context.Context, operationTime int64) error {
			return ui.session.Client.PackOutbound(ctx, api.OutboundPackRequest{Code: order.Code, PackingTime: operationTime})
		},
	)
	ui.loadOutbound()
}

func showOutboundTimeAction(
	owner walk.Form,
	client *api.Client,
	order api.OutboundOrder,
	title, timeLabel, expectedDescription, targetStatus string,
	valid func(api.OutboundOrder) bool,
	execute func(context.Context, int64) error,
) bool {
	var dlg *walk.Dialog
	var timeEdit *walk.LineEdit
	var submit *walk.PushButton
	var success bool
	err := Dialog{
		AssignTo: &dlg,
		Title:    title + " - " + order.Code,
		MinSize:  Size{Width: 520, Height: 250},
		Size:     Size{Width: 560, Height: 280},
		Layout:   VBox{Margins: Margins{Left: 18, Top: 16, Right: 18, Bottom: 16}, Spacing: 10},
		Children: []Widget{
			Label{Text: "线上写操作", Font: Font{Bold: true}, TextColor: walk.RGB(190, 45, 35)},
			Label{Text: fmt.Sprintf("出库单：%s    当前状态：%s", order.Code, order.Status)},
			Composite{Layout: Grid{Columns: 2, Spacing: 8}, Children: []Widget{
				Label{Text: timeLabel},
				LineEdit{
					AssignTo: &timeEdit, Text: time.Now().In(businessLocation()).Format("2006-01-02 15:04:05"),
					CueBanner: "YYYY-MM-DD HH:mm:ss",
				},
			}},
			Label{Text: "提交前会重新查询服务端状态；提交后不会自动重试。", TextColor: secondaryTextColor()},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				HSpacer{},
				PushButton{Text: "取消", OnClicked: func() { dlg.Cancel() }},
				PushButton{AssignTo: &submit, Text: title},
			}},
		},
	}.Create(owner)
	if err != nil {
		walk.MsgBox(owner, title+"窗口错误", err.Error(), walk.MsgBoxIconError)
		return false
	}
	var submitting bool
	dlg.Closing().Attach(func(canceled *bool, reason walk.CloseReason) {
		if submitting {
			*canceled = true
			walk.MsgBox(dlg, "正在提交", title+"请求正在提交中，请等待服务端响应后再关闭。", walk.MsgBoxIconInformation)
		}
	})
	submit.Clicked().Attach(func() {
		if submitting {
			return
		}
		operationTime, parseErr := parseOperationTime(timeEdit.Text())
		if parseErr != nil {
			walk.MsgBox(dlg, timeLabel+"格式错误", parseErr.Error(), walk.MsgBoxIconWarning)
			timeEdit.SetFocus()
			return
		}
		if walk.MsgBox(
			dlg, title,
			fmt.Sprintf("出库单：%s\r\n当前预期状态：%s\r\n\r\n是否提交？", order.Code, expectedDescription),
			walk.MsgBoxYesNo|walk.MsgBoxIconWarning,
		) != walk.DlgCmdYes {
			return
		}
		submitting = true
		submit.SetEnabled(false)
		submit.SetText("正在提交，请勿关闭……")
		guardedGo(func() {
			current, preflightErr := client.FindOutboundByCode(context.Background(), order.Code)
			if preflightErr == nil && !valid(current) {
				preflightErr = fmt.Errorf("服务端最新状态为“%s”，已停止提交", current.Status)
			}
			if preflightErr != nil {
				safeSync(dlg, func() {
					submitting = false
					submit.SetEnabled(true)
					submit.SetText(title)
					walk.MsgBox(dlg, "提交前刷新失败", preflightErr.Error(), walk.MsgBoxIconWarning)
				})
				return
			}
			requestErr := execute(context.Background(), operationTime)
			var verifyErr error
			if requestErr == nil {
				verifyErr = verifyOutboundStatus(client, order.Code, targetStatus)
			}
			safeSync(dlg, func() {
				submitting = false
				if requestErr != nil {
					if isDeterministicClientError(requestErr) {
						submit.SetEnabled(true)
						submit.SetText(title)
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
				} else {
					walk.MsgBox(dlg, title+"成功", "列表将重新从服务端加载。", walk.MsgBoxIconInformation)
				}
				dlg.Accept()
			})
		})
	})
	dlg.Run()
	return success
}

func (ui *mainUI) weighSelectedOutbound() {
	order, ok := ui.selectedOutbound()
	if !ok {
		return
	}
	if ui.outbound == nil || ui.outbound.selectedOrderCode != order.Code || len(ui.outbound.selectedMaterials) == 0 {
		walk.MsgBox(ui.window, "物料尚未加载", "请等待当前订单物料加载完成后再称重。", walk.MsgBoxIconInformation)
		return
	}
	materials := append([]api.OutboundMaterial(nil), ui.outbound.selectedMaterials...)
	ShowOutboundWeigh(ui.window, ui.session.Client, order, materials)
	ui.loadOutbound()
}

func ShowOutboundWeigh(owner walk.Form, client *api.Client, order api.OutboundOrder, materials []api.OutboundMaterial) bool {
	var dlg *walk.Dialog
	var timeEdit *walk.LineEdit
	var submit *walk.PushButton
	weightEdits := make([]*walk.LineEdit, len(materials))
	grid := make([]Widget, 0, len(materials)*2)
	for index, material := range materials {
		grid = append(grid,
			Label{Text: fmt.Sprintf("%d. %s（%g %s）", material.Index, material.Name, material.Quantity, material.Unit)},
			LineEdit{
				AssignTo: &weightEdits[index], Text: fmt.Sprintf("%g", material.Weight),
				CueBanner: "重量", MinSize: Size{Width: 130, Height: 28},
			},
		)
	}
	var success bool
	err := Dialog{
		AssignTo: &dlg,
		Title:    "确认称重 - " + order.Code,
		MinSize:  Size{Width: 620, Height: 420},
		Size:     Size{Width: 700, Height: 560},
		Layout:   VBox{Margins: Margins{Left: 16, Top: 14, Right: 16, Bottom: 14}, Spacing: 10},
		Children: []Widget{
			Label{Text: "线上写操作", Font: Font{Bold: true}, TextColor: walk.RGB(190, 45, 35)},
			Composite{Layout: Grid{Columns: 2, Spacing: 8}, Children: []Widget{
				Label{Text: "称重时间"},
				LineEdit{
					AssignTo: &timeEdit, Text: time.Now().In(businessLocation()).Format("2006-01-02 15:04:05"),
					CueBanner: "YYYY-MM-DD HH:mm:ss",
				},
			}},
			ScrollView{
				HorizontalFixed: true, StretchFactor: 1,
				Layout:   Grid{Columns: 2, Margins: Margins{Left: 4, Top: 4, Right: 8, Bottom: 4}, Spacing: 8},
				Children: grid,
			},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				HSpacer{},
				PushButton{Text: "取消", OnClicked: func() { dlg.Cancel() }},
				PushButton{AssignTo: &submit, Text: "核对并提交"},
			}},
		},
	}.Create(owner)
	if err != nil {
		walk.MsgBox(owner, "称重窗口错误", err.Error(), walk.MsgBoxIconError)
		return false
	}
	var submitting bool
	dlg.Closing().Attach(func(canceled *bool, reason walk.CloseReason) {
		if submitting {
			*canceled = true
			walk.MsgBox(dlg, "正在提交", "称重请求正在提交中，请等待服务端响应后再关闭。", walk.MsgBoxIconInformation)
		}
	})
	submit.Clicked().Attach(func() {
		if submitting {
			return
		}
		operationTime, parseErr := parseOperationTime(timeEdit.Text())
		if parseErr != nil {
			walk.MsgBox(dlg, "称重时间格式错误", parseErr.Error(), walk.MsgBoxIconWarning)
			return
		}
		request := api.OutboundWeighRequest{Code: order.Code, WeighingTime: operationTime}
		for index, material := range materials {
			weight, numberErr := parseNonNegativeNumber(weightEdits[index].Text(), "重量")
			if numberErr != nil {
				walk.MsgBox(dlg, "重量格式错误", fmt.Sprintf("物料“%s”：%s", material.Name, numberErr), walk.MsgBoxIconWarning)
				weightEdits[index].SetFocus()
				return
			}
			request.Materials = append(request.Materials, api.OutboundWeighMaterial{
				MaterialID: material.MaterialID, Weight: weight,
			})
		}
		if walk.MsgBox(dlg, "确认线上称重", fmt.Sprintf("出库单：%s\r\n物料：%d 项\r\n\r\n是否提交？", order.Code, len(materials)), walk.MsgBoxYesNo|walk.MsgBoxIconWarning) != walk.DlgCmdYes {
			return
		}
		submitting = true
		submit.SetEnabled(false)
		submit.SetText("正在提交，请勿关闭……")
		guardedGo(func() {
			current, preflightErr := client.FindOutboundByCode(context.Background(), order.Code)
			if preflightErr == nil && !canWeighOutbound(current) {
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
			requestErr := client.WeighOutbound(context.Background(), request)
			var verifyErr error
			if requestErr == nil {
				verifyErr = verifyOutboundStatus(client, order.Code, "已称重")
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
