package ui

import (
	"testing"

	"zhengshi-wms-windowsapp/internal/config"
)

func TestScalePixelsTo96DPI(t *testing.T) {
	if got := scalePixelsTo96DPI(3840, 192); got != 1920 {
		t.Fatalf("scalePixelsTo96DPI(3840, 192) = %d, want 1920", got)
	}
	if got := scalePixelsTo96DPI(1920, 96); got != 1920 {
		t.Fatalf("scalePixelsTo96DPI(1920, 96) = %d, want 1920", got)
	}
}

func TestResolveSafeUpdateDownloadURL(t *testing.T) {
	base := "https://wmsx.api.goexc.cn:1443"
	if got := resolveSafeUpdateDownloadURL("/app/version/download?id=abc&v=10800", base); got != base+"/app/version/download?id=abc&v=10800" {
		t.Fatalf("relative download url = %q", got)
	}
	if got := resolveSafeUpdateDownloadURL("https://evil.example.com/app/version/download?id=abc", base); got != "" {
		t.Fatalf("cross-origin url must be rejected, got %q", got)
	}
	if got := resolveSafeUpdateDownloadURL("https://wmsx.api.goexc.cn:1443/other/file.exe", base); got != "" {
		t.Fatalf("non-download path must be rejected, got %q", got)
	}
}

func TestEnvironmentBannerAndOperationModuleKey(t *testing.T) {
	prodLabel, _, _ := environmentBanner(config.DefaultAPIBaseURL)
	if prodLabel != "线上生产环境" {
		t.Fatalf("default env label = %q", prodLabel)
	}
	localLabel, _, _ := environmentBanner("http://127.0.0.1:50000")
	if localLabel != "本地/内网环境" {
		t.Fatalf("local env label = %q", localLabel)
	}
	if got := operationModuleKey("/customer/acceptance/redeem"); got != "customer_acceptance" {
		t.Fatalf("acceptance module key = %q", got)
	}
	if got := operationModuleKey("/customer/invoice/void"); got != "customer_invoice" {
		t.Fatalf("invoice module key = %q", got)
	}
}
