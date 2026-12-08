package app_version

import (
	"api/internal/config"
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
	"bytes"
	"context"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"mime/multipart"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"testing"
	"time"

	"github.com/zeromicro/go-zero/core/conf"
	"github.com/zeromicro/go-zero/core/logx"
	"github.com/zeromicro/go-zero/rest/router"
	"go.mongodb.org/mongo-driver/bson/primitive"
)

func TestConfigOptionalAppReleaseDefaults(t *testing.T) {
	yamlData := []byte(`
Name: main
Host: 0.0.0.0
Port: 50000
Auth:
  AccessSecret: "test-secret"
  AccessExpire: 3600
Salt: "s"
Avatar: "a"
CacheRedis:
  Host: "127.0.0.1:6379"
Casbin:
  Redis: "127.0.0.1:6379"
  Pass: ""
  Conf: "etc/rbac_model.conf"
MongoDB:
  URI: "mongodb://127.0.0.1:27017"
  UserName: "u"
  Password: "p"
  Database: "d"
Ids:
  SystemInit: "1"
  Company: "1"
  Department: "1"
  Role: "1"
  User: "1"
Collections:
  SystemInit: "a"
  Company: "a"
  User: "a"
  Api: "a"
  Menu: "a"
  Department: "a"
  Role: "a"
  RoleMenu: "a"
  Supplier: "a"
OSS:
  EndPoint: "e"
  AccessKeyID: "k"
  AccessKeySecret: "s"
  Bucket: "b"
  Domain: "d"
COS:
  EndPoint: "e"
  SecretID: "k"
  SecretKey: "s"
  Bucket: "b"
  Domain: "d"
`)
	var cfg config.Config
	if err := conf.LoadFromYamlBytes(yamlData, &cfg); err != nil {
		t.Fatalf("legacy yaml without AppRelease should load cleanly: %v", err)
	}
	svcCtx := &svc.ServiceContext{Config: cfg}
	if got := MaxUploadBytes(svcCtx); got != 150<<20 {
		t.Fatalf("expected effective default MaxUploadBytes=150MB, got %d", got)
	}
	if got := KeepLatestFiles(svcCtx); got != 3 {
		t.Fatalf("expected effective default KeepLatestFiles=3, got %d", got)
	}
}

func TestEvaluateUpdateCrossVersionForce(t *testing.T) {
	v204Force := model.AppVersion{
		Id:          primitive.NewObjectID(),
		VersionName: "2.0.4",
		VersionCode: 204,
		ForceUpdate: true,
		FileName:    "v204.apk",
		FilePruned:  true, // even if old APK file was pruned, published force watermark stays effective
		Status:      code.AppVersionStatusPublished,
	}
	v205Optional := model.AppVersion{
		Id:                      primitive.NewObjectID(),
		VersionName:             "2.0.5",
		VersionCode:             205,
		MinSupportedVersionCode: 200,
		ForceUpdate:             false,
		FileName:                "v205.apk",
		FilePruned:              false,
		Status:                  code.AppVersionStatusPublished,
	}

	// Client on 203 must be forced to upgrade to 205 because 204 was mandatory.
	latest, mode, minCode := EvaluateUpdate(203, []model.AppVersion{v205Optional, v204Force})
	if latest == nil || latest.VersionCode != 205 {
		t.Fatalf("expected target 205, got %+v", latest)
	}
	if mode != code.AppUpdateModeForce {
		t.Fatalf("expected force update for 203, got %s", mode)
	}
	if minCode != 204 {
		t.Fatalf("expected effectiveMinCode 204, got %d", minCode)
	}

	// Client already on 204 receives optional update to 205.
	latest, mode, _ = EvaluateUpdate(204, []model.AppVersion{v205Optional, v204Force})
	if latest == nil || latest.VersionCode != 205 || mode != code.AppUpdateModeOptional {
		t.Fatalf("expected optional update to 205 for client 204, got mode=%s latest=%+v", mode, latest)
	}

	// Client already on 205 receives none.
	_, mode, _ = EvaluateUpdate(205, []model.AppVersion{v205Optional, v204Force})
	if mode != code.AppUpdateModeNone {
		t.Fatalf("expected none for client 205, got %s", mode)
	}

	// If mandatory 204 is disabled, client 203 falls back to optional update to 205.
	v204Disabled := v204Force
	v204Disabled.Status = code.AppVersionStatusDisabled
	_, mode, minCode = EvaluateUpdate(203, []model.AppVersion{v205Optional, v204Disabled})
	if mode != code.AppUpdateModeOptional || minCode != 200 {
		t.Fatalf("expected optional and minCode=200 after 204 disabled, got mode=%s minCode=%d", mode, minCode)
	}
}

func TestSelectProtectedVersionIDsProtectsLivePublished(t *testing.T) {
	v204Pub := model.AppVersion{Id: primitive.NewObjectID(), VersionCode: 204, FileName: "204.apk", Status: code.AppVersionStatusPublished}
	v205Draft := model.AppVersion{Id: primitive.NewObjectID(), VersionCode: 205, FileName: "205.apk", Status: code.AppVersionStatusDraft}
	v206Draft := model.AppVersion{Id: primitive.NewObjectID(), VersionCode: 206, FileName: "206.apk", Status: code.AppVersionStatusDraft}
	v207Draft := model.AppVersion{Id: primitive.NewObjectID(), VersionCode: 207, FileName: "207.apk", Status: code.AppVersionStatusDraft}

	protected := SelectProtectedVersionIDs([]model.AppVersion{v204Pub, v205Draft, v206Draft, v207Draft}, 3)
	if len(protected) != 3 {
		t.Fatalf("expected 3 protected versions, got %d", len(protected))
	}
	if !protected[v204Pub.Id] {
		t.Fatalf("live published version 204 must never be pruned")
	}
	if !protected[v207Draft.Id] || !protected[v206Draft.Id] {
		t.Fatalf("expected newest drafts 207 and 206 to fill remaining slots")
	}
	if protected[v205Draft.Id] {
		t.Fatalf("expected oldest draft 205 to be pruned")
	}
}

func TestSaveUploadedApkAndInspect(t *testing.T) {
	dir := t.TempDir()
	payload := append([]byte{0x50, 0x4B, 0x03, 0x04}, []byte("mock-android-apk-content-1234567890")...)
	sum := sha256.Sum256(payload)
	expectedHash := hex.EncodeToString(sum[:])

	info, err := SaveUploadedApk(dir, bytes.NewReader(payload), "wms_v2.0.4.apk", 1024*1024)
	if err != nil {
		t.Fatalf("SaveUploadedApk failed: %v", err)
	}
	if info.FileSize != int64(len(payload)) || info.Sha256 != expectedHash {
		t.Fatalf("unexpected upload metadata: %+v", info)
	}

	size, digest, err := InspectApkFile(dir, info.FileName)
	if err != nil {
		t.Fatalf("InspectApkFile failed: %v", err)
	}
	if size != info.FileSize || digest != expectedHash {
		t.Fatalf("inspect mismatch: size=%d digest=%s", size, digest)
	}

	// Reject non-.apk extension
	if _, err = SaveUploadedApk(dir, bytes.NewReader(payload), "bad.zip", 1024*1024); err == nil {
		t.Fatal("expected non-apk extension to fail")
	}
	// Reject invalid magic header and ensure no tmp leftovers
	if _, err = SaveUploadedApk(dir, bytes.NewReader([]byte("NOT_AN_APK_FILE")), "fake.apk", 1024*1024); err == nil {
		t.Fatal("expected invalid apk magic header to fail")
	}
	// Reject oversized file
	if _, err = SaveUploadedApk(dir, bytes.NewReader(payload), "big.apk", 10); err == nil {
		t.Fatal("expected oversized apk to fail")
	}
	// Reject path traversal filenames
	for _, bad := range []string{"../x.apk", "a/b.apk", `a\b.apk`, "a..apk", "plain.txt"} {
		if ValidateFileName(bad) {
			t.Fatalf("expected ValidateFileName(%q) to be false", bad)
		}
	}
	// Verify only the 1 valid apk exists in dir (no leftover .tmp files)
	entries, err := os.ReadDir(dir)
	if err != nil {
		t.Fatalf("readdir failed: %v", err)
	}
	if len(entries) != 1 || entries[0].Name() != info.FileName {
		t.Fatalf("unexpected leftover files in dir: %v", entries)
	}
}

func TestPruneOrphanFilesRespectsGracePeriod(t *testing.T) {
	dir := t.TempDir()
	now := time.Now()

	keepRef := filepath.Join(dir, "apk_ref.apk")
	freshOrphan := filepath.Join(dir, "apk_fresh.apk")
	staleOrphan := filepath.Join(dir, "apk_stale.apk")
	staleTmp := filepath.Join(dir, ".uploading_stale.tmp")

	for _, p := range []string{keepRef, freshOrphan, staleOrphan, staleTmp} {
		if err := os.WriteFile(p, []byte("PK\x03\x04demo"), 0o644); err != nil {
			t.Fatalf("write test file failed: %v", err)
		}
	}
	oldTime := now.Add(-3 * time.Hour)
	_ = os.Chtimes(keepRef, oldTime, oldTime)
	_ = os.Chtimes(staleOrphan, oldTime, oldTime)
	_ = os.Chtimes(staleTmp, oldTime, oldTime)

	pruneOrphanFiles(dir, map[string]bool{"apk_ref.apk": true}, now, 2*time.Hour, logx.WithContext(context.Background()))

	if _, err := os.Stat(keepRef); err != nil {
		t.Fatalf("referenced apk should remain: %v", err)
	}
	if _, err := os.Stat(freshOrphan); err != nil {
		t.Fatalf("fresh orphan within grace period should remain: %v", err)
	}
	if _, err := os.Stat(staleOrphan); !os.IsNotExist(err) {
		t.Fatalf("stale orphan apk should be removed")
	}
	if _, err := os.Stat(staleTmp); !os.IsNotExist(err) {
		t.Fatalf("stale tmp file should be removed")
	}
}

func TestUploadHandlerHTTP(t *testing.T) {
	dir := t.TempDir()
	svcCtx := &svc.ServiceContext{}
	svcCtx.Config.AppRelease.Dir = dir
	svcCtx.Config.AppRelease.MaxUploadMB = 5

	var body bytes.Buffer
	writer := multipart.NewWriter(&body)
	part, err := writer.CreateFormFile("file", "zhengshi-v2.0.4.apk")
	if err != nil {
		t.Fatalf("create form file failed: %v", err)
	}
	payload := append([]byte{0x50, 0x4B, 0x03, 0x04}, []byte("apk-bytes")...)
	_, _ = part.Write(payload)
	_ = writer.Close()

	req := httptest.NewRequest(http.MethodPost, "/app/version/upload", &body)
	req.Header.Set("Content-Type", writer.FormDataContentType())
	rec := httptest.NewRecorder()

	UploadHandler(svcCtx)(rec, req)

	if rec.Code != http.StatusOK {
		t.Fatalf("expected HTTP 200, got %d", rec.Code)
	}
	var resp types.AppVersionUploadResponse
	if err = json.Unmarshal(rec.Body.Bytes(), &resp); err != nil {
		t.Fatalf("decode upload response failed: %v", err)
	}
	if resp.Code != http.StatusOK || resp.Data.FileName == "" || resp.Data.FileSize != int64(len(payload)) {
		t.Fatalf("unexpected upload response: %+v", resp)
	}
}

func TestDownloadRouterDispatch(t *testing.T) {
	base := router.NewRouter()
	hitBase := false
	_ = base.Handle(http.MethodGet, "/health", http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		hitBase = true
		w.WriteHeader(http.StatusOK)
	}))

	wrapped := NewDownloadRouter(base, &svc.ServiceContext{})

	// Non-download route delegates to base router
	rec1 := httptest.NewRecorder()
	wrapped.ServeHTTP(rec1, httptest.NewRequest(http.MethodGet, "/health", nil))
	if !hitBase || rec1.Code != http.StatusOK {
		t.Fatalf("expected base router to handle /health, got code=%d hitBase=%v", rec1.Code, hitBase)
	}

	// Download route without valid id is intercepted and returns 400 (not 404 from base router)
	rec2 := httptest.NewRecorder()
	wrapped.ServeHTTP(rec2, httptest.NewRequest(http.MethodGet, DownloadRoutePath+"?id=bad", nil))
	if rec2.Code != http.StatusBadRequest {
		t.Fatalf("expected download handler 400 for invalid id, got %d", rec2.Code)
	}
}

func TestWindowsPackageUploadAndPlatformPruningIsolation(t *testing.T) {
	dir := t.TempDir()
	exePayload := append([]byte{0x4D, 0x5A}, []byte("mock-windows-pe-installer")...)
	info, err := SaveUploadedPackage(dir, bytes.NewReader(exePayload), "zhengshi-wms-setup.exe", code.AppPlatformWindows, 1024*1024)
	if err != nil {
		t.Fatalf("SaveUploadedPackage(windows .exe) failed: %v", err)
	}
	if !ValidateFileNameForPlatform(code.AppPlatformWindows, info.FileName) {
		t.Fatalf("expected valid windows filename, got %s", info.FileName)
	}
	if ValidateFileNameForPlatform(code.AppPlatformAndroid, info.FileName) {
		t.Fatalf("android validator must reject windows .exe file %s", info.FileName)
	}
	size, digest, err := InspectPackageFile(dir, code.AppPlatformWindows, info.FileName)
	if err != nil || size != info.FileSize || digest != info.Sha256 {
		t.Fatalf("InspectPackageFile(windows) mismatch: size=%d digest=%s err=%v", size, digest, err)
	}
	// Reject wrong magic bytes for .exe
	if _, err = SaveUploadedPackage(dir, bytes.NewReader([]byte("PK\x03\x04not-pe")), "fake.exe", code.AppPlatformWindows, 1024*1024); err == nil {
		t.Fatal("expected invalid PE magic for .exe to fail")
	}

	// Cross-platform pruning isolation: 3 newer Windows drafts must not prune Android live APK
	a1 := model.AppVersion{Id: primitive.NewObjectID(), AppId: code.DefaultAppID, Platform: code.AppPlatformAndroid, VersionCode: 204, FileName: "a204.apk", Status: code.AppVersionStatusPublished}
	w1 := model.AppVersion{Id: primitive.NewObjectID(), AppId: code.DefaultWindowsAppID, Platform: code.AppPlatformWindows, VersionCode: 10800, FileName: "w1.exe", Status: code.AppVersionStatusDraft}
	w2 := model.AppVersion{Id: primitive.NewObjectID(), AppId: code.DefaultWindowsAppID, Platform: code.AppPlatformWindows, VersionCode: 10801, FileName: "w2.exe", Status: code.AppVersionStatusDraft}
	w3 := model.AppVersion{Id: primitive.NewObjectID(), AppId: code.DefaultWindowsAppID, Platform: code.AppPlatformWindows, VersionCode: 10802, FileName: "w3.exe", Status: code.AppVersionStatusDraft}
	protected := SelectProtectedVersionIDs([]model.AppVersion{a1, w1, w2, w3}, 2)
	if !protected[a1.Id] {
		t.Fatal("android published release must remain protected regardless of windows drafts")
	}
	if !protected[w3.Id] || !protected[w2.Id] || protected[w1.Id] {
		t.Fatalf("windows group should protect latest 2 only, got %+v", protected)
	}
}
