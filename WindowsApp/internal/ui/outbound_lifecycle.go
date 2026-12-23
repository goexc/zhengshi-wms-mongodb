package ui

import (
	"context"
	"fmt"
	"strings"

	"github.com/lxn/walk"

	"zhengshi-wms-windowsapp/internal/api"
)

func canDeleteOutbound(order api.OutboundOrder) bool {
	if strings.TrimSpace(order.ID) == "" {
		return false
	}
	switch strings.TrimSpace(order.Status) {
	case "已出库", "已签收":
		return true
	default:
		return false
	}
}

func (ui *mainUI) deleteSelectedOutbound() {
	order, ok := ui.selectedOutbound()
	if !ok {
		return
	}
	if !hasButton(ui.session.Perms.Buttons, "outbound:order:delete") || !canDeleteOutbound(order) {
		walk.MsgBox(ui.window, "当前不可删除", "当前出库单不允许删除。", walk.MsgBoxIconWarning)
		return
	}
	message := fmt.Sprintf("即将删除出库单：\r\n\r\n单号：%s\r\n状态：%s\r\n类型：%s\r\n\r\n提交前会先拉取服务端删除预览令牌以防并发状态变化。是否继续？", order.Code, order.Status, order.Type)
	if walk.MsgBox(ui.window, "确认删除出库单", message, walk.MsgBoxYesNo|walk.MsgBoxIconWarning) != walk.DlgCmdYes {
		return
	}
	ui.setOutboundOperationBusy(true, "正在获取删除预览并校验状态……")
	guardedGo(func() {
		preview, err := ui.session.Client.PreviewDeleteOutbound(context.Background(), order.ID)
		if err == nil {
			switch {
			case !preview.Allowed:
				reason := strings.TrimSpace(preview.BlockReason)
				if reason == "" {
					reason = "服务端当前不允许删除该出库单"
				}
				err = fmt.Errorf("%s", reason)
			case strings.TrimSpace(preview.PreviewToken) == "":
				err = fmt.Errorf("服务端未返回删除预览令牌，已停止删除")
			}
		}
		if err == nil {
			err = ui.session.Client.DeleteOutboundWithToken(context.Background(), order.ID, preview.PreviewToken)
		}
		serverAccepted := err == nil
		var verifyErr error
		var stillExists bool
		if serverAccepted {
			_, stillExists, verifyErr = ui.session.Client.FindOutbound(context.Background(), order.ID, order.Code)
			if verifyErr == nil && stillExists {
				verifyErr = fmt.Errorf("删除后仍查询到该出库单")
			}
		}
		safeSync(ui.window, func() {
			if ui.outbound == nil || ui.outbound.actionHint == nil {
				return
			}
			ui.setOutboundOperationBusy(false, "")
			if err != nil {
				msg := "删除失败：" + requestFailureText(err) + "。写操作不会自动重试。"
				ui.outbound.actionHint.SetText(msg)
				walk.MsgBox(ui.window, "删除失败", msg, walk.MsgBoxIconError)
				return
			}
			ui.loadOutbound()
			ui.loadDashboard()
			if verifyErr != nil {
				msg := "服务端已返回删除成功，但在线复核失败：" + verifyErr.Error() + "。请勿重复删除，刷新列表后人工核对。"
				ui.outbound.actionHint.SetText(msg)
				walk.MsgBox(ui.window, "删除后复核失败", msg, walk.MsgBoxIconWarning)
				return
			}
			ui.notifyStatusSuccess("出库单 " + order.Code + " 已删除，并完成线上回读复核。")
		})
	})
}
