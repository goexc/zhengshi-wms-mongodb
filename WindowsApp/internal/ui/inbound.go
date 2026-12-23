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

type inboundMaterialDetailRow struct {
	Index     string
	Name      string
	Model     string
	Quantity  string
	Planned   string
	Received  string
	Remaining string
	Price     string
	Subtotal  string
	TaxMode   string
	Status    string
}

func formatUnixDate(value int64) string {
	if value <= 0 {
		return "—"
	}
	return time.Unix(value, 0).Format("2006-01-02")
}

type inboundBatchRow struct {
	BatchCode   string
	Time        string
	Carrier     string
	CarrierCost string
	OtherCost   string
	Total       string
	Attachments string
	Operator    string
	Remark      string
}

type inboundBatchMaterialRow struct {
	Index    string
	Material string
	Model    string
	Quantity string
	Status   string
	Location string
}

func inboundDisplayIndex(materialIndex, position int) string {
	if materialIndex > 0 {
		return fmt.Sprint(materialIndex)
	}
	return fmt.Sprint(position + 1)
}

func inboundMaterialDetailRows(receipt api.InboundReceipt) []inboundMaterialDetailRow {
	return inboundMaterialDetailRowsWithPrice(receipt, true)
}

func inboundMaterialDetailRowsWithPrice(receipt api.InboundReceipt, showPrice bool) []inboundMaterialDetailRow {
	materialRows := make([]inboundMaterialDetailRow, 0, len(receipt.Materials))
	for pos, material := range receipt.Materials {
		qty := material.Quantity
		if qty <= 0 {
			qty = material.ActualQuantity
		}
		if qty <= 0 {
			qty = material.EstimatedQuantity
		}
		priceText := "—"
		subtotalText := "—"
		taxText := "—"
		if showPrice {
			if material.Price > 0 {
				priceText = fmt.Sprintf("%.3f", material.Price)
				subtotalText = fmt.Sprintf("%.2f", material.Price*qty)
			} else {
				priceText = "未定价"
			}
			if material.TaxMode == "tax_excluded" {
				taxText = "未税"
			} else {
				taxText = "含税"
			}
		}
		materialRows = append(materialRows, inboundMaterialDetailRow{
			Index:    inboundDisplayIndex(material.Index, pos),
			Name:     material.Name,
			Model:    material.Model,
			Quantity: fmt.Sprintf("%g %s", qty, material.Unit),
			Price:    priceText,
			Subtotal: subtotalText,
			TaxMode:  taxText,
			Status:   material.Status,
		})
	}
	return materialRows
}

func ShowInboundDetail(owner walk.Form, client *api.Client, imageBaseURL string, receipt api.InboundReceipt) {
	ShowInboundDetailWithPrice(owner, client, imageBaseURL, receipt, false)
}

func ShowInboundDetailWithPrice(owner walk.Form, client *api.Client, imageBaseURL string, receipt api.InboundReceipt, showPrice bool) {
	var dlg *walk.Dialog
	var batchesTable, batchMaterialsTable *walk.TableView
	var receiptAttachmentButton, batchAttachmentButton *walk.PushButton
	var recordInfo *walk.Label
	var records []api.InboundRecord
	var updateSelectedBatch func()
	var closed atomic.Bool
	ctx, cancel := context.WithCancel(context.Background())

	materialRows := inboundMaterialDetailRowsWithPrice(receipt, showPrice)
	business := receipt.SupplierName
	if business == "" {
		business = receipt.CustomerName
	}
	finText := "已核验入账"
	if receipt.FinanceStatus == "pending_review" {
		finText = "待财务核价"
	}
	headerLines := []string{
		fmt.Sprintf("单号：%s    类型：%s    状态：%s / %s", receipt.Code, receipt.Type, receipt.Status, finText),
		fmt.Sprintf("往来单位：%s    入库日期：%s    附件：%d 张", displayMaterialValue(business), formatUnixDate(receipt.ReceivingDate), len(receipt.Annex)),
	}
	if showPrice && receipt.FinanceStatus != "pending_review" {
		headerLines = append(headerLines, fmt.Sprintf("物料金额：%.2f    入开票池：%.2f    运费：%.2f    杂费：%.2f", receipt.TotalAmount, receipt.TaxableAmount, receipt.CarrierCost, receipt.OtherCost))
	}
	if strings.TrimSpace(receipt.RejectReason) != "" {
		headerLines = append(headerLines, "财务退回原因："+receipt.RejectReason)
	}
	if strings.TrimSpace(receipt.Remark) != "" {
		headerLines = append(headerLines, "备注："+receipt.Remark)
	}

	matColumns := []TableViewColumn{
		{Title: "序号", DataMember: "Index", Width: 55},
		{Title: "物料", DataMember: "Name", Width: 200},
		{Title: "型号", DataMember: "Model", Width: 130},
		{Title: "实收数量", DataMember: "Quantity", Width: 110},
	}
	if showPrice {
		matColumns = append(matColumns,
			TableViewColumn{Title: "单价", DataMember: "Price", Width: 95},
			TableViewColumn{Title: "小计", DataMember: "Subtotal", Width: 100},
			TableViewColumn{Title: "计税", DataMember: "TaxMode", Width: 70},
		)
	}

	children := []Widget{
		TextEdit{Text: strings.Join(headerLines, "\r\n"), ReadOnly: true, MinSize: Size{Height: 82}, MaxSize: Size{Height: 115}},
		Label{Text: "入库物料明细", Font: Font{Bold: true}},
		TableView{
			Model:            materialRows,
			AlternatingRowBG: true,
			StretchFactor:    1,
			MinSize:          Size{Height: 180},
			Columns:          matColumns,
		},
	}

	if receipt.HasLegacyRecords {
		children = append(children,
			Label{AssignTo: &recordInfo, Text: "正在加载历史分批收货记录（只读）……", TextColor: secondaryTextColor()},
			VSplitter{
				StretchFactor: 1,
				Children: []Widget{
					GroupBox{
						Title:         "历史收货批次（旧流程留存）",
						StretchFactor: 1,
						Layout:        VBox{Margins: Margins{Left: 8, Top: 8, Right: 8, Bottom: 8}},
						Children: []Widget{TableView{
							AssignTo: &batchesTable, Model: []inboundBatchRow{}, AlternatingRowBG: true,
							ColumnsOrderable: true, StretchFactor: 1,
							OnCurrentIndexChanged: func() {
								if updateSelectedBatch != nil {
									updateSelectedBatch()
								}
							},
							Columns: []TableViewColumn{
								{Title: "批次编号", DataMember: "BatchCode", Width: 130},
								{Title: "收货时间", DataMember: "Time", Width: 125},
								{Title: "承运商", DataMember: "Carrier", Width: 110},
								{Title: "批次总额", DataMember: "Total", Width: 85},
								{Title: "操作人", DataMember: "Operator", Width: 85},
								{Title: "备注", DataMember: "Remark", Width: 150},
							},
						}},
					},
					GroupBox{
						Title:         "当前批次物料",
						StretchFactor: 1,
						Layout:        VBox{Margins: Margins{Left: 8, Top: 8, Right: 8, Bottom: 8}},
						Children: []Widget{TableView{
							AssignTo: &batchMaterialsTable, Model: []inboundBatchMaterialRow{}, AlternatingRowBG: true,
							ColumnsOrderable: true, StretchFactor: 1,
							Columns: []TableViewColumn{
								{Title: "序号", DataMember: "Index", Width: 55},
								{Title: "物料", DataMember: "Material", Width: 190},
								{Title: "型号", DataMember: "Model", Width: 110},
								{Title: "数量", DataMember: "Quantity", Width: 95},
								{Title: "历史仓位", DataMember: "Location", Width: 240},
							},
						}},
					},
				},
			},
		)
	}

	footerWidgets := []Widget{}
	if receipt.HasLegacyRecords {
		footerWidgets = append(footerWidgets, PushButton{
			AssignTo: &batchAttachmentButton, Text: "当前批次附件", Enabled: false,
			MinSize: Size{Width: 120, Height: 30},
			OnClicked: func() {
				index := batchesTable.CurrentIndex()
				if index >= 0 && index < len(records) {
					ShowOrderAttachments(dlg, client, imageBaseURL, "历史批次 "+records[index].Code, records[index].Annex)
				}
			},
		})
	}
	footerWidgets = append(footerWidgets,
		HSpacer{},
		PushButton{
			AssignTo: &receiptAttachmentButton, Text: fmt.Sprintf("送货单附件 (%d)", len(receipt.Annex)),
			Enabled: len(receipt.Annex) > 0, MinSize: Size{Width: 120, Height: 30},
			OnClicked: func() {
				ShowOrderAttachments(dlg, client, imageBaseURL, "入库单 "+receipt.Code, receipt.Annex)
			},
		},
		PushButton{Text: "关闭", MinSize: Size{Width: 88, Height: 30}, OnClicked: func() { dlg.Accept() }},
	)
	children = append(children, Composite{Layout: HBox{Spacing: 8}, Children: footerWidgets})

	sizeH := 520
	if receipt.HasLegacyRecords {
		sizeH = 700
	}
	err := Dialog{
		AssignTo: &dlg,
		Title:    "入库详情 - " + receipt.Code,
		MinSize:  Size{Width: 780, Height: 440},
		Size:     Size{Width: 960, Height: sizeH},
		Layout:   VBox{Margins: Margins{Left: 14, Top: 14, Right: 14, Bottom: 14}},
		Children: children,
	}.Create(owner)
	if err != nil {
		cancel()
		walk.MsgBox(owner, "详情窗口错误", err.Error(), walk.MsgBoxIconError)
		return
	}
	dlg.Disposing().Attach(func() {
		closed.Store(true)
		cancel()
	})

	if receipt.HasLegacyRecords {
		updateSelectedBatch = func() {
			index := batchesTable.CurrentIndex()
			if index < 0 || index >= len(records) {
				_ = batchMaterialsTable.SetModel([]inboundBatchMaterialRow{})
				batchAttachmentButton.SetEnabled(false)
				batchAttachmentButton.SetText("当前批次附件")
				return
			}
			record := records[index]
			_ = batchMaterialsTable.SetModel(inboundBatchMaterialRows(record))
			batchAttachmentButton.SetEnabled(len(record.Annex) > 0)
			batchAttachmentButton.SetText(fmt.Sprintf("当前批次附件 (%d)", len(record.Annex)))
		}
		guardedGo(func() {
			loaded, requestErr := client.InboundRecords(ctx, receipt.ID)
			if closed.Load() || ctx.Err() != nil {
				return
			}
			dlg.Synchronize(func() {
				if closed.Load() {
					return
				}
				if requestErr != nil {
					recordInfo.SetText("历史收货批次加载失败：" + requestErr.Error())
					return
				}
				records = loaded
				_ = batchesTable.SetModel(inboundBatchRowsWithPrice(records, showPrice))
				if len(records) == 0 {
					recordInfo.SetText("暂无历史收货批次。")
					updateSelectedBatch()
					return
				}
				recordInfo.SetText(fmt.Sprintf("共 %d 个历史分批收货记录（只读）。", len(records)))
				_ = batchesTable.SetCurrentIndex(0)
				updateSelectedBatch()
			})
		})
	}
	dlg.Run()
}

func inboundBatchRows(records []api.InboundRecord) []inboundBatchRow {
	return inboundBatchRowsWithPrice(records, true)
}

func inboundBatchRowsWithPrice(records []api.InboundRecord, showPrice bool) []inboundBatchRow {
	rows := make([]inboundBatchRow, 0, len(records))
	for _, record := range records {
		totalText := "—"
		if showPrice {
			totalText = fmt.Sprintf("%.2f", record.TotalAmount)
		}
		rows = append(rows, inboundBatchRow{
			BatchCode:   record.Code,
			Time:        formatUnixMinute(record.ReceivingDate),
			Carrier:     displayMaterialValue(record.CarrierName),
			CarrierCost: fmt.Sprintf("%.2f", record.CarrierCost),
			OtherCost:   fmt.Sprintf("%.2f", record.OtherCost),
			Total:       totalText,
			Attachments: fmt.Sprint(len(record.Annex)),
			Operator:    record.CreatorName,
			Remark:      record.Remark,
		})
	}
	return rows
}

func inboundBatchMaterialRows(record api.InboundRecord) []inboundBatchMaterialRow {
	rows := make([]inboundBatchMaterialRow, 0, len(record.Materials))
	for pos, material := range record.Materials {
		location := strings.Trim(strings.Join([]string{
			material.WarehouseName, material.WarehouseZoneName,
			material.WarehouseRackName, material.WarehouseBinName,
		}, " / "), " /")
		rows = append(rows, inboundBatchMaterialRow{
			Index:    inboundDisplayIndex(material.Index, pos),
			Material: material.Name,
			Model:    material.Model,
			Quantity: fmt.Sprintf("%g %s", material.ActualQuantity, material.Unit),
			Status:   material.Status,
			Location: location,
		})
	}
	return rows
}

func parseNonNegativeNumber(text, field string) (float64, error) {
	text = strings.TrimSpace(text)
	if text == "" {
		return 0, nil
	}
	value, err := strconv.ParseFloat(text, 64)
	if err != nil || !isFiniteFloat(value) || value < 0 {
		return 0, fmt.Errorf("%s必须是非负数字", field)
	}
	return value, nil
}
