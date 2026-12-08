package ui

import (
	"context"
	"fmt"
	"net/url"
	"os/exec"
	"strings"
	"time"

	"github.com/lxn/walk"
)

const (
	windowsClientAppID = "zhengshi-wms-windows"
	clientVersionCode  = 10700
)

// resolveSafeUpdateDownloadURL 仅放行与当前 API 同源的 HTTPS（或内网 HTTP）版本下载地址。
func resolveSafeUpdateDownloadURL(rawDownloadURL, apiBaseURL string) string {
	raw := strings.TrimSpace(rawDownloadURL)
	baseText := strings.TrimRight(strings.TrimSpace(apiBaseURL), "/")
	if raw == "" || baseText == "" {
		return ""
	}
	baseParsed, err := url.Parse(baseText)
	if err != nil || baseParsed.Scheme == "" || baseParsed.Host == "" {
		return ""
	}
	var target *url.URL
	if strings.HasPrefix(raw, "/") {
		if strings.HasPrefix(raw, "//") {
			return ""
		}
		target, err = url.Parse(baseText + raw)
	} else {
		target, err = url.Parse(raw)
	}
	if err != nil || target == nil {
		return ""
	}
	if !strings.EqualFold(target.Scheme, baseParsed.Scheme) || !strings.EqualFold(target.Host, baseParsed.Host) {
		return ""
	}
	if !strings.HasPrefix(target.Path, "/app/version/download") {
		return ""
	}
	return target.String()
}

func openBrowserURL(targetURL string) error {
	return exec.Command("rundll32", "url.dll,FileProtocolHandler", targetURL).Start()
}

func (ui *mainUI) checkForWindowsUpdate(manual bool) {
	if ui == nil || ui.session == nil || ui.session.Client == nil {
		return
	}
	if manual && ui.status != nil {
		ui.status.SetText("正在检查 Windows 客户端新版本……")
		ui.status.SetTextColor(infoTextColor())
	}
	guardedGo(func() {
		ctx, cancel := context.WithTimeout(context.Background(), 8*time.Second)
		defer cancel()
		info, err := ui.session.Client.CheckAppVersion(ctx, "windows", clientVersionCode, clientVersion, windowsClientAppID)
		safeSync(ui.window, func() {
			if err != nil {
				if manual {
					walk.MsgBox(ui.window, "检查更新失败", requestFailureText(err), walk.MsgBoxIconWarning)
				}
				return
			}
			downloadURL := resolveSafeUpdateDownloadURL(info.DownloadURL, ui.cfg.APIBaseURL)
			if !info.HasUpdate || info.LatestVersionCode <= clientVersionCode || downloadURL == "" {
				if manual {
					walk.MsgBox(ui.window, "已是最新版本", fmt.Sprintf("当前版本 v%s (%d) 已是最新。", clientVersion, clientVersionCode), walk.MsgBoxIconInformation)
				}
				return
			}
			modeLabel := "可选更新"
			if strings.EqualFold(info.UpdateMode, "force") {
				modeLabel = "建议立即升级（服务端标记强制更新）"
			}
			if ui.status != nil {
				ui.status.SetText(fmt.Sprintf("发现新版本 v%s（%s），可在“工作区 -> 检查更新”下载安装。", info.LatestVersionName, modeLabel))
				ui.status.SetTextColor(warningTextColor())
			}
			if !manual && !strings.EqualFold(info.UpdateMode, "force") {
				return
			}
			message := fmt.Sprintf(
				"发现 Windows 客户端新版本：v%s（当前 v%s）\r\n策略：%s\r\n\r\n%s\r\n\r\n是否立即使用浏览器下载新版本安装包？",
				info.LatestVersionName, clientVersion, modeLabel, strings.TrimSpace(info.ReleaseNotes),
			)
			if walk.MsgBox(ui.window, info.Title, message, walk.MsgBoxYesNo|walk.MsgBoxIconInformation) == walk.DlgCmdYes {
				if openErr := openBrowserURL(downloadURL); openErr != nil {
					walk.MsgBox(ui.window, "打开浏览器失败", fmt.Sprintf("请手动访问下载地址：\r\n%s\r\n\r\n错误：%v", downloadURL, openErr), walk.MsgBoxIconWarning)
				}
			}
		})
	})
}
