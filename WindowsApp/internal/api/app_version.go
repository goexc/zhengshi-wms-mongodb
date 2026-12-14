package api

import (
	"context"
	"fmt"
	"io"
	"mime"
	"net/http"
	"net/url"
	"strconv"
	"strings"
	"time"
)

const maxInstallerDownloadBytes = int64(512 << 20)

type AppVersionCheckData struct {
	HasUpdate               bool   `json:"has_update"`
	UpdateMode              string `json:"update_mode"`
	LatestVersionName       string `json:"latest_version_name"`
	LatestVersionCode       int64  `json:"latest_version_code"`
	MinSupportedVersionCode int64  `json:"min_supported_version_code"`
	Title                   string `json:"title"`
	ReleaseNotes            string `json:"release_notes"`
	DownloadURL             string `json:"download_url"`
	FileSize                int64  `json:"file_size"`
	SHA256                  string `json:"sha256"`
	PublishedAt             int64  `json:"published_at"`
}

func (c *Client) BaseURL() string {
	return c.baseURL
}

func (c *Client) CheckAppVersion(ctx context.Context, platform string, versionCode int64, versionName, appID string) (AppVersionCheckData, error) {
	values := url.Values{}
	values.Set("platform", strings.TrimSpace(platform))
	values.Set("version_code", strconv.FormatInt(versionCode, 10))
	if trimmed := strings.TrimSpace(versionName); trimmed != "" {
		values.Set("version_name", trimmed)
	}
	if trimmed := strings.TrimSpace(appID); trimmed != "" {
		values.Set("app_id", trimmed)
	}
	var data AppVersionCheckData
	if err := c.do(ctx, http.MethodGet, "/app/version/check", values, nil, &data); err != nil {
		return AppVersionCheckData{}, err
	}
	return data, nil
}

// DownloadUpdateStream streams a release installer from targetURL into dst while enforcing
// same-origin redirect safety and a bounded maximum file size.
func (c *Client) DownloadUpdateStream(ctx context.Context, targetURL string, dst io.Writer) (int64, string, error) {
	parsedTarget, err := url.Parse(strings.TrimSpace(targetURL))
	if err != nil || parsedTarget.Scheme == "" || parsedTarget.Host == "" {
		return 0, "", fmt.Errorf("更新包下载地址无效")
	}
	req, err := http.NewRequestWithContext(ctx, http.MethodGet, parsedTarget.String(), nil)
	if err != nil {
		return 0, "", err
	}
	streamClient := &http.Client{
		Transport: c.http.Transport,
		Timeout:   10 * time.Minute,
		CheckRedirect: func(next *http.Request, via []*http.Request) error {
			if len(via) >= 5 {
				return fmt.Errorf("更新包重定向次数过多")
			}
			if !strings.EqualFold(next.URL.Scheme, parsedTarget.Scheme) || !strings.EqualFold(next.URL.Host, parsedTarget.Host) {
				return fmt.Errorf("更新包拒绝跨源重定向至 %s", next.URL.Host)
			}
			return nil
		},
	}
	resp, err := streamClient.Do(req)
	if err != nil {
		return 0, "", &TransportError{Err: err}
	}
	defer resp.Body.Close()
	if resp.StatusCode != http.StatusOK {
		return 0, "", fmt.Errorf("下载更新包失败（HTTP %d）", resp.StatusCode)
	}
	fileName := ""
	if disp := strings.TrimSpace(resp.Header.Get("Content-Disposition")); disp != "" {
		if _, params, parseErr := mime.ParseMediaType(disp); parseErr == nil {
			fileName = strings.TrimSpace(params["filename"])
		}
	}
	limited := io.LimitReader(resp.Body, maxInstallerDownloadBytes+1)
	written, err := io.Copy(dst, limited)
	if err != nil {
		return written, fileName, &TransportError{Err: err}
	}
	if written > maxInstallerDownloadBytes {
		return written, fileName, fmt.Errorf("更新包体积超过安全上限")
	}
	return written, fileName, nil
}
