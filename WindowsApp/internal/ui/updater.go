package ui

import (
	"context"
	"crypto/sha256"
	"encoding/hex"
	"fmt"
	"io"
	"net/url"
	"os"
	"os/exec"
	"path"
	"path/filepath"
	"strconv"
	"strings"
	"time"

	"github.com/lxn/walk"

	"zhengshi-wms-windowsapp/internal/api"
)

const windowsClientAppID = "zhengshi-wms-windows"

// clientVersionCodeOverride 可选由构建期 -ldflags "-X ...clientVersionCodeOverride=10700" 注入（Go -X 仅支持 string）；
// 未注入或无法解析为正整数时自动从 clientVersion (major.minor.patch) 推导。
var clientVersionCodeOverride = ""

// parseClientVersionCode 将语义化版本号（如 "1.7.0" / "v1.7.2-rc1"）转换为整数 versionCode（major*10000 + minor*100 + patch）。
func parseClientVersionCode(version string) int64 {
	trimmed := strings.TrimSpace(version)
	trimmed = strings.TrimPrefix(trimmed, "v")
	trimmed = strings.TrimPrefix(trimmed, "V")
	if idx := strings.IndexAny(trimmed, "-+"); idx >= 0 {
		trimmed = trimmed[:idx]
	}
	parts := strings.Split(trimmed, ".")
	if len(parts) < 2 {
		return 0
	}
	major, err1 := strconv.ParseInt(parts[0], 10, 64)
	minor, err2 := strconv.ParseInt(parts[1], 10, 64)
	if err1 != nil || err2 != nil || major < 0 || minor < 0 || minor >= 100 {
		return 0
	}
	var patch int64
	if len(parts) >= 3 {
		parsedPatch, err3 := strconv.ParseInt(parts[2], 10, 64)
		if err3 != nil || parsedPatch < 0 || parsedPatch >= 100 {
			return 0
		}
		patch = parsedPatch
	}
	return major*10000 + minor*100 + patch
}

func currentClientVersionCode() int64 {
	if trimmed := strings.TrimSpace(clientVersionCodeOverride); trimmed != "" {
		if parsed, err := strconv.ParseInt(trimmed, 10, 64); err == nil && parsed > 0 {
			return parsed
		}
	}
	if derived := parseClientVersionCode(clientVersion); derived > 0 {
		return derived
	}
	return 10700
}

func isValidSHA256Hex(value string) bool {
	trimmed := strings.TrimSpace(value)
	if len(trimmed) != 64 {
		return false
	}
	_, err := hex.DecodeString(trimmed)
	return err == nil
}

// resolveSafeUpdateDownloadURL 仅放行与当前 API 同源且规范化路径位于 /app/version/download 的版本下载地址。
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
	cleanedPath := path.Clean("/" + target.Path)
	if cleanedPath != "/app/version/download" && !strings.HasPrefix(cleanedPath, "/app/version/download/") {
		return ""
	}
	return target.String()
}

func safeUpdateInstallerExtension(fileName string) string {
	ext := strings.ToLower(filepath.Ext(strings.TrimSpace(fileName)))
	switch ext {
	case ".exe", ".msi", ".zip":
		return ext
	default:
		return ".exe"
	}
}

func sanitizeVersionFileToken(version string) string {
	var b strings.Builder
	for _, r := range strings.TrimSpace(version) {
		if (r >= '0' && r <= '9') || (r >= 'a' && r <= 'z') || (r >= 'A' && r <= 'Z') || r == '.' || r == '-' || r == '_' {
			b.WriteRune(r)
		}
	}
	if b.Len() == 0 {
		return "latest"
	}
	return b.String()
}

// downloadAndVerifyInstaller 将更新安装包下载至系统临时目录，并严格校验文件大小与 SHA-256 摘要。
// 校验失败时立即删除异常文件，避免执行被篡改或截断的安装包。
func downloadAndVerifyInstaller(
	ctx context.Context,
	client *api.Client,
	downloadURL string,
	expectedSize int64,
	expectedSHA256 string,
	versionName string,
) (string, error) {
	expectedHash := strings.ToLower(strings.TrimSpace(expectedSHA256))
	if !isValidSHA256Hex(expectedHash) {
		return "", fmt.Errorf("服务端未提供有效的 SHA-256 校验摘要，已拒绝下载安装")
	}
	tempDir := os.TempDir()
	token := sanitizeVersionFileToken(versionName)
	tempFile, err := os.CreateTemp(tempDir, fmt.Sprintf("ZhengshiWMS-update-%s-*.partial", token))
	if err != nil {
		return "", fmt.Errorf("创建临时安装包文件失败：%w", err)
	}
	partialPath := tempFile.Name()
	success := false
	defer func() {
		_ = tempFile.Close()
		if !success {
			_ = os.Remove(partialPath)
		}
	}()

	hasher := sha256.New()
	written, remoteFileName, downloadErr := client.DownloadUpdateStream(ctx, downloadURL, io.MultiWriter(tempFile, hasher))
	if downloadErr != nil {
		return "", downloadErr
	}
	if closeErr := tempFile.Close(); closeErr != nil {
		return "", fmt.Errorf("写入临时安装包失败：%w", closeErr)
	}
	if expectedSize > 0 && written != expectedSize {
		return "", fmt.Errorf("安装包大小校验未通过（实际 %d 字节 / 期望 %d 字节），已自动删除", written, expectedSize)
	}
	actualHash := hex.EncodeToString(hasher.Sum(nil))
	if actualHash != expectedHash {
		return "", fmt.Errorf("安装包 SHA-256 完整性校验未通过，已自动删除异常文件")
	}

	ext := safeUpdateInstallerExtension(remoteFileName)
	finalPath := filepath.Join(tempDir, fmt.Sprintf("ZhengshiWMS-update-%s-%s%s", token, actualHash[:8], ext))
	_ = os.Remove(finalPath)
	if renameErr := os.Rename(partialPath, finalPath); renameErr != nil {
		return "", fmt.Errorf("保存校验通过的安装包失败：%w", renameErr)
	}
	success = true
	return finalPath, nil
}

func launchLocalInstaller(installerPath string) error {
	ext := strings.ToLower(filepath.Ext(installerPath))
	switch ext {
	case ".exe":
		return exec.Command(installerPath).Start()
	case ".msi":
		return exec.Command("msiexec", "/i", installerPath).Start()
	default:
		return exec.Command("explorer.exe", "/select,"+installerPath).Start()
	}
}

func (ui *mainUI) checkForWindowsUpdate(manual bool) {
	if ui == nil || ui.session == nil || ui.session.Client == nil {
		return
	}
	localCode := currentClientVersionCode()
	if manual && ui.status != nil {
		ui.status.SetText("正在检查 Windows 客户端新版本……")
		ui.status.SetTextColor(infoTextColor())
	}
	guardedGo(func() {
		ctx, cancel := context.WithTimeout(context.Background(), 8*time.Second)
		defer cancel()
		info, err := ui.session.Client.CheckAppVersion(ctx, "windows", localCode, clientVersion, windowsClientAppID)
		safeSync(ui.window, func() {
			if err != nil {
				if manual {
					walk.MsgBox(ui.window, "检查更新失败", requestFailureText(err), walk.MsgBoxIconWarning)
				}
				return
			}
			if !info.HasUpdate || info.LatestVersionCode <= localCode {
				if manual {
					walk.MsgBox(ui.window, "已是最新版本", fmt.Sprintf("当前版本 v%s (%d) 已是最新。", clientVersion, localCode), walk.MsgBoxIconInformation)
				}
				return
			}
			downloadURL := resolveSafeUpdateDownloadURL(info.DownloadURL, ui.cfg.APIBaseURL)
			if downloadURL == "" {
				if manual || strings.EqualFold(info.UpdateMode, "force") {
					walk.MsgBox(ui.window, "更新配置异常", fmt.Sprintf("检测到新版本 v%s (%d)，但服务端返回的下载地址未通过同源校验，请联系管理员核查版本发布配置。", info.LatestVersionName, info.LatestVersionCode), walk.MsgBoxIconWarning)
				}
				return
			}
			isForce := strings.EqualFold(info.UpdateMode, "force")
			modeLabel := "可选更新"
			if isForce {
				modeLabel = "强制更新（当前版本已停止支持）"
			}
			if ui.status != nil {
				ui.status.SetText(fmt.Sprintf("发现新版本 v%s（%s），可在“工作区 -> 检查更新”下载安装。", info.LatestVersionName, modeLabel))
				ui.status.SetTextColor(warningTextColor())
			}
			if !manual && !isForce {
				return
			}
			title := strings.TrimSpace(info.Title)
			if title == "" {
				title = fmt.Sprintf("发现新版本 v%s", info.LatestVersionName)
			}
			message := fmt.Sprintf(
				"发现 Windows 客户端新版本：v%s（当前 v%s）\r\n策略：%s\r\n\r\n%s\r\n\r\n是否立即下载、校验 SHA-256 完整性并启动安装？",
				info.LatestVersionName, clientVersion, modeLabel, strings.TrimSpace(info.ReleaseNotes),
			)
			if walk.MsgBox(ui.window, title, message, walk.MsgBoxYesNo|walk.MsgBoxIconInformation) != walk.DlgCmdYes {
				if isForce {
					walk.MsgBox(ui.window, "需要强制更新", "当前客户端版本已低于服务端最低支持版本，必须升级后才能继续使用，窗口即将关闭。", walk.MsgBoxIconWarning)
					ui.window.Close()
				}
				return
			}
			if ui.status != nil {
				ui.status.SetText(fmt.Sprintf("正在下载并校验 Windows 更新包 v%s……", info.LatestVersionName))
				ui.status.SetTextColor(infoTextColor())
			}
			guardedGo(func() {
				dlCtx, dlCancel := context.WithTimeout(context.Background(), 10*time.Minute)
				defer dlCancel()
				localInstaller, dlErr := downloadAndVerifyInstaller(dlCtx, ui.session.Client, downloadURL, info.FileSize, info.SHA256, info.LatestVersionName)
				safeSync(ui.window, func() {
					if dlErr != nil {
						if ui.status != nil {
							ui.status.SetText("更新包下载或校验失败：" + dlErr.Error())
							ui.status.SetTextColor(dangerTextColor())
						}
						walk.MsgBox(ui.window, "更新下载校验失败", dlErr.Error(), walk.MsgBoxIconError)
						if isForce {
							ui.window.Close()
						}
						return
					}
					if ui.status != nil {
						ui.status.SetText("更新包 SHA-256 校验通过，正在启动安装程序……")
						ui.status.SetTextColor(infoTextColor())
					}
					if launchErr := launchLocalInstaller(localInstaller); launchErr != nil {
						walk.MsgBox(ui.window, "启动安装程序失败", fmt.Sprintf("安装包已通过 SHA-256 校验并保存至：\r\n%s\r\n\r\n请手动双击运行。\r\n错误：%v", localInstaller, launchErr), walk.MsgBoxIconWarning)
						return
					}
					if isForce {
						ui.window.Close()
					}
				})
			})
		})
	})
}
