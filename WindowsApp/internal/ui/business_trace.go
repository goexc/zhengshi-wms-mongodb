package ui

import (
	"context"
	"strings"

	"github.com/lxn/walk"

	"zhengshi-wms-windowsapp/internal/api"
)

type outboundDetailMaterialRow struct {
	Index         string
	Name          string
	Model         string
	Specification string
	Quantity      string
	Price         string
	Amount        string
}

func (ui *mainUI) beginBusinessTrace() (context.Context, int) {
	if ui.businessTraceCancel != nil {
		ui.businessTraceCancel()
	}
	ctx, cancel := context.WithCancel(context.Background())
	ui.businessTraceCancel = cancel
	ui.businessTraceGeneration++
	return ctx, ui.businessTraceGeneration
}

func (ui *mainUI) showSelectedOutboundDetail() {
	order, ok := ui.selectedOutbound()
	if !ok {
		return
	}
	ui.showOutboundDetailByCode(order.Code)
}

func (ui *mainUI) showOutboundDetailByCode(code string) {
	code = strings.TrimSpace(code)
	if code == "" {
		walk.MsgBox(ui.window, "无法追溯", "当前记录没有出库单号。", walk.MsgBoxIconInformation)
		return
	}
	if ui.status != nil {
		ui.status.SetText("正在追溯出库单 " + code + "……")
	}
	ctx, generation := ui.beginBusinessTrace()
	guardedGo(func() {
		order, err := ui.session.Client.FindOutboundByCode(ctx, code)
		var materials []api.OutboundMaterial
		if err == nil {
			materials, err = ui.session.Client.OutboundMaterials(ctx, code)
		}
		if ctx.Err() != nil {
			return
		}
		ui.window.Synchronize(func() {
			if generation != ui.businessTraceGeneration {
				return
			}
			if err != nil {
				walk.MsgBox(ui.window, "出库追溯失败", err.Error()+"。请检查网络或刷新来源页面后重试。", walk.MsgBoxIconError)
				return
			}
			ui.openOutboundTraceTab(order, materials)
		})
	})
}

func (ui *mainUI) updateOutboundReportDetailButton() {
	state := ui.outboundReport
	if state == nil || state.detail == nil || state.table == nil {
		return
	}
	index := state.table.CurrentIndex()
	state.detail.SetEnabled(index >= 0 && index < len(state.rows) && reportOrderCode(state.rows[index]) != "")
}

func (ui *mainUI) showSelectedOutboundReportOrder() {
	state := ui.outboundReport
	if state == nil || state.table == nil {
		return
	}
	index := state.table.CurrentIndex()
	if index < 0 || index >= len(state.rows) {
		walk.MsgBox(ui.window, "请选择报表行", "请先选择一条出库报表明细。", walk.MsgBoxIconInformation)
		return
	}
	ui.showOutboundDetailByCode(reportOrderCode(state.rows[index]))
}
