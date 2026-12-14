package ui

import (
	"unsafe"

	"github.com/lxn/walk"
	"github.com/lxn/win"
)

const (
	mainWindowMinWidth      = 1024
	mainWindowMinHeight     = 640
	mainWindowDefaultWidth  = 1440
	mainWindowDefaultHeight = 840
)

func primarySystemDPI() int {
	hdc := win.GetDC(0)
	if hdc == 0 {
		return 96
	}
	defer win.ReleaseDC(0, hdc)
	dpi := int(win.GetDeviceCaps(hdc, win.LOGPIXELSX))
	if dpi < 96 {
		return 96
	}
	return dpi
}

func scalePixelsTo96DPI(px, dpi int) int {
	if dpi <= 96 {
		return px
	}
	return walk.IntTo96DPI(px, dpi)
}

func primaryMonitorWorkArea() walk.Rectangle {
	dpi := primarySystemDPI()
	monitor := win.MonitorFromWindow(0, win.MONITOR_DEFAULTTOPRIMARY)
	if monitor != 0 {
		var info win.MONITORINFO
		info.CbSize = uint32(unsafe.Sizeof(info))
		if win.GetMonitorInfo(monitor, &info) {
			work := info.RcWork
			width := scalePixelsTo96DPI(int(work.Right-work.Left), dpi)
			height := scalePixelsTo96DPI(int(work.Bottom-work.Top), dpi)
			if width > 0 && height > 0 {
				return walk.Rectangle{
					X:      scalePixelsTo96DPI(int(work.Left), dpi),
					Y:      scalePixelsTo96DPI(int(work.Top), dpi),
					Width:  width,
					Height: height,
				}
			}
		}
	}
	return virtualDesktopBounds()
}

func virtualDesktopBounds() walk.Rectangle {
	dpi := primarySystemDPI()
	bounds := walk.Rectangle{
		X:      scalePixelsTo96DPI(int(win.GetSystemMetrics(win.SM_XVIRTUALSCREEN)), dpi),
		Y:      scalePixelsTo96DPI(int(win.GetSystemMetrics(win.SM_YVIRTUALSCREEN)), dpi),
		Width:  scalePixelsTo96DPI(int(win.GetSystemMetrics(win.SM_CXVIRTUALSCREEN)), dpi),
		Height: scalePixelsTo96DPI(int(win.GetSystemMetrics(win.SM_CYVIRTUALSCREEN)), dpi),
	}
	if bounds.Width <= 0 || bounds.Height <= 0 {
		return walk.Rectangle{Width: 1920, Height: 1080}
	}
	return bounds
}

func (ui *mainUI) initialMainWindowBounds() walk.Rectangle {
	workArea := primaryMonitorWorkArea()
	desktop := virtualDesktopBounds()
	requested := walk.Rectangle{
		Width:  mainWindowDefaultWidth,
		Height: mainWindowDefaultHeight,
	}
	requested.X = workArea.X + (workArea.Width-requested.Width)/2
	requested.Y = workArea.Y + (workArea.Height-requested.Height)/2
	clampArea := workArea
	if ui.workspaceMatchesSession() && ui.cfg.Workspace.WindowBoundsSet {
		requested = walk.Rectangle{
			X: ui.cfg.Workspace.WindowX, Y: ui.cfg.Workspace.WindowY,
			Width: ui.cfg.Workspace.WindowWidth, Height: ui.cfg.Workspace.WindowHeight,
		}
		// 如果保存的坐标位于扩展屏上，则按虚拟桌面范围约束；主屏内按去除任务栏的工作区约束
		if requested.X < workArea.X || requested.X >= workArea.X+workArea.Width ||
			requested.Y < workArea.Y || requested.Y >= workArea.Y+workArea.Height {
			clampArea = desktop
		}
	}
	return clampWindowBounds(requested, clampArea, mainWindowMinWidth, mainWindowMinHeight)
}

func clampWindowBounds(requested, desktop walk.Rectangle, minWidth, minHeight int) walk.Rectangle {
	if desktop.Width <= 0 || desktop.Height <= 0 {
		desktop = walk.Rectangle{Width: 1920, Height: 1080}
	}
	width := requested.Width
	height := requested.Height
	if width < minWidth {
		width = minWidth
	}
	if height < minHeight {
		height = minHeight
	}
	if width > desktop.Width {
		width = desktop.Width
	}
	if height > desktop.Height {
		height = desktop.Height
	}
	x := requested.X
	y := requested.Y
	if x < desktop.X {
		x = desktop.X
	}
	if y < desktop.Y {
		y = desktop.Y
	}
	if x+width > desktop.X+desktop.Width {
		x = desktop.X + desktop.Width - width
	}
	if y+height > desktop.Y+desktop.Height {
		y = desktop.Y + desktop.Height - height
	}
	return walk.Rectangle{X: x, Y: y, Width: width, Height: height}
}

func validSavedWindowBounds(bounds walk.Rectangle) bool {
	return bounds.Width >= mainWindowMinWidth/2 && bounds.Height >= mainWindowMinHeight/2
}
