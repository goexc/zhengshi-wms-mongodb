package api

import (
	"context"
	"net/http"
	"net/url"
	"strconv"
	"strings"
)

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
