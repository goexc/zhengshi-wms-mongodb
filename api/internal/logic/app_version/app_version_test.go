package app_version

import (
	"api/internal/config"
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/code"
	"archive/zip"
	"bytes"
	"context"
	"crypto/sha256"
	"encoding/binary"
	"encoding/hex"
	"encoding/json"
	"mime/multipart"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"testing"
	"time"
	"unicode/utf16"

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

func buildSyntheticAXML(pkg, versionName string, versionCode uint32, useUTF8 bool) []byte {
	stringsList := []string{
		"http://schemas.android.com/apk/res/android", // 0
		"versionCode", // 1
		"versionName", // 2
		"package",     // 3
		"manifest",    // 4
		pkg,           // 5
		versionName,   // 6
	}

	// Build string pool data
	var strData bytes.Buffer
	offsets := make([]uint32, len(stringsList))
	for i, s := range stringsList {
		offsets[i] = uint32(strData.Len())
		if useUTF8 {
			utf16Len := len(utf16.Encode([]rune(s)))
			strData.WriteByte(byte(utf16Len))
			strData.WriteByte(byte(len(s)))
			strData.WriteString(s)
			strData.WriteByte(0)
		} else {
			units := utf16.Encode([]rune(s))
			_ = binary.Write(&strData, binary.LittleEndian, uint16(len(units)))
			for _, u := range units {
				_ = binary.Write(&strData, binary.LittleEndian, u)
			}
			_ = binary.Write(&strData, binary.LittleEndian, uint16(0))
		}
	}
	for strData.Len()%4 != 0 {
		strData.WriteByte(0)
	}

	var spChunk bytes.Buffer
	spHeaderSize := uint16(28)
	stringsStart := uint32(spHeaderSize) + uint32(len(stringsList)*4)
	spSize := stringsStart + uint32(strData.Len())
	var spFlags uint32
	if useUTF8 {
		spFlags = stringPoolFlagUTF8
	}
	_ = binary.Write(&spChunk, binary.LittleEndian, resStringPoolType)
	_ = binary.Write(&spChunk, binary.LittleEndian, spHeaderSize)
	_ = binary.Write(&spChunk, binary.LittleEndian, spSize)
	_ = binary.Write(&spChunk, binary.LittleEndian, uint32(len(stringsList)))
	_ = binary.Write(&spChunk, binary.LittleEndian, uint32(0)) // styleCount
	_ = binary.Write(&spChunk, binary.LittleEndian, spFlags)
	_ = binary.Write(&spChunk, binary.LittleEndian, stringsStart)
	_ = binary.Write(&spChunk, binary.LittleEndian, uint32(0)) // stylesStart
	for _, off := range offsets {
		_ = binary.Write(&spChunk, binary.LittleEndian, off)
	}
	spChunk.Write(strData.Bytes())

	// Resource map chunk (indices 0..2)
	var resMapChunk bytes.Buffer
	resIDs := []uint32{0, androidAttrVersionCode, androidAttrVersionName}
	rmSize := uint32(8 + len(resIDs)*4)
	_ = binary.Write(&resMapChunk, binary.LittleEndian, resXMLResourceMapType)
	_ = binary.Write(&resMapChunk, binary.LittleEndian, uint16(8))
	_ = binary.Write(&resMapChunk, binary.LittleEndian, rmSize)
	for _, id := range resIDs {
		_ = binary.Write(&resMapChunk, binary.LittleEndian, id)
	}

	// Start element <manifest package=... android:versionCode=... android:versionName=...>
	var elemChunk bytes.Buffer
	elemHeaderSize := uint16(16)
	attrCount := uint16(3)
	elemSize := uint32(elemHeaderSize) + 20 + uint32(attrCount)*20
	_ = binary.Write(&elemChunk, binary.LittleEndian, resXMLStartElementType)
	_ = binary.Write(&elemChunk, binary.LittleEndian, elemHeaderSize)
	_ = binary.Write(&elemChunk, binary.LittleEndian, elemSize)
	_ = binary.Write(&elemChunk, binary.LittleEndian, uint32(1))          // lineNumber
	_ = binary.Write(&elemChunk, binary.LittleEndian, uint32(0xffffffff)) // comment
	_ = binary.Write(&elemChunk, binary.LittleEndian, uint32(0xffffffff)) // ns
	_ = binary.Write(&elemChunk, binary.LittleEndian, uint32(4))          // name = "manifest"
	_ = binary.Write(&elemChunk, binary.LittleEndian, uint16(20))         // attrStart
	_ = binary.Write(&elemChunk, binary.LittleEndian, uint16(20))         // attrSize
	_ = binary.Write(&elemChunk, binary.LittleEndian, attrCount)
	_ = binary.Write(&elemChunk, binary.LittleEndian, uint16(0)) // idIndex
	_ = binary.Write(&elemChunk, binary.LittleEndian, uint16(0)) // classIndex
	_ = binary.Write(&elemChunk, binary.LittleEndian, uint16(0)) // styleIndex

	writeAttr := func(ns, name, rawVal uint32, dataType uint8, data uint32) {
		_ = binary.Write(&elemChunk, binary.LittleEndian, ns)
		_ = binary.Write(&elemChunk, binary.LittleEndian, name)
		_ = binary.Write(&elemChunk, binary.LittleEndian, rawVal)
		_ = binary.Write(&elemChunk, binary.LittleEndian, uint16(8)) // typedValue size
		_ = binary.Write(&elemChunk, binary.LittleEndian, uint8(0))  // res0
		_ = binary.Write(&elemChunk, binary.LittleEndian, dataType)
		_ = binary.Write(&elemChunk, binary.LittleEndian, data)
	}
	writeAttr(0xffffffff, 3, 5, attrTypeString, 5)
	writeAttr(0, 1, 0xffffffff, attrTypeIntDec, versionCode)
	writeAttr(0, 2, 6, attrTypeString, 6)

	var root bytes.Buffer
	totalSize := uint32(8 + spChunk.Len() + resMapChunk.Len() + elemChunk.Len())
	_ = binary.Write(&root, binary.LittleEndian, resXMLType)
	_ = binary.Write(&root, binary.LittleEndian, uint16(8))
	_ = binary.Write(&root, binary.LittleEndian, totalSize)
	root.Write(spChunk.Bytes())
	root.Write(resMapChunk.Bytes())
	root.Write(elemChunk.Bytes())
	return root.Bytes()
}

func buildTestApkBytes(t *testing.T, pkg, versionName string, versionCode uint32, useUTF8 bool) []byte {
	t.Helper()
	var buf bytes.Buffer
	zw := zip.NewWriter(&buf)
	f, err := zw.Create("AndroidManifest.xml")
	if err != nil {
		t.Fatalf("create manifest entry failed: %v", err)
	}
	if _, err = f.Write(buildSyntheticAXML(pkg, versionName, versionCode, useUTF8)); err != nil {
		t.Fatalf("write manifest entry failed: %v", err)
	}
	if err = zw.Close(); err != nil {
		t.Fatalf("close zip failed: %v", err)
	}
	return buf.Bytes()
}

func TestSaveUploadedApkAndInspect(t *testing.T) {
	dir := t.TempDir()
	payload := buildTestApkBytes(t, code.DefaultAndroidPackageName, "2.0.4", 204, true)
	sum := sha256.Sum256(payload)
	expectedHash := hex.EncodeToString(sum[:])

	info, err := SaveUploadedApk(dir, bytes.NewReader(payload), "wms_v2.0.4.apk", 1024*1024)
	if err != nil {
		t.Fatalf("SaveUploadedApk failed: %v", err)
	}
	if info.FileSize != int64(len(payload)) || info.Sha256 != expectedHash {
		t.Fatalf("unexpected upload metadata: %+v", info)
	}
	if info.ParsedPackageName != code.DefaultAndroidPackageName || info.ParsedVersionName != "2.0.4" || info.ParsedVersionCode != 204 {
		t.Fatalf("unexpected parsed apk metadata: %+v", info)
	}

	size, digest, err := InspectApkFile(dir, info.FileName)
	if err != nil {
		t.Fatalf("InspectApkFile failed: %v", err)
	}
	if size != info.FileSize || digest != expectedHash {
		t.Fatalf("inspect mismatch: size=%d digest=%s", size, digest)
	}

	// VerifyAndroidApkOnDisk succeeds on matching metadata and blocks version mismatch
	if _, err = VerifyAndroidApkOnDisk(dir, info.FileName, code.DefaultAndroidPackageName, 204, "2.0.4"); err != nil {
		t.Fatalf("VerifyAndroidApkOnDisk expected success, got %v", err)
	}
	if _, err = VerifyAndroidApkOnDisk(dir, info.FileName, code.DefaultAndroidPackageName, 205, "2.0.5"); err == nil {
		t.Fatal("expected VerifyAndroidApkOnDisk to reject mismatched versionCode")
	}
	if _, err = VerifyAndroidApkOnDisk(dir, info.FileName, code.DefaultAndroidPackageName, 204, "2.0.9"); err == nil {
		t.Fatal("expected VerifyAndroidApkOnDisk to reject mismatched versionName")
	}

	// Reject APK with wrong package name and ensure no leftover file
	wrongPkg := buildTestApkBytes(t, "com.other.unrelated", "2.0.4", 204, false)
	if _, err = SaveUploadedApk(dir, bytes.NewReader(wrongPkg), "wrong-pkg.apk", 1024*1024); err == nil {
		t.Fatal("expected wrong android package name to fail")
	}
	// Reject raw ZIP magic without valid APK manifest
	corruptZip := append([]byte{0x50, 0x4B, 0x03, 0x04}, []byte("not-a-real-apk")...)
	if _, err = SaveUploadedApk(dir, bytes.NewReader(corruptZip), "corrupt.apk", 1024*1024); err == nil {
		t.Fatal("expected corrupt apk without AndroidManifest.xml to fail")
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
	payload := buildTestApkBytes(t, code.DefaultAndroidPackageName, "2.0.4", 204, false)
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
	if resp.Data.ParsedPackageName != code.DefaultAndroidPackageName || resp.Data.ParsedVersionName != "2.0.4" || resp.Data.ParsedVersionCode != 204 {
		t.Fatalf("expected parsed apk metadata in upload response, got %+v", resp.Data)
	}
}

func TestParseRealLocalProjectApkIfPresent(t *testing.T) {
	apkPath := filepath.Join("..", "..", "..", "..", "App", "unpackage", "release", "apk", "ShuangxiWMS-Android-2.0.3-build203.apk")
	if _, err := os.Stat(apkPath); err != nil {
		t.Skipf("local built APK not present (%s), skipping real APK smoke parse", apkPath)
	}
	meta, err := ParseAndroidApkMeta(apkPath)
	if err != nil {
		t.Fatalf("ParseAndroidApkMeta failed on real project APK: %v", err)
	}
	if meta.PackageName != code.DefaultAndroidPackageName {
		t.Fatalf("expected package %s, got %s", code.DefaultAndroidPackageName, meta.PackageName)
	}
	if meta.VersionName != "2.0.3" || meta.VersionCode != 203 {
		t.Fatalf("expected 2.0.3 (203), got %s (%d)", meta.VersionName, meta.VersionCode)
	}
}

func TestDownloadCountRulesAndFilenameFormat(t *testing.T) {
	if !shouldCountDownload(http.MethodGet, "", http.StatusOK) {
		t.Fatal("GET 200 without Range should be counted")
	}
	if shouldCountDownload(http.MethodHead, "", http.StatusOK) {
		t.Fatal("HEAD 200 must not be counted")
	}
	if shouldCountDownload(http.MethodGet, "", http.StatusNotModified) {
		t.Fatal("GET 304 must not be counted")
	}
	if !shouldCountDownload(http.MethodGet, "bytes=0-65535", http.StatusPartialContent) {
		t.Fatal("GET 206 initial range bytes=0-... should be counted")
	}
	if shouldCountDownload(http.MethodGet, "bytes=65536-131071", http.StatusPartialContent) {
		t.Fatal("GET 206 continuation range must not be double-counted")
	}

	item := ToAppVersionItem(model.AppVersion{
		Id:            primitive.NewObjectID(),
		Platform:      code.AppPlatformAndroid,
		VersionName:   "2.0.4",
		VersionCode:   204,
		FileName:      "apk_1_abcdef123456.apk",
		DownloadCount: 42,
		Status:        code.AppVersionStatusPublished,
	}, "https://wmsx.api.goexc.cn:1443")
	if item.DownloadCount != 42 {
		t.Fatalf("expected DownloadCount=42, got %d", item.DownloadCount)
	}
	if got := FormatDownloadFileName("2.0.4", 204); got != "ShuangxiWMS-Android-v2.0.4-204.apk" {
		t.Fatalf("unexpected android download filename: %s", got)
	}
	if got := FormatDownloadFileNameForPlatform(code.AppPlatformWindows, "1.8.0", 10800, "win_1_abc.exe"); got != "ShuangxiWMS-Windows-v1.8.0-10800.exe" {
		t.Fatalf("unexpected windows download filename: %s", got)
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

func TestParseAndroidApkMetaRejectsDuplicateManifestAndStringPoolBomb(t *testing.T) {
	// 1. Duplicate AndroidManifest.xml entries must be rejected
	var dupBuf bytes.Buffer
	zw := zip.NewWriter(&dupBuf)
	for i := 0; i < 2; i++ {
		w, err := zw.Create("AndroidManifest.xml")
		if err != nil {
			t.Fatalf("create zip entry: %v", err)
		}
		_, _ = w.Write([]byte("dummy"))
	}
	if err := zw.Close(); err != nil {
		t.Fatalf("close zip: %v", err)
	}
	dupPath := filepath.Join(t.TempDir(), "dup.apk")
	if err := os.WriteFile(dupPath, dupBuf.Bytes(), 0o644); err != nil {
		t.Fatalf("write dup apk: %v", err)
	}
	if _, err := ParseAndroidApkMeta(dupPath); err == nil {
		t.Fatal("expected duplicate AndroidManifest.xml to be rejected")
	}

	// 2. Oversized stringCount (> maxAXMLStringCount) must be rejected without OOM
	hugeCount := maxAXMLStringCount + 10
	headerSize := 28
	offsetsSize := hugeCount * 4
	chunkSize := headerSize + offsetsSize + 8
	chunk := make([]byte, chunkSize)
	binary.LittleEndian.PutUint16(chunk[0:2], resStringPoolType)
	binary.LittleEndian.PutUint16(chunk[2:4], uint16(headerSize))
	binary.LittleEndian.PutUint32(chunk[4:8], uint32(chunkSize))
	binary.LittleEndian.PutUint32(chunk[8:12], uint32(hugeCount))
	binary.LittleEndian.PutUint32(chunk[20:24], uint32(headerSize+offsetsSize))
	if _, err := parseAXMLStringPool(chunk, headerSize); err == nil {
		t.Fatal("expected string pool exceeding maxAXMLStringCount to be rejected")
	}

	// 3. Repeated offset reuse decodes the unique string once and stays bounded
	reuseCount := 5000
	utf8Str := bytes.Repeat([]byte("A"), 2000)
	var strData bytes.Buffer
	// UTF-16 length (2 bytes high-bit encoded for 2000 = 0x07D0 -> 0x87 0xD0)
	strData.WriteByte(0x80 | byte(len(utf8Str)>>8))
	strData.WriteByte(byte(len(utf8Str) & 0xff))
	// UTF-8 byte length (2 bytes)
	strData.WriteByte(0x80 | byte(len(utf8Str)>>8))
	strData.WriteByte(byte(len(utf8Str) & 0xff))
	strData.Write(utf8Str)
	strData.WriteByte(0)

	reuseOffsetsSize := reuseCount * 4
	reuseChunk := make([]byte, headerSize+reuseOffsetsSize+strData.Len())
	binary.LittleEndian.PutUint16(reuseChunk[0:2], resStringPoolType)
	binary.LittleEndian.PutUint16(reuseChunk[2:4], uint16(headerSize))
	binary.LittleEndian.PutUint32(reuseChunk[4:8], uint32(len(reuseChunk)))
	binary.LittleEndian.PutUint32(reuseChunk[8:12], uint32(reuseCount))
	binary.LittleEndian.PutUint32(reuseChunk[16:20], stringPoolFlagUTF8)
	binary.LittleEndian.PutUint32(reuseChunk[20:24], uint32(headerSize+reuseOffsetsSize))
	copy(reuseChunk[headerSize+reuseOffsetsSize:], strData.Bytes())

	pool, err := parseAXMLStringPool(reuseChunk, headerSize)
	if err != nil {
		t.Fatalf("expected cached repeated offsets to succeed cleanly, got: %v", err)
	}
	if len(pool) != reuseCount || len(pool[0]) != len(utf8Str) || pool[reuseCount-1] != pool[0] {
		t.Fatalf("unexpected cached pool result: len=%d", len(pool))
	}
}
