package app_version

import (
	"api/internal/svc"
	"api/model"
	"api/pkg/code"
	"bytes"
	"context"
	"crypto/rand"
	"crypto/sha256"
	"encoding/hex"
	"errors"
	"fmt"
	"io"
	"net/http"
	"os"
	"path/filepath"
	"regexp"
	"strings"
	"sync"
	"time"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
)

const (
	defaultMaxUploadMB     int64 = 150
	defaultKeepLatestFiles int   = 3
	orphanGracePeriod            = 2 * time.Hour
	tempUploadPrefix             = ".uploading_"
)

var (
	apkMagicHeader  = []byte{0x50, 0x4B, 0x03, 0x04} // ZIP / APK local file header
	exeMagicHeader  = []byte{0x4D, 0x5A}             // Windows PE/MZ executable
	msiMagicHeader  = []byte{0xD0, 0xCF, 0x11, 0xE0} // Windows OLE2/MSI compound file
	fileNamePattern = regexp.MustCompile(`^[a-zA-Z0-9._-]+\.(apk|exe|msi|zip)$`)
	apkPruneMu      sync.Mutex
)

type UploadedApkInfo struct {
	FileName          string
	OriginalFileName  string
	FileSize          int64
	Sha256            string
	ParsedPackageName string
	ParsedVersionName string
	ParsedVersionCode int64
}

func ExpectedAndroidPackageName(svcCtx *svc.ServiceContext) string {
	if svcCtx != nil {
		if pkg := strings.TrimSpace(svcCtx.Config.AppRelease.AndroidPackageName); pkg != "" {
			return pkg
		}
	}
	return code.DefaultAndroidPackageName
}

func MaxUploadBytes(svcCtx *svc.ServiceContext) int64 {
	mb := svcCtx.Config.AppRelease.MaxUploadMB
	if mb <= 0 {
		mb = defaultMaxUploadMB
	}
	return mb << 20
}

func KeepLatestFiles(svcCtx *svc.ServiceContext) int {
	keep := svcCtx.Config.AppRelease.KeepLatestFiles
	if keep <= 0 {
		keep = defaultKeepLatestFiles
	}
	return keep
}

func ReleaseDir(svcCtx *svc.ServiceContext) (string, error) {
	dir := strings.TrimSpace(svcCtx.Config.AppRelease.Dir)
	if dir == "" {
		return "", errors.New("未配置移动端安装包存储目录（AppRelease.Dir）")
	}
	absDir, err := filepath.Abs(dir)
	if err != nil {
		return "", fmt.Errorf("安装包存储目录无效: %w", err)
	}
	if err = os.MkdirAll(absDir, 0o755); err != nil {
		return "", fmt.Errorf("无法创建安装包存储目录: %w", err)
	}
	return absDir, nil
}

func ValidateFileName(fileName string) bool {
	trimmed := strings.TrimSpace(fileName)
	if trimmed == "" || trimmed != fileName || strings.Contains(trimmed, "..") || strings.ContainsAny(trimmed, `/\`) {
		return false
	}
	return fileNamePattern.MatchString(trimmed)
}

func ValidateFileNameForPlatform(platform, fileName string) bool {
	if !ValidateFileName(fileName) {
		return false
	}
	ext := strings.ToLower(filepath.Ext(fileName))
	switch strings.ToLower(strings.TrimSpace(platform)) {
	case code.AppPlatformWindows:
		return ext == ".exe" || ext == ".msi" || ext == ".zip"
	default:
		return ext == ".apk"
	}
}

func expectedMagicForExt(ext string) ([]byte, string, error) {
	switch strings.ToLower(ext) {
	case ".apk":
		return apkMagicHeader, "文件内容不是有效的 APK 安装包", nil
	case ".zip":
		return apkMagicHeader, "文件内容不是有效的 ZIP 压缩包", nil
	case ".exe":
		return exeMagicHeader, "文件内容不是有效的 Windows 可执行安装包（.exe）", nil
	case ".msi":
		return msiMagicHeader, "文件内容不是有效的 Windows 安装包（.msi）", nil
	default:
		return nil, "", errors.New("不支持的安装包文件格式")
	}
}

func ResolveApkPath(dir, fileName string) (string, error) {
	if !ValidateFileName(fileName) {
		return "", errors.New("安装包文件名格式不合法")
	}
	absDir, err := filepath.Abs(dir)
	if err != nil {
		return "", err
	}
	target := filepath.Join(absDir, fileName)
	rel, err := filepath.Rel(absDir, target)
	if err != nil || rel == "." || strings.HasPrefix(rel, "..") || strings.ContainsAny(rel, `/\`) {
		return "", errors.New("安装包路径不合法")
	}
	return target, nil
}

func FileExistsOnDisk(dir, fileName string) bool {
	p, err := ResolveApkPath(dir, fileName)
	if err != nil {
		return false
	}
	info, err := os.Stat(p)
	return err == nil && !info.IsDir() && info.Size() > 0
}

func SaveUploadedApk(dir string, src io.Reader, originalName string, maxBytes int64) (*UploadedApkInfo, error) {
	return SaveUploadedPackageWithExpectedPkg(dir, src, originalName, code.AppPlatformAndroid, code.DefaultAndroidPackageName, maxBytes)
}

func SaveUploadedPackage(dir string, src io.Reader, originalName string, platform string, maxBytes int64) (*UploadedApkInfo, error) {
	return SaveUploadedPackageWithExpectedPkg(dir, src, originalName, platform, code.DefaultAndroidPackageName, maxBytes)
}

func SaveUploadedPackageWithExpectedPkg(dir string, src io.Reader, originalName string, platform string, expectedAndroidPkg string, maxBytes int64) (*UploadedApkInfo, error) {
	if maxBytes <= 0 {
		maxBytes = defaultMaxUploadMB << 20
	}
	normalizedPlatform := strings.ToLower(strings.TrimSpace(platform))
	if normalizedPlatform == "" {
		normalizedPlatform = code.AppPlatformAndroid
	}
	if !code.IsValidAppPlatform(normalizedPlatform) {
		return nil, errors.New("仅支持 Android / Windows 平台安装包上传")
	}

	cleanOriginal := filepath.Base(strings.ReplaceAll(strings.TrimSpace(originalName), "\\", "/"))
	ext := strings.ToLower(filepath.Ext(cleanOriginal))
	if normalizedPlatform == code.AppPlatformAndroid {
		if ext != ".apk" {
			return nil, errors.New("仅支持上传 .apk 格式的 Android 安装包")
		}
	} else {
		if ext != ".exe" && ext != ".msi" && ext != ".zip" {
			return nil, errors.New("仅支持上传 .exe、.msi 或 .zip 格式的 Windows 安装包")
		}
	}

	magic, magicErrMsg, err := expectedMagicForExt(ext)
	if err != nil {
		return nil, err
	}

	absDir, err := filepath.Abs(dir)
	if err != nil {
		return nil, fmt.Errorf("安装包目录无效: %w", err)
	}
	if err = os.MkdirAll(absDir, 0o755); err != nil {
		return nil, fmt.Errorf("无法创建安装包目录: %w", err)
	}

	// Read leading magic bytes before writing disk
	header := make([]byte, len(magic))
	n, err := io.ReadFull(src, header)
	if err != nil || n < len(magic) || !bytes.Equal(header, magic) {
		return nil, errors.New(magicErrMsg)
	}

	var randBuf [8]byte
	if _, err = rand.Read(randBuf[:]); err != nil {
		return nil, fmt.Errorf("生成临时文件名失败: %w", err)
	}
	tmpPath := filepath.Join(absDir, fmt.Sprintf("%s%d_%s.tmp", tempUploadPrefix, time.Now().UnixNano(), hex.EncodeToString(randBuf[:])))
	tmpFile, err := os.OpenFile(tmpPath, os.O_CREATE|os.O_EXCL|os.O_WRONLY, 0o644)
	if err != nil {
		return nil, fmt.Errorf("创建临时文件失败: %w", err)
	}
	cleanupTmp := true
	defer func() {
		if cleanupTmp {
			_ = os.Remove(tmpPath)
		}
	}()

	hasher := sha256.New()
	mw := io.MultiWriter(tmpFile, hasher)

	if _, err = mw.Write(header); err != nil {
		_ = tmpFile.Close()
		return nil, fmt.Errorf("写入安装包失败: %w", err)
	}

	remainingLimit := maxBytes - int64(len(header)) + 1
	written, copyErr := io.Copy(mw, io.LimitReader(src, remainingLimit))
	if copyErr != nil {
		_ = tmpFile.Close()
		var maxBytesErr *http.MaxBytesError
		if errors.As(copyErr, &maxBytesErr) {
			return nil, fmt.Errorf("安装包大小超过上限（%dMB）", maxBytes>>20)
		}
		return nil, fmt.Errorf("读取上传文件失败: %w", copyErr)
	}

	totalSize := int64(len(header)) + written
	if totalSize > maxBytes {
		_ = tmpFile.Close()
		return nil, fmt.Errorf("安装包大小超过上限（%dMB）", maxBytes>>20)
	}
	if err = tmpFile.Sync(); err != nil {
		_ = tmpFile.Close()
		return nil, fmt.Errorf("持久化安装包失败: %w", err)
	}
	if err = tmpFile.Close(); err != nil {
		return nil, fmt.Errorf("关闭临时文件失败: %w", err)
	}

	var parsedMeta *AndroidApkMeta
	if normalizedPlatform == code.AppPlatformAndroid {
		meta, parseErr := ParseAndroidApkMeta(tmpPath)
		if parseErr != nil {
			return nil, parseErr
		}
		if err = ValidateAndroidApkConsistency(meta, expectedAndroidPkg, 0, ""); err != nil {
			return nil, err
		}
		parsedMeta = meta
	}

	digest := hex.EncodeToString(hasher.Sum(nil))
	prefix := "apk"
	if normalizedPlatform == code.AppPlatformWindows {
		prefix = "win"
	}
	finalName := fmt.Sprintf("%s_%d_%s%s", prefix, time.Now().Unix(), digest[:12], ext)
	finalPath, err := ResolveApkPath(absDir, finalName)
	if err != nil {
		return nil, err
	}
	if err = os.Rename(tmpPath, finalPath); err != nil {
		return nil, fmt.Errorf("保存安装包失败: %w", err)
	}
	cleanupTmp = false

	result := &UploadedApkInfo{
		FileName:         finalName,
		OriginalFileName: cleanOriginal,
		FileSize:         totalSize,
		Sha256:           digest,
	}
	if parsedMeta != nil {
		result.ParsedPackageName = parsedMeta.PackageName
		result.ParsedVersionName = parsedMeta.VersionName
		result.ParsedVersionCode = parsedMeta.VersionCode
	}
	return result, nil
}

func VerifyAndroidApkOnDisk(dir, fileName, expectedPackage string, expectedVersionCode int64, expectedVersionName string) (*AndroidApkMeta, error) {
	target, err := ResolveApkPath(dir, fileName)
	if err != nil {
		return nil, err
	}
	meta, err := ParseAndroidApkMeta(target)
	if err != nil {
		return nil, err
	}
	if err = ValidateAndroidApkConsistency(meta, expectedPackage, expectedVersionCode, expectedVersionName); err != nil {
		return nil, err
	}
	return meta, nil
}

func InspectApkFile(dir, fileName string) (size int64, digest string, err error) {
	return InspectPackageFile(dir, code.AppPlatformAndroid, fileName)
}

func InspectPackageFile(dir, platform, fileName string) (size int64, digest string, err error) {
	if !ValidateFileNameForPlatform(platform, fileName) {
		return 0, "", errors.New("安装包文件名格式与目标平台不匹配")
	}
	target, err := ResolveApkPath(dir, fileName)
	if err != nil {
		return 0, "", err
	}
	ext := strings.ToLower(filepath.Ext(fileName))
	magic, _, err := expectedMagicForExt(ext)
	if err != nil {
		return 0, "", err
	}
	f, err := os.Open(target)
	if err != nil {
		if os.IsNotExist(err) {
			return 0, "", errors.New("安装包文件不存在，请重新上传")
		}
		return 0, "", fmt.Errorf("读取安装包文件失败: %w", err)
	}
	defer f.Close()

	info, err := f.Stat()
	if err != nil || info.IsDir() || info.Size() < int64(len(magic)) {
		return 0, "", errors.New("安装包文件无效或为空，请重新上传")
	}

	header := make([]byte, len(magic))
	if _, err = io.ReadFull(f, header); err != nil || !bytes.Equal(header, magic) {
		return 0, "", errors.New("安装包文件格式损坏，请重新上传")
	}

	hasher := sha256.New()
	_, _ = hasher.Write(header)
	n, err := io.Copy(hasher, f)
	if err != nil {
		return 0, "", fmt.Errorf("计算安装包摘要失败: %w", err)
	}
	return int64(len(header)) + n, hex.EncodeToString(hasher.Sum(nil)), nil
}

// PruneApkFiles enforces keeping at most KeepLatestFiles APK versions on disk.
// Unreferenced older files are removed and their DB rows are marked file_pruned=true.
// Explicitly released files (from replacement/delete) are removed immediately if unreferenced;
// other unreferenced orphan files are cleaned after orphanGracePeriod.
func PruneApkFiles(ctx context.Context, svcCtx *svc.ServiceContext, releaseFiles ...string) {
	apkPruneMu.Lock()
	defer apkPruneMu.Unlock()

	logger := logx.WithContext(ctx)
	dir, err := ReleaseDir(svcCtx)
	if err != nil {
		logger.Errorf("skip apk prune: %v", err)
		return
	}

	cursor, err := svcCtx.AppVersionModel.Find(ctx, bson.M{
		"deleted_at":  0,
		"file_name":   bson.M{"$ne": ""},
		"file_pruned": bson.M{"$ne": true},
	})
	if err != nil {
		logger.Errorf("query app versions for prune: %v", err)
		return
	}
	defer cursor.Close(ctx)
	var activeRecords []model.AppVersion
	if err = cursor.All(ctx, &activeRecords); err != nil {
		logger.Errorf("decode app versions for prune: %v", err)
		return
	}

	keep := KeepLatestFiles(svcCtx)
	protected := SelectProtectedVersionIDs(activeRecords, keep)

	referencedFiles := make(map[string]bool, len(protected))
	toPrune := make([]model.AppVersion, 0)
	for _, rec := range activeRecords {
		if protected[rec.Id] {
			referencedFiles[rec.FileName] = true
		} else {
			toPrune = append(toPrune, rec)
		}
	}

	now := time.Now().Unix()
	for _, rec := range toPrune {
		if !referencedFiles[rec.FileName] {
			if p, pErr := ResolveApkPath(dir, rec.FileName); pErr == nil {
				if rmErr := os.Remove(p); rmErr != nil && !os.IsNotExist(rmErr) {
					logger.Errorf("remove pruned apk %s failed: %v", rec.FileName, rmErr)
					continue
				}
			}
		}
		_, updErr := svcCtx.AppVersionModel.UpdateOne(ctx,
			bson.M{"_id": rec.Id, "deleted_at": 0},
			bson.M{"$set": bson.M{
				"file_pruned":    true,
				"file_pruned_at": now,
				"updated_at":     now,
			}},
		)
		if updErr != nil {
			logger.Errorf("mark app version %s pruned failed: %v", rec.Id.Hex(), updErr)
		}
	}

	for _, fileName := range releaseFiles {
		trimmed := strings.TrimSpace(fileName)
		if trimmed == "" || referencedFiles[trimmed] {
			continue
		}
		if p, pErr := ResolveApkPath(dir, trimmed); pErr == nil {
			if rmErr := os.Remove(p); rmErr != nil && !os.IsNotExist(rmErr) {
				logger.Errorf("remove released apk %s failed: %v", trimmed, rmErr)
			}
		}
	}

	pruneOrphanFiles(dir, referencedFiles, time.Now(), orphanGracePeriod, logger)
}

func pruneOrphanFiles(dir string, referencedFiles map[string]bool, now time.Time, grace time.Duration, logger logx.Logger) {
	entries, err := os.ReadDir(dir)
	if err != nil {
		logger.Errorf("read release dir for orphan cleanup: %v", err)
		return
	}
	for _, entry := range entries {
		if entry.IsDir() {
			continue
		}
		name := entry.Name()
		isApk := ValidateFileName(name)
		isTemp := strings.HasPrefix(name, tempUploadPrefix) && strings.HasSuffix(name, ".tmp")
		if !isApk && !isTemp {
			continue
		}
		if isApk && referencedFiles[name] {
			continue
		}
		info, infoErr := entry.Info()
		if infoErr != nil {
			continue
		}
		if now.Sub(info.ModTime()) < grace {
			continue
		}
		if rmErr := os.Remove(filepath.Join(dir, name)); rmErr != nil && !os.IsNotExist(rmErr) {
			logger.Errorf("remove orphan file %s failed: %v", name, rmErr)
		}
	}
}

func isDuplicateKeyErr(err error) bool {
	if err == nil {
		return false
	}
	msg := err.Error()
	return strings.Contains(msg, "E11000") || strings.Contains(strings.ToLower(msg), "duplicate key")
}

func parseObjectID(raw string) (primitive.ObjectID, error) {
	return primitive.ObjectIDFromHex(strings.TrimSpace(raw))
}
