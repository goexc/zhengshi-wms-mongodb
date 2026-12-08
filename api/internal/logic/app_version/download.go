package app_version

import (
	"api/internal/svc"
	"api/model"
	"api/pkg/code"
	"context"
	"errors"
	"fmt"
	"net/http"
	"os"
	"path/filepath"
	"strings"
	"time"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/mongo"
)

const (
	DownloadRoutePath      = "/app/version/download"
	maxConcurrentDownloads = 16
)

var downloadSemaphore = make(chan struct{}, maxConcurrentDownloads)

func downloadContentType(fileName string) string {
	switch strings.ToLower(filepath.Ext(fileName)) {
	case ".apk":
		return "application/vnd.android.package-archive"
	case ".zip":
		return "application/zip"
	default:
		return "application/octet-stream"
	}
}

// DownloadHandler streams a published Android/Windows package directly from local storage using http.ServeContent.
// It supports HTTP Range requests, exact Content-Length, and bounded download concurrency.
func DownloadHandler(svcCtx *svc.ServiceContext) http.HandlerFunc {
	return func(w http.ResponseWriter, r *http.Request) {
		if r.Method != http.MethodGet && r.Method != http.MethodHead {
			http.Error(w, "Method Not Allowed", http.StatusMethodNotAllowed)
			return
		}

		select {
		case downloadSemaphore <- struct{}{}:
			defer func() { <-downloadSemaphore }()
		default:
			w.Header().Set("Retry-After", "5")
			http.Error(w, "too many concurrent downloads", http.StatusTooManyRequests)
			return
		}

		rawID := strings.TrimSpace(r.URL.Query().Get("id"))
		oid, err := parseObjectID(rawID)
		if err != nil {
			http.Error(w, "invalid version id", http.StatusBadRequest)
			return
		}

		dir, err := ReleaseDir(svcCtx)
		if err != nil {
			logx.WithContext(r.Context()).Errorf("app version download dir error: %v", err)
			http.Error(w, "release storage unavailable", http.StatusServiceUnavailable)
			return
		}

		queryCtx, cancel := context.WithTimeout(r.Context(), 5*time.Second)
		defer cancel()

		var doc model.AppVersion
		err = svcCtx.AppVersionModel.FindOne(queryCtx, bson.M{
			"_id":         oid,
			"deleted_at":  0,
			"platform":    bson.M{"$in": []string{code.AppPlatformAndroid, code.AppPlatformWindows}},
			"status":      code.AppVersionStatusPublished,
			"file_pruned": bson.M{"$ne": true},
		}).Decode(&doc)
		if err != nil {
			if errors.Is(err, mongo.ErrNoDocuments) {
				http.NotFound(w, r)
				return
			}
			logx.WithContext(r.Context()).Errorf("query app version for download (%s): %v", rawID, err)
			http.Error(w, "internal error", http.StatusInternalServerError)
			return
		}

		apkPath, err := ResolveApkPath(dir, doc.FileName)
		if err != nil {
			http.NotFound(w, r)
			return
		}

		file, err := os.Open(apkPath)
		if err != nil {
			if os.IsNotExist(err) {
				http.NotFound(w, r)
				return
			}
			logx.WithContext(r.Context()).Errorf("open apk file %s failed: %v", doc.FileName, err)
			http.Error(w, "failed to read package", http.StatusInternalServerError)
			return
		}
		defer file.Close()

		stat, err := file.Stat()
		if err != nil || stat.IsDir() || stat.Size() <= 0 {
			http.NotFound(w, r)
			return
		}

		downloadName := FormatDownloadFileNameForPlatform(doc.Platform, doc.VersionName, doc.VersionCode, doc.FileName)
		w.Header().Set("Content-Type", downloadContentType(doc.FileName))
		w.Header().Set("Content-Disposition", fmt.Sprintf(`attachment; filename="%s"`, downloadName))
		w.Header().Set("X-Content-Type-Options", "nosniff")
		w.Header().Set("Cache-Control", "public, max-age=300")
		if doc.Sha256 != "" {
			w.Header().Set("ETag", fmt.Sprintf(`"%s"`, doc.Sha256))
		}

		http.ServeContent(w, r, downloadName, stat.ModTime(), file)
	}
}
