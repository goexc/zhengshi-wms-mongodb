package ui

import (
	"bytes"
	"context"
	"crypto/sha256"
	"encoding/binary"
	"encoding/hex"
	"hash/crc32"
	"math"
	"math/big"
	"net/http"
	"net/http/httptest"
	"os"
	"strings"
	"testing"

	"zhengshi-wms-windowsapp/internal/api"
)

func TestParseClientVersionCode(t *testing.T) {
	cases := []struct {
		version string
		want    int64
	}{
		{"1.7.0", 10700},
		{"2.0.0", 20000},
		{"v2.12.3", 21203},
		{"1.8.5-rc1", 10805},
		{"2.0", 20000},
		{"invalid", 0},
		{"1.100.0", 0},
	}
	for _, tc := range cases {
		if got := parseClientVersionCode(tc.version); got != tc.want {
			t.Fatalf("parseClientVersionCode(%q) = %d, want %d", tc.version, got, tc.want)
		}
	}
}

func TestCurrentClientVersionCodeOverride(t *testing.T) {
	oldOverride := clientVersionCodeOverride
	oldVersion := clientVersion
	t.Cleanup(func() {
		clientVersionCodeOverride = oldOverride
		clientVersion = oldVersion
	})

	clientVersion = "1.7.0"
	clientVersionCodeOverride = ""
	if got := currentClientVersionCode(); got != 10700 {
		t.Fatalf("expected derived versionCode 10700, got %d", got)
	}

	clientVersionCodeOverride = "20305"
	if got := currentClientVersionCode(); got != 20305 {
		t.Fatalf("expected override versionCode 20305, got %d", got)
	}

	clientVersionCodeOverride = "not-a-number"
	if got := currentClientVersionCode(); got != 10700 {
		t.Fatalf("expected invalid override to fall back to derived 10700, got %d", got)
	}
}

func TestResolveSafeUpdateDownloadURLRejectsTraversalAndForeignOrigin(t *testing.T) {
	base := "https://wmsx.api.goexc.cn:1443"
	if got := resolveSafeUpdateDownloadURL("/app/version/download?id=abc", base); got != base+"/app/version/download?id=abc" {
		t.Fatalf("unexpected resolved same-origin URL: %q", got)
	}
	if got := resolveSafeUpdateDownloadURL("/app/version/download/../../evil.exe", base); got != "" {
		t.Fatalf("expected path traversal URL to be rejected, got %q", got)
	}
	if got := resolveSafeUpdateDownloadURL("https://evil.example.com/app/version/download?id=abc", base); got != "" {
		t.Fatalf("expected foreign origin URL to be rejected, got %q", got)
	}
	if got := resolveSafeUpdateDownloadURL("//evil.example.com/app/version/download", base); got != "" {
		t.Fatalf("expected protocol-relative URL to be rejected, got %q", got)
	}
}

func TestDownloadAndVerifyInstallerSHA256AndSize(t *testing.T) {
	payload := []byte("fake-windows-installer-binary-payload-v1.8.0")
	sum := sha256.Sum256(payload)
	goodHash := hex.EncodeToString(sum[:])

	server := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("Content-Disposition", `attachment; filename="ZhengshiWMS-1.8.0.exe"`)
		_, _ = w.Write(payload)
	}))
	defer server.Close()

	client := api.NewClient(server.URL)
	downloadURL := server.URL + "/app/version/download?id=1"

	// Valid hash and size succeeds and produces a verified file
	path, err := downloadAndVerifyInstaller(context.Background(), client, downloadURL, int64(len(payload)), goodHash, "1.8.0")
	if err != nil {
		t.Fatalf("expected valid installer verification to succeed, got: %v", err)
	}
	defer os.Remove(path)
	if !strings.HasSuffix(path, ".exe") {
		t.Fatalf("expected .exe suffix, got %q", path)
	}

	// Tampered hash fails and cleans up temp file
	badHash := strings.Repeat("a", 64)
	if _, err := downloadAndVerifyInstaller(context.Background(), client, downloadURL, int64(len(payload)), badHash, "1.8.0"); err == nil || !strings.Contains(err.Error(), "SHA-256") {
		t.Fatalf("expected SHA-256 mismatch error, got: %v", err)
	}

	// Wrong file size fails
	if _, err := downloadAndVerifyInstaller(context.Background(), client, downloadURL, int64(len(payload)+10), goodHash, "1.8.0"); err == nil || !strings.Contains(err.Error(), "大小校验") {
		t.Fatalf("expected file size mismatch error, got: %v", err)
	}
}

func TestExactRatAndFiniteFloatHelpers(t *testing.T) {
	sum := new(big.Rat).Add(exactRatFromFloat(0.1), exactRatFromFloat(0.2))
	want := exactRatFromFloat(0.3)
	if sum.Cmp(want) != 0 {
		t.Fatalf("expected exact 0.1 + 0.2 == 0.3, got %v vs %v", sum, want)
	}
	if isFiniteFloat(math.NaN()) || isFiniteFloat(math.Inf(1)) || isFiniteFloat(math.Inf(-1)) {
		t.Fatal("expected NaN/Inf to be rejected")
	}
	if !isFiniteFloat(12.345) {
		t.Fatal("expected finite float to pass")
	}
}

func TestSafeDecodeImageRejectsOversizedHeaderWithoutOOM(t *testing.T) {
	// Minimal valid PNG header claiming 20000x20000 pixels (400M pixels > 50M limit)
	var buf bytes.Buffer
	buf.Write([]byte{0x89, 'P', 'N', 'G', '\r', '\n', 0x1a, '\n'})
	ihdr := make([]byte, 13)
	binary.BigEndian.PutUint32(ihdr[0:4], 20000)
	binary.BigEndian.PutUint32(ihdr[4:8], 20000)
	ihdr[8] = 8 // bit depth
	ihdr[9] = 2 // RGB
	_ = binary.Write(&buf, binary.BigEndian, uint32(len(ihdr)))
	buf.WriteString("IHDR")
	buf.Write(ihdr)
	crc := crc32.ChecksumIEEE(append([]byte("IHDR"), ihdr...))
	_ = binary.Write(&buf, binary.BigEndian, crc)

	if _, err := safeDecodeImage(buf.Bytes()); err == nil || !strings.Contains(err.Error(), "安全解码上限") {
		t.Fatalf("expected oversized image header to be rejected before pixel decode, got: %v", err)
	}
}
