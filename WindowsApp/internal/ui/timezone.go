package ui

import (
	"net/url"
	"strings"
	"sync"
	"time"

	"github.com/lxn/walk"

	"zhengshi-wms-windowsapp/internal/config"
)

var (
	businessLocOnce sync.Once
	businessLoc     *time.Location
)

// businessLocation 统一按 Asia/Shanghai（UTC+8）解析与构造业务自然日时间戳。
func businessLocation() *time.Location {
	businessLocOnce.Do(func() {
		loc, err := time.LoadLocation("Asia/Shanghai")
		if err != nil {
			loc = time.FixedZone("CST", 8*3600)
		}
		businessLoc = loc
	})
	return businessLoc
}

func environmentBanner(baseURL string) (label string, tooltip string, color walk.Color) {
	trimmed := strings.TrimRight(strings.TrimSpace(baseURL), "/")
	defaultURL := strings.TrimRight(config.DefaultAPIBaseURL, "/")
	if trimmed == "" || strings.EqualFold(trimmed, defaultURL) {
		return "线上生产环境", "当前所有业务操作直接访问生产数据", dangerTextColor()
	}
	if parsed, err := url.Parse(trimmed); err == nil {
		host := strings.ToLower(parsed.Hostname())
		if host == "localhost" || host == "127.0.0.1" || host == "::1" ||
			strings.HasPrefix(host, "192.168.") || strings.HasPrefix(host, "10.") {
			return "本地/内网环境", "当前连接至本地或内网测试服务：" + trimmed, infoTextColor()
		}
	}
	return "自定义服务环境", "当前连接至自定义后端地址：" + trimmed, warningTextColor()
}
