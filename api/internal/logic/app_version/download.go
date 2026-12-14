package app_version

import (
	"api/internal/svc"
	"api/model"
	"api/pkg/code"
	"context"
	"errors"
	"fmt"
	"net"
	"net/http"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"time"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
)

const (
	DownloadRoutePath           = "/app/version/download"
	maxConcurrentDownloads      = 16
	maxConcurrentDownloadsPerIP = 3
	maxDownloadsPerIPPerMinute  = 20
	downloadRateWindow          = time.Minute
	maxTrackedDownloadIPs       = 4096
)

type ipDownloadBucket struct {
	active    int
	windowAt  time.Time
	windowHit int
	lastSeen  time.Time
}

type ipDownloadLimiter struct {
	mu           sync.Mutex
	maxActive    int
	maxPerWindow int
	window       time.Duration
	nowFunc      func() time.Time
	buckets      map[string]*ipDownloadBucket
}

func newIPDownloadLimiter(maxActive, maxPerWindow int, window time.Duration) *ipDownloadLimiter {
	return &ipDownloadLimiter{
		maxActive:    maxActive,
		maxPerWindow: maxPerWindow,
		window:       window,
		nowFunc:      time.Now,
		buckets:      make(map[string]*ipDownloadBucket),
	}
}

func (l *ipDownloadLimiter) acquire(ip string) (func(), bool) {
	if l == nil {
		return func() {}, true
	}
	key := strings.TrimSpace(ip)
	if key == "" {
		key = "unknown"
	}
	now := l.nowFunc()
	l.mu.Lock()
	defer l.mu.Unlock()

	// 定时清理长时间不活跃的 IP 桶，保证内存上界可控
	if len(l.buckets) >= maxTrackedDownloadIPs {
		for k, b := range l.buckets {
			if b.active <= 0 && now.Sub(b.lastSeen) > l.window*2 {
				delete(l.buckets, k)
			}
		}
	}

	b, ok := l.buckets[key]
	if !ok {
		b = &ipDownloadBucket{windowAt: now}
		l.buckets[key] = b
	}
	b.lastSeen = now
	if now.Sub(b.windowAt) >= l.window {
		b.windowAt = now
		b.windowHit = 0
	}
	if b.active >= l.maxActive || b.windowHit >= l.maxPerWindow {
		return nil, false
	}
	b.active++
	b.windowHit++
	released := false
	return func() {
		l.mu.Lock()
		defer l.mu.Unlock()
		if released {
			return
		}
		released = true
		if cur, exists := l.buckets[key]; exists {
			cur.active--
			if cur.active < 0 {
				cur.active = 0
			}
		}
	}, true
}

func extractClientIP(r *http.Request) string {
	if r == nil {
		return "unknown"
	}
	if xri := strings.TrimSpace(r.Header.Get("X-Real-IP")); xri != "" {
		return xri
	}
	if xff := strings.TrimSpace(r.Header.Get("X-Forwarded-For")); xff != "" {
		if idx := strings.Index(xff, ","); idx >= 0 {
			xff = xff[:idx]
		}
		if ip := strings.TrimSpace(xff); ip != "" {
			return ip
		}
	}
	host, _, err := net.SplitHostPort(strings.TrimSpace(r.RemoteAddr))
	if err == nil && host != "" {
		return host
	}
	return strings.TrimSpace(r.RemoteAddr)
}

var (
	downloadSemaphore = make(chan struct{}, maxConcurrentDownloads)
	downloadIPLimiter = newIPDownloadLimiter(maxConcurrentDownloadsPerIP, maxDownloadsPerIPPerMinute, downloadRateWindow)
	onDownloadCounted = defaultIncrementDownloadCount
)

type downloadStatusRecorder struct {
	http.ResponseWriter
	status      int
	wroteHeader bool
}

func (r *downloadStatusRecorder) WriteHeader(code int) {
	if !r.wroteHeader {
		r.status = code
		r.wroteHeader = true
	}
	r.ResponseWriter.WriteHeader(code)
}

func (r *downloadStatusRecorder) Write(p []byte) (int, error) {
	if !r.wroteHeader {
		r.status = http.StatusOK
		r.wroteHeader = true
	}
	return r.ResponseWriter.Write(p)
}

func (r *downloadStatusRecorder) Unwrap() http.ResponseWriter {
	return r.ResponseWriter
}

func isInitialRangeRequest(rangeHeader string) bool {
	trimmed := strings.ToLower(strings.TrimSpace(rangeHeader))
	return strings.HasPrefix(trimmed, "bytes=0-")
}

func shouldCountDownload(method, rangeHeader string, statusCode int) bool {
	if method != http.MethodGet {
		return false
	}
	if statusCode == http.StatusOK {
		return true
	}
	if statusCode == http.StatusPartialContent && isInitialRangeRequest(rangeHeader) {
		return true
	}
	return false
}

func defaultIncrementDownloadCount(svcCtx *svc.ServiceContext, id primitive.ObjectID) {
	if svcCtx == nil || svcCtx.AppVersionModel == nil || id.IsZero() {
		return
	}
	incCtx, cancel := context.WithTimeout(context.Background(), 3*time.Second)
	defer cancel()
	if _, err := svcCtx.AppVersionModel.UpdateOne(
		incCtx,
		bson.M{"_id": id, "deleted_at": 0},
		bson.M{"$inc": bson.M{"download_count": 1}},
	); err != nil {
		logx.Errorf("increment app version download_count (%s) failed: %v", id.Hex(), err)
	}
}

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

		releaseIP, allowed := downloadIPLimiter.acquire(extractClientIP(r))
		if !allowed {
			w.Header().Set("Retry-After", "10")
			http.Error(w, "download rate limit exceeded", http.StatusTooManyRequests)
			return
		}
		defer releaseIP()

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

		rec := &downloadStatusRecorder{ResponseWriter: w, status: http.StatusOK}
		http.ServeContent(rec, r, downloadName, stat.ModTime(), file)
		if shouldCountDownload(r.Method, r.Header.Get("Range"), rec.status) && onDownloadCounted != nil {
			onDownloadCounted(svcCtx, doc.Id)
		}
	}
}
