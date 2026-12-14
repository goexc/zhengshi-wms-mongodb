package ui

import (
	"context"
	"fmt"
	"strings"
	"time"

	"github.com/lxn/walk"
	. "github.com/lxn/walk/declarative"

	"zhengshi-wms-windowsapp/internal/api"
)

type outboundAllocationData struct {
	Material    api.OutboundMaterial
	Inventories []api.Inventory
}

func allocatableInventoryQuantity(inventory api.Inventory) float64 {
	allocatable := inventory.AvailableQuantity - inventory.LockedQuantity - inventory.FrozenQuantity
	if allocatable < 0 {
		return 0
	}
	return allocatable
}

func (ui *mainUI) confirmSelectedOutbound() {
	order, ok := ui.selectedOutbound()
	if !ok {
		return
	}
	var materials []api.OutboundMaterial
	if ui.outbound != nil && ui.outbound.selectedOrderCode == order.Code && len(ui.outbound.selectedMaterials) > 0 {
		materials = append([]api.OutboundMaterial(nil), ui.outbound.selectedMaterials...)
	}
	ui.setOutboundOperationBusy(true, "正在重新查询订单物料及可用库存……")
	guardedGo(func() {
		var err error
		if len(materials) == 0 {
			materials, err = ui.session.Client.OutboundMaterials(context.Background(), order.Code)
		}
		var allocations []outboundAllocationData
		if err == nil {
			allocations, err = loadOutboundAllocationData(context.Background(), ui.session.Client, materials)
		}
		ui.window.Synchronize(func() {
			ui.setOutboundOperationBusy(false, "")
			if err != nil {
				walk.MsgBox(ui.window, "库存加载失败", err.Error(), walk.MsgBoxIconError)
				ui.loadOutbound()
				return
			}
			ShowOutboundConfirm(ui.window, ui.session.Client, order, allocations)
			ui.loadOutbound()
		})
	})
}

func loadOutboundAllocationData(ctx context.Context, client *api.Client, materials []api.OutboundMaterial) ([]outboundAllocationData, error) {
	result := make([]outboundAllocationData, 0, len(materials))
	for _, material := range materials {
		inventories, err := client.InventoryByMaterial(ctx, material.MaterialID)
		if err != nil {
			return nil, fmt.Errorf("查询物料“%s”库存失败：%w", material.Name, err)
		}
		result = append(result, outboundAllocationData{Material: material, Inventories: inventories})
	}
	return result, nil
}

func ShowOutboundConfirm(owner walk.Form, client *api.Client, order api.OutboundOrder, allocations []outboundAllocationData) bool {
	var dlg *walk.Dialog
	var timeEdit *walk.LineEdit
	var submit *walk.PushButton
	editRows := make([][]*walk.LineEdit, len(allocations))
	content := make([]Widget, 0, len(allocations))
	for materialIndex, allocation := range allocations {
		gridChildren := make([]Widget, 0, len(allocation.Inventories)*4)
		editRows[materialIndex] = make([]*walk.LineEdit, len(allocation.Inventories))
		for inventoryIndex, inventory := range allocation.Inventories {
			location := inventoryLocation(inventory)
			batch := inventory.ReceiveCode
			if batch == "" {
				batch = inventory.ReceiptCode
			}
			allocatable := allocatableInventoryQuantity(inventory)
			availabilityText := fmt.Sprintf("可分配 %g %s", allocatable, inventory.Unit)
			if inventory.LockedQuantity > 0 || inventory.FrozenQuantity > 0 {
				availabilityText = fmt.Sprintf("可分配 %g %s（在库 %g/锁 %g/冻 %g）", allocatable, inventory.Unit, inventory.AvailableQuantity, inventory.LockedQuantity, inventory.FrozenQuantity)
			}
			gridChildren = append(gridChildren,
				Label{Text: location, ToolTipText: location},
				Label{Text: batch},
				Label{Text: availabilityText},
				LineEdit{
					AssignTo: &editRows[materialIndex][inventoryIndex], Text: "0",
					CueBanner: "分配数量", MinSize: Size{Width: 100, Height: 28},
				},
			)
		}
		if len(gridChildren) == 0 {
			gridChildren = append(gridChildren, Label{Text: "当前接口未返回可用库存批次。", ColumnSpan: 4, TextColor: walk.RGB(150, 55, 45)})
		}
		content = append(content, GroupBox{
			Title: fmt.Sprintf("%d. %s（订单数量 %g %s）",
				allocation.Material.Index, allocation.Material.Name,
				allocation.Material.Quantity, allocation.Material.Unit),
			Layout:   Grid{Columns: 4, Margins: Margins{Left: 12, Top: 10, Right: 12, Bottom: 12}, Spacing: 8},
			Children: gridChildren,
		})
	}
	var success bool
	err := Dialog{
		AssignTo: &dlg,
		Title:    "确认并分配库存 - " + order.Code,
		MinSize:  Size{Width: 820, Height: 520},
		Size:     Size{Width: 960, Height: 700},
		Layout:   VBox{Margins: Margins{Left: 16, Top: 14, Right: 16, Bottom: 14}, Spacing: 10},
		Children: []Widget{
			Label{Text: "线上写操作", Font: Font{Bold: true}, TextColor: walk.RGB(190, 45, 35)},
			Label{Text: "只填写本次需要分配的库存批次；未分配的物料由现有后端规则处理。"},
			Composite{Layout: Grid{Columns: 2, Spacing: 8}, Children: []Widget{
				Label{Text: "确认时间"},
				LineEdit{
					AssignTo: &timeEdit, Text: time.Now().In(businessLocation()).Format("2006-01-02 15:04:05"),
					CueBanner: "YYYY-MM-DD HH:mm:ss",
				},
			}},
			ScrollView{
				HorizontalFixed: true,
				Layout:          VBox{Margins: Margins{Left: 2, Top: 2, Right: 8, Bottom: 2}, Spacing: 8},
				Children:        content,
				StretchFactor:   1,
			},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				HSpacer{},
				PushButton{Text: "取消", OnClicked: func() { dlg.Cancel() }},
				PushButton{AssignTo: &submit, Text: "核对并提交"},
			}},
		},
	}.Create(owner)
	if err != nil {
		walk.MsgBox(owner, "确认出库窗口错误", err.Error(), walk.MsgBoxIconError)
		return false
	}
	var submitting bool
	dlg.Closing().Attach(func(canceled *bool, reason walk.CloseReason) {
		if submitting {
			*canceled = true
			walk.MsgBox(dlg, "正在提交", "确认出库请求正在提交中，请等待服务端响应后再关闭。", walk.MsgBoxIconInformation)
		}
	})
	submit.Clicked().Attach(func() {
		if submitting {
			return
		}
		operationTime, parseErr := parseOperationTime(timeEdit.Text())
		if parseErr != nil {
			walk.MsgBox(dlg, "确认时间格式错误", parseErr.Error(), walk.MsgBoxIconWarning)
			timeEdit.SetFocus()
			return
		}
		quantities := make([][]string, len(editRows))
		for materialIndex := range editRows {
			quantities[materialIndex] = make([]string, len(editRows[materialIndex]))
			for inventoryIndex, edit := range editRows[materialIndex] {
				quantities[materialIndex][inventoryIndex] = edit.Text()
			}
		}
		request, summary, buildErr := buildOutboundConfirmRequest(order.Code, operationTime, allocations, quantities)
		if buildErr != nil {
			walk.MsgBox(dlg, "分配数据不完整", buildErr.Error(), walk.MsgBoxIconWarning)
			return
		}
		if walk.MsgBox(
			dlg, "确认线上库存分配",
			summary+"\r\n\r\n提交后可能按现有服务端规则拆分剩余预发货订单，是否继续？",
			walk.MsgBoxYesNo|walk.MsgBoxIconWarning,
		) != walk.DlgCmdYes {
			return
		}
		submitting = true
		submit.SetEnabled(false)
		submit.SetText("正在提交，请勿关闭……")
		guardedGo(func() {
			current, preflightErr := client.FindOutboundByCode(context.Background(), order.Code)
			if preflightErr == nil && !canConfirmOutbound(current) {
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
			if preflightErr = validateCurrentAllocationAvailability(client, request); preflightErr != nil {
				safeSync(dlg, func() {
					submitting = false
					submit.SetEnabled(true)
					submit.SetText("核对并提交")
					walk.MsgBox(dlg, "库存已变化", preflightErr.Error(), walk.MsgBoxIconWarning)
				})
				return
			}
			requestErr := client.ConfirmOutbound(context.Background(), request)
			var verifyErr error
			if requestErr == nil {
				verifyErr = verifyOutboundStatus(client, order.Code, "待拣货")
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
				} else {
					walk.MsgBox(dlg, "确认成功", "订单已进入待拣货状态；列表将重新从服务端加载。", walk.MsgBoxIconInformation)
				}
				dlg.Accept()
			})
		})
	})
	dlg.Run()
	return success
}

func buildOutboundConfirmRequest(
	code string,
	operationTime int64,
	allocations []outboundAllocationData,
	quantities [][]string,
) (api.OutboundConfirmRequest, string, error) {
	request := api.OutboundConfirmRequest{Code: strings.TrimSpace(code), ConfirmTime: operationTime}
	lines := []string{"出库单：" + strings.TrimSpace(code)}
	if len(allocations) != len(quantities) {
		return request, "", fmt.Errorf("库存分配行与物料不匹配")
	}
	for materialIndex, allocation := range allocations {
		if len(allocation.Inventories) != len(quantities[materialIndex]) {
			return request, "", fmt.Errorf("物料“%s”的库存分配行不匹配", allocation.Material.Name)
		}
		item := api.OutboundConfirmMaterial{
			MaterialID: allocation.Material.MaterialID,
			Index:      allocation.Material.Index,
		}
		total := 0.0
		for inventoryIndex, inventory := range allocation.Inventories {
			quantity, err := parseNonNegativeNumber(quantities[materialIndex][inventoryIndex], "分配数量")
			if err != nil {
				return request, "", fmt.Errorf("物料“%s”：%w", allocation.Material.Name, err)
			}
			if quantity <= 0 {
				continue
			}
			allocatable := allocatableInventoryQuantity(inventory)
			if quantity > allocatable+0.0000001 {
				return request, "", fmt.Errorf(
					"物料“%s”在批次“%s”的分配数量 %g 超过可分配数量 %g（在库 %g / 锁定 %g / 冻结 %g）",
					allocation.Material.Name, inventory.ReceiveCode, quantity, allocatable,
					inventory.AvailableQuantity, inventory.LockedQuantity, inventory.FrozenQuantity,
				)
			}
			total += quantity
			item.Inventorys = append(item.Inventorys, api.OutboundConfirmInventory{
				InventoryID: inventory.ID, ShipmentQuantity: quantity,
			})
		}
		if total <= 0 {
			continue
		}
		if total > allocation.Material.Quantity+0.0000001 {
			return request, "", fmt.Errorf(
				"物料“%s”的分配合计 %g 超过订单数量 %g",
				allocation.Material.Name, total, allocation.Material.Quantity,
			)
		}
		request.Materials = append(request.Materials, item)
		lines = append(lines, fmt.Sprintf("%s：%g %s", allocation.Material.Name, total, allocation.Material.Unit))
	}
	if len(request.Materials) == 0 {
		return request, "", fmt.Errorf("请至少为一项物料填写大于 0 的分配数量")
	}
	return request, strings.Join(lines, "\r\n"), nil
}

func validateCurrentAllocationAvailability(client *api.Client, request api.OutboundConfirmRequest) error {
	for _, material := range request.Materials {
		inventories, err := client.InventoryByMaterial(context.Background(), material.MaterialID)
		if err != nil {
			return fmt.Errorf("重新查询物料库存失败：%w", err)
		}
		available := make(map[string]float64, len(inventories))
		for _, inventory := range inventories {
			available[inventory.ID] = allocatableInventoryQuantity(inventory)
		}
		for _, allocation := range material.Inventorys {
			current, ok := available[allocation.InventoryID]
			if !ok {
				return fmt.Errorf("库存批次 %s 已不可用，请关闭窗口后刷新", allocation.InventoryID)
			}
			if allocation.ShipmentQuantity > current+0.0000001 {
				return fmt.Errorf(
					"库存批次 %s 的最新可分配数量为 %g，小于本次分配数量 %g；请关闭窗口后刷新",
					allocation.InventoryID, current, allocation.ShipmentQuantity,
				)
			}
		}
	}
	return nil
}
