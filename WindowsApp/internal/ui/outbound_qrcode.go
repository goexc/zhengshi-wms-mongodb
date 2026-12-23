package ui

import (
	"fmt"
	"strings"

	"github.com/lxn/walk"
	. "github.com/lxn/walk/declarative"

	"zhengshi-wms-windowsapp/internal/api"
)

func renderQRBitmap(code string, dpi int) (*walk.Bitmap, error) {
	pngData := encodeOrderQRCode(code)
	if len(pngData) == 0 {
		return nil, fmt.Errorf("单号为空，无法生成二维码")
	}
	decoded, err := safeDecodeImage(pngData)
	if err != nil {
		return nil, err
	}
	if dpi <= 0 {
		dpi = 96
	}
	return walk.NewBitmapFromImageForDPI(decoded, dpi)
}

func ShowOrderQRCode(owner walk.Form, order api.OutboundOrder, onPrint func()) {
	ShowCodeQRCode(owner, "出库单号二维码", order.Code, order.CustomerName, order.Status, onPrint)
}

func ShowCodeQRCode(owner walk.Form, title, code, customerName, status string, onPrint func()) {
	cleanCode := strings.TrimSpace(code)
	if cleanCode == "" {
		walk.MsgBox(owner, "无单号", "当前单据缺少单号，无法生成二维码。", walk.MsgBoxIconWarning)
		return
	}
	var dlg *walk.Dialog
	var imageView *walk.ImageView
	var bitmap *walk.Bitmap

	subLines := []string{"单号：" + cleanCode}
	if strings.TrimSpace(customerName) != "" {
		subLines = append(subLines, "客户："+strings.TrimSpace(customerName))
	}
	if strings.TrimSpace(status) != "" {
		subLines = append(subLines, "状态："+strings.TrimSpace(status))
	}

	buttons := []Widget{HSpacer{}}
	if onPrint != nil {
		buttons = append(buttons, PushButton{
			Text:    "打印 A5 送货单",
			MinSize: Size{Width: 120, Height: 30},
			OnClicked: func() {
				dlg.Accept()
				onPrint()
			},
		})
	}
	buttons = append(buttons, PushButton{
		Text:      "关闭",
		MinSize:   Size{Width: 80, Height: 30},
		OnClicked: func() { dlg.Accept() },
	})

	err := Dialog{
		AssignTo: &dlg,
		Title:    title + " - " + cleanCode,
		MinSize:  Size{Width: 360, Height: 430},
		Size:     Size{Width: 380, Height: 450},
		Layout:   VBox{Margins: Margins{Left: 18, Top: 16, Right: 18, Bottom: 14}, Spacing: 10},
		Children: []Widget{
			Label{
				Text:      "请使用双喜 WMS App 扫码查询或办理签收",
				Font:      Font{Family: "Microsoft YaHei UI", PointSize: 10, Bold: true},
				Alignment: AlignHCenterVCenter,
			},
			Composite{
				Layout:        VBox{Margins: Margins{Left: 10, Top: 10, Right: 10, Bottom: 10}},
				StretchFactor: 1,
				Children: []Widget{
					ImageView{
						AssignTo:      &imageView,
						Mode:          ImageViewModeZoom,
						Alignment:     AlignHCenterVCenter,
						MinSize:       Size{Width: 220, Height: 220},
						StretchFactor: 1,
						Accessibility: Accessibility{Name: "出库单号二维码图像"},
					},
				},
			},
			Label{
				Text:      strings.Join(subLines, "\r\n"),
				TextColor: secondaryTextColor(),
			},
			Composite{Layout: HBox{Spacing: 8}, Children: buttons},
		},
	}.Create(owner)
	if err != nil {
		walk.MsgBox(owner, "无法展示二维码", err.Error(), walk.MsgBoxIconError)
		return
	}
	dlg.Disposing().Attach(func() {
		if imageView != nil {
			_ = imageView.SetImage(nil)
		}
		if bitmap != nil {
			bitmap.Dispose()
			bitmap = nil
		}
	})
	var renderErr error
	bitmap, renderErr = renderQRBitmap(cleanCode, dlg.DPI())
	if renderErr != nil {
		dlg.Dispose()
		walk.MsgBox(owner, "生成二维码失败", renderErr.Error(), walk.MsgBoxIconError)
		return
	}
	if setErr := imageView.SetImage(bitmap); setErr != nil {
		bitmap.Dispose()
		bitmap = nil
		dlg.Dispose()
		walk.MsgBox(owner, "展示二维码失败", setErr.Error(), walk.MsgBoxIconError)
		return
	}
	dlg.Run()
}
