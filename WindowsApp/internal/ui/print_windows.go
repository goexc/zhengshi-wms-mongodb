//go:build windows

package ui

import (
	"fmt"
	"image"
	_ "image/gif"
	_ "image/jpeg"
	_ "image/png"
	"math"
	"strings"
	"syscall"
	"unsafe"

	"github.com/lxn/win"
)

type nativeDocumentPrinter struct {
	hdc          win.HDC
	pageWidth    int32
	pageHeight   int32
	left         int32
	right        int32
	top          int32
	bottom       int32
	y            int32
	pageStarted  bool
	pageFinished bool
}

func printNativeDocument(owner win.HWND, document *printDocument) (bool, error) {
	if document == nil {
		return false, fmt.Errorf("没有可打印的文档")
	}
	dialog := win.PRINTDLGEX{
		LStructSize: uint32(unsafe.Sizeof(win.PRINTDLGEX{})),
		HwndOwner:   owner,
		Flags:       win.PD_RETURNDC | win.PD_USEDEVMODECOPIESANDCOLLATE | win.PD_NOPAGENUMS | win.PD_NOSELECTION,
		NMinPage:    1, NMaxPage: 1, NCopies: 1, NStartPage: win.START_PAGE_GENERAL,
	}
	hresult := win.PrintDlgEx(&dialog)
	defer func() {
		if dialog.HDevMode != 0 {
			win.GlobalFree(dialog.HDevMode)
		}
		if dialog.HDevNames != 0 {
			win.GlobalFree(dialog.HDevNames)
		}
	}()
	if win.FAILED(hresult) {
		return false, fmt.Errorf("Windows 打印对话框错误：0x%08X", uint32(hresult))
	}
	if dialog.DwResultAction != win.PD_RESULT_PRINT {
		if dialog.HDC != 0 {
			win.DeleteDC(dialog.HDC)
		}
		return false, nil
	}
	if dialog.HDC == 0 {
		return false, fmt.Errorf("Windows 没有返回打印机设备")
	}
	defer win.DeleteDC(dialog.HDC)

	name, err := syscall.UTF16PtrFromString(document.Title)
	if err != nil {
		return false, err
	}
	docInfo := win.DOCINFO{CbSize: int32(unsafe.Sizeof(win.DOCINFO{})), LpszDocName: name}
	if win.StartDoc(dialog.HDC, &docInfo) <= 0 {
		return false, fmt.Errorf("无法创建打印任务")
	}
	completed := false
	defer func() {
		if !completed {
			win.AbortDoc(dialog.HDC)
		}
	}()

	printer := newNativeDocumentPrinter(dialog.HDC)
	if document.DeliveryOrder != nil {
		if err := printer.printDeliverySlip(document); err != nil {
			return false, err
		}
		if win.EndDoc(dialog.HDC) <= 0 {
			return false, fmt.Errorf("打印任务提交失败")
		}
		completed = true
		return true, nil
	}
	if err := printer.startPage(); err != nil {
		return false, err
	}
	headerTop := printer.y
	if len(document.QRImageData) > 0 {
		if decoded, err := safeDecodeImage(document.QRImageData); err == nil {
			dpiX := win.GetDeviceCaps(printer.hdc, win.LOGPIXELSX)
			qrSize := win.MulDiv(dpiX, 22, 25)
			qrLeft := printer.right - qrSize
			_ = printer.drawImageAt(decoded, qrLeft, headerTop, qrSize, qrSize)
			printer.drawBoxText(qrLeft, headerTop+qrSize+printer.pointsToPixels(2), printer.right, headerTop+qrSize+printer.pointsToPixels(13), "App 扫码查单", 7, win.FW_BOLD, win.DT_CENTER|win.DT_SINGLELINE)
		}
	}
	if err := printer.drawText(document.Title, 18, win.FW_BOLD, 12); err != nil {
		return false, err
	}
	if document.LabelCode != "" {
		if err := printer.drawText(document.LabelCode, 28, win.FW_BOLD, 22); err != nil {
			return false, err
		}
	}
	for _, line := range document.Lines {
		if line == "" {
			printer.y += printer.pointsToPixels(8)
			continue
		}
		weight := int32(win.FW_NORMAL)
		if line == "物料核对" || line == "出库物料" {
			weight = win.FW_BOLD
		}
		if err := printer.drawText(line, 10, weight, 5); err != nil {
			return false, err
		}
	}
	if len(document.ImageData) > 0 {
		decoded, decodeErr := safeDecodeImage(document.ImageData)
		if decodeErr != nil {
			return false, fmt.Errorf("打印图纸解码失败：%w", decodeErr)
		}
		if err := printer.drawImage(decoded); err != nil {
			return false, err
		}
	}
	if err := printer.endPage(); err != nil {
		return false, err
	}
	if win.EndDoc(dialog.HDC) <= 0 {
		return false, fmt.Errorf("打印任务提交失败")
	}
	completed = true
	return true, nil
}

func newNativeDocumentPrinter(hdc win.HDC) *nativeDocumentPrinter {
	width := win.GetDeviceCaps(hdc, win.HORZRES)
	height := win.GetDeviceCaps(hdc, win.VERTRES)
	dpiX := win.GetDeviceCaps(hdc, win.LOGPIXELSX)
	dpiY := win.GetDeviceCaps(hdc, win.LOGPIXELSY)
	marginX := dpiX * 6 / 10
	marginY := dpiY * 6 / 10
	return &nativeDocumentPrinter{
		hdc: hdc, pageWidth: width, pageHeight: height,
		left: marginX, right: width - marginX, top: marginY, bottom: height - marginY, y: marginY,
	}
}

func (printer *nativeDocumentPrinter) startPage() error {
	if win.StartPage(printer.hdc) <= 0 {
		return fmt.Errorf("无法开始打印页面")
	}
	printer.pageStarted = true
	printer.pageFinished = false
	printer.y = printer.top
	return nil
}

func (printer *nativeDocumentPrinter) endPage() error {
	if !printer.pageStarted || printer.pageFinished {
		return nil
	}
	if win.EndPage(printer.hdc) <= 0 {
		return fmt.Errorf("无法结束打印页面")
	}
	printer.pageFinished = true
	return nil
}

func (printer *nativeDocumentPrinter) newPage() error {
	if err := printer.endPage(); err != nil {
		return err
	}
	return printer.startPage()
}

func (printer *nativeDocumentPrinter) pointsToPixels(points int32) int32 {
	return win.MulDiv(points, win.GetDeviceCaps(printer.hdc, win.LOGPIXELSY), 72)
}

func (printer *nativeDocumentPrinter) drawText(text string, pointSize, weight, gapPoints int32) error {
	font := createPrinterFont(printer.hdc, pointSize, weight)
	if font == 0 {
		return fmt.Errorf("无法创建打印字体")
	}
	defer win.DeleteObject(win.HGDIOBJ(font))
	oldFont := win.SelectObject(printer.hdc, win.HGDIOBJ(font))
	if oldFont == 0 {
		return fmt.Errorf("无法选择打印字体")
	}
	defer win.SelectObject(printer.hdc, oldFont)
	win.SetBkMode(printer.hdc, win.TRANSPARENT)
	win.SetTextColor(printer.hdc, win.RGB(0, 0, 0))
	value, err := syscall.UTF16PtrFromString(text)
	if err != nil {
		return err
	}
	length := int32(len(syscall.StringToUTF16(text)) - 1)
	rect := win.RECT{Left: printer.left, Top: printer.y, Right: printer.right, Bottom: printer.bottom}
	format := uint32(win.DT_LEFT | win.DT_WORDBREAK | win.DT_NOPREFIX | win.DT_CALCRECT)
	if win.DrawTextEx(printer.hdc, value, length, &rect, format, nil) == 0 {
		return fmt.Errorf("无法计算打印文本布局")
	}
	height := rect.Bottom - rect.Top
	if height <= 0 {
		height = printer.pointsToPixels(pointSize + 3)
	}
	if printer.y+height > printer.bottom {
		if err := printer.newPage(); err != nil {
			return err
		}
		// StartPage 会重置打印机 DC 状态，换页后必须重新选入字体与文本绘制属性
		win.SelectObject(printer.hdc, win.HGDIOBJ(font))
		win.SetBkMode(printer.hdc, win.TRANSPARENT)
		win.SetTextColor(printer.hdc, win.RGB(0, 0, 0))
		rect = win.RECT{Left: printer.left, Top: printer.y, Right: printer.right, Bottom: printer.bottom}
	}
	rect.Bottom = printer.y + height
	format = uint32(win.DT_LEFT | win.DT_WORDBREAK | win.DT_NOPREFIX)
	if win.DrawTextEx(printer.hdc, value, length, &rect, format, nil) == 0 {
		return fmt.Errorf("无法输出打印文本")
	}
	printer.y += height + printer.pointsToPixels(gapPoints)
	return nil
}

func createPrinterFont(hdc win.HDC, pointSize, weight int32) win.HFONT {
	font := win.LOGFONT{LfHeight: -win.MulDiv(pointSize, win.GetDeviceCaps(hdc, win.LOGPIXELSY), 72), LfWeight: weight, LfCharSet: 1}
	face := syscall.StringToUTF16("Microsoft YaHei UI")
	copy(font.LfFaceName[:], face)
	return win.CreateFontIndirect(&font)
}

func (printer *nativeDocumentPrinter) drawImage(source image.Image) error {
	bounds := source.Bounds()
	width, height := bounds.Dx(), bounds.Dy()
	if width <= 0 || height <= 0 {
		return fmt.Errorf("图纸图片尺寸无效")
	}
	if int64(width)*int64(height) > 50_000_000 {
		return fmt.Errorf("图纸像素超过 5000 万，无法安全打印")
	}
	availableWidth := printer.right - printer.left
	availableHeight := printer.bottom - printer.y
	minimumHeight := win.GetDeviceCaps(printer.hdc, win.LOGPIXELSY) * 2
	if availableHeight < minimumHeight {
		if err := printer.newPage(); err != nil {
			return err
		}
		availableHeight = printer.bottom - printer.y
	}
	scale := math.Min(float64(availableWidth)/float64(width), float64(availableHeight)/float64(height))
	if scale <= 0 {
		return fmt.Errorf("打印页面没有足够空间显示图纸")
	}
	targetWidth := int32(math.Round(float64(width) * scale))
	targetHeight := int32(math.Round(float64(height) * scale))
	targetX := printer.left + (availableWidth-targetWidth)/2

	header := win.BITMAPINFOHEADER{
		BiSize: uint32(unsafe.Sizeof(win.BITMAPINFOHEADER{})), BiWidth: int32(width), BiHeight: -int32(height),
		BiPlanes: 1, BiBitCount: 32, BiCompression: win.BI_RGB, BiSizeImage: uint32(width * height * 4),
	}
	var bits unsafe.Pointer
	bitmap := win.CreateDIBSection(printer.hdc, &header, win.DIB_RGB_COLORS, &bits, 0, 0)
	if bitmap == 0 || bits == nil {
		return fmt.Errorf("无法创建图纸打印位图")
	}
	defer win.DeleteObject(win.HGDIOBJ(bitmap))
	pixels := unsafe.Slice((*byte)(bits), width*height*4)
	for y := 0; y < height; y++ {
		for x := 0; x < width; x++ {
			r, g, b, a := source.At(bounds.Min.X+x, bounds.Min.Y+y).RGBA()
			// 将透明/半透明像素按白纸底色做源覆盖合成，避免透明 PNG 打印成黑底
			invA := uint32(0xFFFF) - a
			outR := r + invA
			outG := g + invA
			outB := b + invA
			offset := (y*width + x) * 4
			pixels[offset] = byte(outB >> 8)
			pixels[offset+1] = byte(outG >> 8)
			pixels[offset+2] = byte(outR >> 8)
			pixels[offset+3] = 0
		}
	}
	memoryDC := win.CreateCompatibleDC(printer.hdc)
	if memoryDC == 0 {
		return fmt.Errorf("无法创建图纸打印上下文")
	}
	defer win.DeleteDC(memoryDC)
	oldBitmap := win.SelectObject(memoryDC, win.HGDIOBJ(bitmap))
	if oldBitmap == 0 {
		return fmt.Errorf("无法选择图纸打印位图")
	}
	defer win.SelectObject(memoryDC, oldBitmap)
	win.SetStretchBltMode(printer.hdc, win.HALFTONE)
	if !win.StretchBlt(printer.hdc, targetX, printer.y, targetWidth, targetHeight, memoryDC, 0, 0, int32(width), int32(height), win.SRCCOPY) {
		return fmt.Errorf("图纸输出到打印机失败")
	}
	printer.y += targetHeight
	return nil
}

// printDeliverySlip 输出针对 A5 激光打印机优化的无价带二维码送货单：
// 适配 A5 横向/纵向纸张、右上角高清二维码（附「App 扫码查单 / 签收」）、清晰细线表格、
// 预留「实收(改)」手写列与底部签字栏。
func (printer *nativeDocumentPrinter) printDeliverySlip(document *printDocument) error {
	dpiX := win.GetDeviceCaps(printer.hdc, win.LOGPIXELSX)
	dpiY := win.GetDeviceCaps(printer.hdc, win.LOGPIXELSY)
	// A5 激光打印标准边距（约 7mm × 6mm）
	marginX := win.MulDiv(dpiX, 7, 25)
	marginY := win.MulDiv(dpiY, 6, 25)
	printer.left = marginX
	printer.right = printer.pageWidth - marginX
	printer.top = marginY
	printer.bottom = printer.pageHeight - marginY

	if err := printer.startPage(); err != nil {
		return err
	}

	order := document.DeliveryOrder
	materials := document.DeliveryMaterials
	totalWidth := printer.right - printer.left
	qrSize := win.MulDiv(dpiX, 22, 25) // ~22mm 高清激光二维码

	drawHeader := func() error {
		headerTop := printer.y
		qrBoxWidth := qrSize + win.MulDiv(dpiX, 4, 25)
		textRight := printer.right - qrBoxWidth - win.MulDiv(dpiX, 3, 25)
		if textRight < printer.left+totalWidth/2 {
			textRight = printer.right
		}
		printer.drawBoxText(printer.left, printer.y, textRight, printer.y+printer.pointsToPixels(21), "送 货 单（无价联）", 16, win.FW_BOLD, win.DT_LEFT|win.DT_SINGLELINE)
		printer.y += printer.pointsToPixels(22)
		printer.drawBoxText(printer.left, printer.y, textRight, printer.y+printer.pointsToPixels(12), "【系统已建单】App 扫码可查询本单与办理签收；财务请在【待核价】核验，切勿重复补录。", 8, win.FW_NORMAL, win.DT_LEFT|win.DT_SINGLELINE)
		printer.y += printer.pointsToPixels(13)
		depDate := formatDocumentDateTime(order.DepartureTime)
		if len(depDate) >= 10 {
			depDate = depDate[:10]
		}
		meta1 := fmt.Sprintf("单号：%s    类型：%s    日期：%s", order.Code, order.Type, depDate)
		printer.drawBoxText(printer.left, printer.y, textRight, printer.y+printer.pointsToPixels(13), meta1, 9, win.FW_BOLD, win.DT_LEFT|win.DT_SINGLELINE)
		printer.y += printer.pointsToPixels(14)
		meta2 := fmt.Sprintf("客户：%s", displayMaterialValue(order.CustomerName))
		printer.drawBoxText(printer.left, printer.y, textRight, printer.y+printer.pointsToPixels(13), meta2, 9, win.FW_NORMAL, win.DT_LEFT|win.DT_SINGLELINE)
		printer.y += printer.pointsToPixels(15)

		if len(document.QRImageData) > 0 {
			if decoded, err := safeDecodeImage(document.QRImageData); err == nil {
				qrLeft := printer.right - qrSize
				_ = printer.drawImageAt(decoded, qrLeft, headerTop, qrSize, qrSize)
				captionTop := headerTop + qrSize + printer.pointsToPixels(1)
				printer.drawBoxText(qrLeft-win.MulDiv(dpiX, 2, 25), captionTop, printer.right, captionTop+printer.pointsToPixels(10), "App 扫码查单 / 签收", 7, win.FW_BOLD, win.DT_CENTER|win.DT_SINGLELINE)
				qrBottom := captionTop + printer.pointsToPixels(12)
				if qrBottom > printer.y {
					printer.y = qrBottom
				}
			}
		}
		return nil
	}

	colPct := []int32{6, 22, 19, 17, 7, 10, 10, 9}
	colTitles := []string{"序", "物料名称", "型号", "规格", "单位", "发货数量", "实收(改)", "备注"}
	colLeft := make([]int32, len(colPct))
	colRight := make([]int32, len(colPct))
	curX := printer.left
	for i, pct := range colPct {
		colLeft[i] = curX
		if i == len(colPct)-1 {
			colRight[i] = printer.right
		} else {
			curX += totalWidth * pct / 100
			colRight[i] = curX
		}
	}

	pen := win.GetStockObject(win.BLACK_PEN)
	drawRow := func(cells []string, height int32, bold bool, aligns []uint32) {
		if pen != 0 {
			oldPen := win.SelectObject(printer.hdc, pen)
			defer win.SelectObject(printer.hdc, oldPen)
		}
		weight := int32(win.FW_NORMAL)
		if bold {
			weight = win.FW_BOLD
		}
		pad := win.MulDiv(dpiX, 1, 25)
		top := printer.y
		bottom := top + height
		for i := range cells {
			win.MoveToEx(printer.hdc, int(colLeft[i]), int(top), nil)
			win.LineTo(printer.hdc, colRight[i], top)
			win.LineTo(printer.hdc, colRight[i], bottom)
			win.LineTo(printer.hdc, colLeft[i], bottom)
			win.LineTo(printer.hdc, colLeft[i], top)
			align := uint32(win.DT_LEFT | win.DT_VCENTER | win.DT_SINGLELINE | win.DT_END_ELLIPSIS)
			if aligns != nil && i < len(aligns) {
				align = aligns[i] | win.DT_VCENTER | win.DT_SINGLELINE | win.DT_END_ELLIPSIS
			}
			printer.drawBoxText(colLeft[i]+pad, top, colRight[i]-pad, bottom, cells[i], 9, weight, align)
		}
		printer.y = bottom
	}

	if err := drawHeader(); err != nil {
		return err
	}
	headerRowH := printer.pointsToPixels(17)
	bodyRowH := printer.pointsToPixels(16)
	footerReserve := printer.pointsToPixels(42)
	centerAll := []uint32{win.DT_CENTER, win.DT_CENTER, win.DT_CENTER, win.DT_CENTER, win.DT_CENTER, win.DT_CENTER, win.DT_CENTER, win.DT_CENTER}
	bodyAlign := []uint32{win.DT_CENTER, win.DT_LEFT, win.DT_LEFT, win.DT_LEFT, win.DT_CENTER, win.DT_RIGHT, win.DT_CENTER, win.DT_LEFT}

	drawRow(colTitles, headerRowH, true, centerAll)
	var totalQty float64
	for idx, m := range materials {
		if printer.y+bodyRowH+footerReserve > printer.bottom {
			if err := printer.newPage(); err != nil {
				return err
			}
			if err := drawHeader(); err != nil {
				return err
			}
			drawRow(colTitles, headerRowH, true, centerAll)
		}
		totalQty += m.Quantity
		drawRow([]string{
			fmt.Sprint(idx + 1),
			m.Name,
			m.Model,
			m.Specification,
			m.Unit,
			fmt.Sprintf("%g", m.Quantity),
			"",
			"",
		}, bodyRowH, false, bodyAlign)
	}

	// 合计行
	drawRow([]string{"", fmt.Sprintf("合计（共 %d 项）", len(materials)), "", "", "", fmt.Sprintf("%g", totalQty), "", ""}, bodyRowH, true, bodyAlign)

	// 底部批注与签字栏
	printer.y += printer.pointsToPixels(6)
	note := "备注/现场改动说明：" + strings.TrimSpace(order.Remark)
	printer.drawBoxText(printer.left, printer.y, printer.right, printer.y+printer.pointsToPixels(13), note, 9, win.FW_NORMAL, win.DT_LEFT|win.DT_SINGLELINE)
	printer.y += printer.pointsToPixels(16)
	signLine := "发货人：__________   送货人：__________   客户签收(盖章)：________________   日期：____年__月__日"
	printer.drawBoxText(printer.left, printer.y, printer.right, printer.y+printer.pointsToPixels(14), signLine, 9, win.FW_BOLD, win.DT_LEFT|win.DT_SINGLELINE)

	return printer.endPage()
}

func (printer *nativeDocumentPrinter) drawBoxText(left, top, right, bottom int32, text string, pointSize, weight int32, format uint32) {
	font := createPrinterFont(printer.hdc, pointSize, weight)
	if font == 0 {
		return
	}
	defer win.DeleteObject(win.HGDIOBJ(font))
	oldFont := win.SelectObject(printer.hdc, win.HGDIOBJ(font))
	if oldFont != 0 {
		defer win.SelectObject(printer.hdc, oldFont)
	}
	win.SetBkMode(printer.hdc, win.TRANSPARENT)
	win.SetTextColor(printer.hdc, win.RGB(0, 0, 0))
	ptr, err := syscall.UTF16PtrFromString(text)
	if err != nil {
		return
	}
	length := int32(len(syscall.StringToUTF16(text)) - 1)
	rect := win.RECT{Left: left, Top: top, Right: right, Bottom: bottom}
	win.DrawTextEx(printer.hdc, ptr, length, &rect, format|win.DT_NOPREFIX, nil)
}

func (printer *nativeDocumentPrinter) drawImageAt(source image.Image, targetX, targetY, targetWidth, targetHeight int32) error {
	bounds := source.Bounds()
	width, height := bounds.Dx(), bounds.Dy()
	if width <= 0 || height <= 0 {
		return fmt.Errorf("无效二维码图像")
	}
	header := win.BITMAPINFOHEADER{
		BiSize: uint32(unsafe.Sizeof(win.BITMAPINFOHEADER{})), BiWidth: int32(width), BiHeight: -int32(height),
		BiPlanes: 1, BiBitCount: 32, BiCompression: win.BI_RGB, BiSizeImage: uint32(width * height * 4),
	}
	var bits unsafe.Pointer
	bitmap := win.CreateDIBSection(printer.hdc, &header, win.DIB_RGB_COLORS, &bits, 0, 0)
	if bitmap == 0 || bits == nil {
		return fmt.Errorf("创建二维码位图失败")
	}
	defer win.DeleteObject(win.HGDIOBJ(bitmap))
	pixels := unsafe.Slice((*byte)(bits), width*height*4)
	for y := 0; y < height; y++ {
		for x := 0; x < width; x++ {
			r, g, b, _ := source.At(bounds.Min.X+x, bounds.Min.Y+y).RGBA()
			offset := (y*width + x) * 4
			pixels[offset] = byte(b >> 8)
			pixels[offset+1] = byte(g >> 8)
			pixels[offset+2] = byte(r >> 8)
			pixels[offset+3] = 0
		}
	}
	memoryDC := win.CreateCompatibleDC(printer.hdc)
	if memoryDC == 0 {
		return fmt.Errorf("创建二维码上下文失败")
	}
	defer win.DeleteDC(memoryDC)
	oldBitmap := win.SelectObject(memoryDC, win.HGDIOBJ(bitmap))
	if oldBitmap != 0 {
		defer win.SelectObject(memoryDC, oldBitmap)
	}
	win.SetStretchBltMode(printer.hdc, win.COLORONCOLOR)
	if !win.StretchBlt(printer.hdc, targetX, targetY, targetWidth, targetHeight, memoryDC, 0, 0, int32(width), int32(height), win.SRCCOPY) {
		return fmt.Errorf("输出二维码失败")
	}
	return nil
}
