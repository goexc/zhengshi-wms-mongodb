package main

import (
	"api/internal/config"
	"api/internal/handler"
	"api/internal/logic/app_version"
	inboundreceipt "api/internal/logic/inbound/receipt"
	materialdelivery "api/internal/logic/material/delivery"
	"api/internal/svc"
	"api/internal/types"
	"api/pkg/jwtx"
	"api/pkg/permissionx"
	"context"
	"crypto/rand"
	"encoding/hex"
	"encoding/json"
	"errors"
	"flag"
	"fmt"
	"net/http"
	"os"
	"path"
	"strings"
	"time"

	"github.com/zeromicro/go-zero/core/conf"
	"github.com/zeromicro/go-zero/core/logx"
	"github.com/zeromicro/go-zero/rest"
	"github.com/zeromicro/go-zero/rest/httpx"
	"github.com/zeromicro/go-zero/rest/router"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
)

const requestIDHeader = "X-Request-Id"

var (
	configFile           = flag.String("f", "etc/main.yaml", "the config file")
	migrateOnly          = flag.Bool("migrate-only", false, "initialize indexes and catalogs then exit")
	skipInitIndexes      = flag.Bool("skip-init-indexes", false, "skip startup index/catalog initialization")
	pruneAutoIn          = flag.Bool("prune-auto-in", false, "audit (dry-run by default) or prune historical AUTO_IN_ inbound receipts then exit")
	pruneAutoInApply     = flag.Bool("prune-auto-in-apply", false, "apply archive + batch transactional delete/rollback (requires -prune-auto-in or -prune-auto-in-rollback)")
	pruneAutoInArchive   = flag.String("prune-auto-in-archive", "", "archive collection name for AUTO_IN_ pruning (default: archive_inbound_receipt_auto_in_YYYYMMDD)")
	pruneAutoInBatchSize = flag.Int("prune-auto-in-batch-size", inboundreceipt.DefaultAutoInPruneBatchSize, "batch size per transaction when pruning/rolling back AUTO_IN_ receipts (1-1000)")
	pruneAutoInRollback  = flag.String("prune-auto-in-rollback", "", "rollback pruned AUTO_IN_ inbound receipts from the specified archive collection then exit (dry-run unless -prune-auto-in-apply is set)")
)

type startupMaintenanceFlags struct {
	MigrateOnly          bool
	PruneAutoIn          bool
	PruneAutoInApply     bool
	PruneAutoInArchive   string
	PruneAutoInBatchSize int
	PruneAutoInRollback  string
}

func validateStartupMaintenanceFlags(f startupMaintenanceFlags) error {
	rollbackCol := strings.TrimSpace(f.PruneAutoInRollback)
	archiveCol := strings.TrimSpace(f.PruneAutoInArchive)
	activeModes := 0
	if f.MigrateOnly {
		activeModes++
	}
	if f.PruneAutoIn {
		activeModes++
	}
	if rollbackCol != "" {
		activeModes++
	}
	if activeModes > 1 {
		return errors.New("-migrate-only、-prune-auto-in 与 -prune-auto-in-rollback 互斥，不能同时指定")
	}
	if f.PruneAutoInApply && !f.PruneAutoIn && rollbackCol == "" {
		return errors.New("-prune-auto-in-apply 必须与 -prune-auto-in 或 -prune-auto-in-rollback 配合使用")
	}
	if archiveCol != "" && !f.PruneAutoIn {
		return errors.New("-prune-auto-in-archive 仅用于 -prune-auto-in 模式；回滚请使用 -prune-auto-in-rollback=<归档集合名>")
	}
	if f.PruneAutoIn || rollbackCol != "" {
		if _, err := inboundreceipt.ValidateAutoInPruneBatchSize(f.PruneAutoInBatchSize); err != nil {
			return err
		}
	}
	if f.PruneAutoIn && archiveCol != "" {
		if err := inboundreceipt.ValidateAutoInArchiveCollectionName(archiveCol); err != nil {
			return err
		}
	}
	if rollbackCol != "" {
		if err := inboundreceipt.ValidateAutoInArchiveCollectionName(rollbackCol); err != nil {
			return err
		}
	}
	return nil
}

func writeMaintenanceJSONReport(report any) error {
	enc := json.NewEncoder(os.Stdout)
	enc.SetEscapeHTML(false)
	enc.SetIndent("", "  ")
	return enc.Encode(report)
}

type statusCaptureWriter struct {
	http.ResponseWriter
	status int
}

func (w *statusCaptureWriter) WriteHeader(code int) {
	if w.status == 0 {
		w.status = code
	}
	w.ResponseWriter.WriteHeader(code)
}

func (w *statusCaptureWriter) Write(p []byte) (int, error) {
	if w.status == 0 {
		w.status = http.StatusOK
	}
	return w.ResponseWriter.Write(p)
}

func (w *statusCaptureWriter) Unwrap() http.ResponseWriter {
	return w.ResponseWriter
}

func sanitizeRequestID(raw string) string {
	trimmed := strings.TrimSpace(raw)
	if trimmed == "" || len(trimmed) > 64 {
		return ""
	}
	for i := 0; i < len(trimmed); i++ {
		c := trimmed[i]
		if !((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_' || c == '.') {
			return ""
		}
	}
	return trimmed
}

func newRequestID() string {
	var b [16]byte
	if _, err := rand.Read(b[:]); err == nil {
		return hex.EncodeToString(b[:])
	}
	return primitive.NewObjectID().Hex()
}

func requestTraceMiddleware(slowThreshold time.Duration) rest.Middleware {
	if slowThreshold <= 0 {
		slowThreshold = 1500 * time.Millisecond
	}
	return func(next http.HandlerFunc) http.HandlerFunc {
		return func(w http.ResponseWriter, r *http.Request) {
			reqID := sanitizeRequestID(r.Header.Get(requestIDHeader))
			if reqID == "" {
				reqID = newRequestID()
			}
			w.Header().Set(requestIDHeader, reqID)
			ctx := logx.ContextWithFields(r.Context(), logx.Field("request_id", reqID))
			r = r.WithContext(ctx)

			start := time.Now()
			rec := &statusCaptureWriter{ResponseWriter: w, status: 0}
			next(rec, r)
			if rec.status == 0 {
				rec.status = http.StatusOK
			}
			elapsed := time.Since(start)
			if elapsed >= slowThreshold {
				logx.WithContext(ctx).Slowf("[SlowHTTP] method=%s path=%s status=%d duration_ms=%d", r.Method, path.Clean(r.URL.Path), rec.status, elapsed.Milliseconds())
			}
		}
	}
}

func healthzHandler() http.HandlerFunc {
	return func(w http.ResponseWriter, r *http.Request) {
		httpx.OkJsonCtx(r.Context(), w, map[string]any{
			"code": http.StatusOK,
			"msg":  "ok",
			"data": map[string]string{"status": "alive"},
		})
	}
}

func readyzHandler(svcCtx *svc.ServiceContext, probe func(context.Context, *svc.ServiceContext) (bool, map[string]string)) http.HandlerFunc {
	if probe == nil {
		probe = svc.CheckReadiness
	}
	return func(w http.ResponseWriter, r *http.Request) {
		ready, checks := probe(r.Context(), svcCtx)
		statusCode := http.StatusOK
		msg := "ready"
		if !ready {
			statusCode = http.StatusServiceUnavailable
			msg = "not ready"
		}
		httpx.WriteJsonCtx(r.Context(), w, statusCode, map[string]any{
			"code": statusCode,
			"msg":  msg,
			"data": map[string]any{
				"ready":  ready,
				"checks": checks,
			},
		})
	}
}

func isPublicAuthWhitelist(method, cleanPath string) bool {
	switch cleanPath {
	case "/auth/login", "/auth/register":
		return true
	case "/healthz", "/readyz", "/app/version/check":
		return method == http.MethodGet || method == http.MethodHead
	default:
		return false
	}
}

func isSelfServiceAuthenticatedRoute(method, cleanPath string) bool {
	if method == http.MethodPost && cleanPath == "/auth/logout" {
		return true
	}
	if method == http.MethodGet && cleanPath == "/account/profile" {
		return true
	}
	if method == http.MethodGet && cleanPath == "/operating-entity/options" {
		return true
	}
	if (method == http.MethodPatch || method == http.MethodPost) && cleanPath == "/account/password" {
		return true
	}
	return false
}

func authMiddleware(ctx *svc.ServiceContext) rest.Middleware {
	return func(next http.HandlerFunc) http.HandlerFunc {
		return func(w http.ResponseWriter, r *http.Request) {
			cleanPath := path.Clean(r.URL.Path)
			writeJSON := func(body string) {
				w.Header().Set("Content-Type", "application/json; charset=utf-8")
				_, _ = w.Write([]byte(body))
			}

			if isPublicAuthWhitelist(r.Method, cleanPath) {
				next(w, r)
				return
			}

			// 提取用户id
			uid, _ := r.Context().Value("uid").(string)
			uid = strings.TrimSpace(uid)
			if uid == "" {
				writeJSON(`{"code": 401, "msg":"请登录"}`)
				return
			}

			// 已登出（吊销）的 token 一律拒绝。Redis 故障时放行并记录错误，避免缓存故障导致整个系统不可用。
			token := jwtx.ExtractToken(r.Header.Get("Authorization"))
			if token != "" && ctx != nil && ctx.Cache != nil {
				var revoked string
				revokeErr := ctx.Cache.GetCtx(r.Context(), jwtx.RevokedTokenKey(token), &revoked)
				switch {
				case revokeErr == nil:
					writeJSON(`{"code": 401, "msg":"登录已失效，请重新登录"}`)
					return
				case !errors.Is(revokeErr, mongo.ErrNoDocuments):
					logx.WithContext(r.Context()).Errorf("查询token吊销状态失败[user_%s]: %v", uid, revokeErr)
				}
				r = r.WithContext(context.WithValue(r.Context(), jwtx.ContextTokenKey, token))
			}

			// 校验用户当前状态与令牌版本（禁用、软删、改密、角色变更后旧 token 立即失效）
			uidObj, uidErr := primitive.ObjectIDFromHex(uid)
			if uidErr != nil {
				writeJSON(`{"code": 401, "msg":"登录已失效，请重新登录"}`)
				return
			}
			var currentUser struct {
				Status       string `bson:"status"`
				TokenVersion int64  `bson:"token_version"`
			}
			userErr := ctx.UserModel.FindOne(
				r.Context(),
				bson.M{"_id": uidObj},
				options.FindOne().SetProjection(bson.M{"status": 1, "token_version": 1}),
			).Decode(&currentUser)
			switch {
			case userErr == nil:
				if currentUser.Status != "启用" {
					writeJSON(`{"code": 401, "msg":"账号已禁用或已删除，请重新登录"}`)
					return
				}
				if token != "" && jwtx.TokenVersion(token) != currentUser.TokenVersion {
					writeJSON(`{"code": 401, "msg":"登录已失效，请重新登录"}`)
					return
				}
			case errors.Is(userErr, mongo.ErrNoDocuments):
				writeJSON(`{"code": 401, "msg":"账号不存在或已删除，请重新登录"}`)
				return
			default:
				logx.WithContext(r.Context()).Errorf("校验用户会话状态失败[user_%s]: %v", uid, userErr)
				writeJSON(`{"code": 500, "msg":"服务内部错误"}`)
				return
			}

			// 已认证且启用的用户始终允许退出登录与修改自身密码，避免普通角色未单独配置 Casbin 策略时被拒
			if isSelfServiceAuthenticatedRoute(r.Method, cleanPath) {
				next(w, r)
				return
			}

			// 权限校验（仅统计数据库处于“启用”状态的角色）
			permissionPath, permissionMethod := permissionx.Target(cleanPath, r.Method)
			has, err := ctx.EnforceEnabledRoles(r.Context(), uid, permissionPath, permissionMethod)
			if err != nil {
				logx.WithContext(r.Context()).Errorf("权限校验[user_%s][%s][%s]: %v", uid, r.Method, cleanPath, err)
				writeJSON(`{"code": 500, "msg":"服务内部错误"}`)
				return
			}
			if !has {
				logx.WithContext(r.Context()).Errorf("[user_%s]权限校验[%s][%s]不通过", uid, r.Method, cleanPath)
				writeJSON(`{"code": 403, "msg":"没有权限"}`)
				return
			}

			next(w, r)
		}
	}
}

func main() {
	flag.Parse()

	maintFlags := startupMaintenanceFlags{
		MigrateOnly:          *migrateOnly,
		PruneAutoIn:          *pruneAutoIn,
		PruneAutoInApply:     *pruneAutoInApply,
		PruneAutoInArchive:   *pruneAutoInArchive,
		PruneAutoInBatchSize: *pruneAutoInBatchSize,
		PruneAutoInRollback:  *pruneAutoInRollback,
	}
	if err := validateStartupMaintenanceFlags(maintFlags); err != nil {
		logx.Error(err)
		_, _ = os.Stderr.WriteString(fmt.Sprintf("参数校验失败: %v\n", err))
		os.Exit(2)
	}

	var c config.Config
	conf.MustLoad(*configFile, &c)
	if err := c.ValidateSecurity(); err != nil {
		logx.Must(err)
	}

	if maintFlags.PruneAutoIn || strings.TrimSpace(maintFlags.PruneAutoInRollback) != "" {
		svcCtx := svc.NewMongoOnlyServiceContext(c)
		defer func() {
			if svcCtx.DBClient != nil {
				shutCtx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
				defer cancel()
				_ = svcCtx.DBClient.Disconnect(shutCtx)
			}
		}()

		opCtx, cancel := context.WithTimeout(context.Background(), 10*time.Minute)
		defer cancel()

		var (
			report any
			opErr  error
		)
		if maintFlags.PruneAutoIn {
			report, opErr = inboundreceipt.PruneHistoricalAutoInReceipts(opCtx, svcCtx, inboundreceipt.AutoInPruneOptions{
				Apply:             maintFlags.PruneAutoInApply,
				ArchiveCollection: maintFlags.PruneAutoInArchive,
				BatchSize:         maintFlags.PruneAutoInBatchSize,
			})
		} else {
			report, opErr = inboundreceipt.RollbackPrunedAutoInReceipts(opCtx, svcCtx, inboundreceipt.AutoInRollbackOptions{
				Apply:             maintFlags.PruneAutoInApply,
				ArchiveCollection: maintFlags.PruneAutoInRollback,
				BatchSize:         maintFlags.PruneAutoInBatchSize,
			})
		}
		if report != nil {
			_ = writeMaintenanceJSONReport(report)
		}
		if opErr != nil {
			logx.Errorf("历史 AUTO_IN_ 维护任务失败: %v", opErr)
			_, _ = os.Stderr.WriteString(fmt.Sprintf("执行失败: %v\n", opErr))
			os.Exit(1)
		}
		return
	}

	if *migrateOnly {
		ctx := svc.NewServiceContextWithOptions(c, false)
		if ctx.Enforcer != nil {
			ctx.Enforcer.StopAutoLoadPolicy()
		}
		if ctx.DBClient != nil {
			shutCtx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
			defer cancel()
			_ = ctx.DBClient.Disconnect(shutCtx)
		}
		logx.Info("MongoDB 索引与权限目录迁移完成。")
		return
	}

	ctx := svc.NewServiceContextWithOptions(c, *skipInitIndexes)
	defer func() {
		materialdelivery.StopRebuildWorker()
		if ctx.Enforcer != nil {
			ctx.Enforcer.StopAutoLoadPolicy()
		}
		if ctx.DBClient != nil {
			shutCtx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
			defer cancel()
			_ = ctx.DBClient.Disconnect(shutCtx)
		}
	}()
	httpx.SetErrorHandlerCtx(func(ctx context.Context, err error) (int, any) {
		if err != nil {
			logx.WithContext(ctx).Errorf("http request error: %v", err)
		}
		return http.StatusBadRequest, types.BaseResponse{
			Code: http.StatusBadRequest,
			Msg:  "请求参数格式错误",
		}
	})

	baseRouter := app_version.NewDownloadRouter(router.NewRouter(), ctx)
	server := rest.MustNewServer(
		c.RestConf,
		rest.WithRouter(baseRouter),
		rest.WithNotFoundHandler(nil),
		rest.WithUnauthorizedCallback(func(w http.ResponseWriter, r *http.Request, err error) {
			if err != nil {
				logx.WithContext(r.Context()).Errorf("jwt unauthorized [%s %s]: %v", r.Method, r.URL.Path, err)
			}
			httpx.WriteJsonCtx(r.Context(), w, http.StatusUnauthorized, types.BaseResponse{
				Code: http.StatusUnauthorized,
				Msg:  "登录已过期，请重新登录",
			})
		}),
		rest.WithCors(),
	)
	defer server.Stop()

	handler.RegisterHandlers(server, ctx)
	server.AddRoutes([]rest.Route{
		{Method: http.MethodGet, Path: "/healthz", Handler: healthzHandler()},
		{Method: http.MethodGet, Path: "/readyz", Handler: readyzHandler(ctx, nil)},
	})
	server.AddRoute(
		rest.Route{
			Method:  http.MethodPost,
			Path:    "/app/version/upload",
			Handler: app_version.UploadHandler(ctx),
		},
		rest.WithJwt(c.Auth.AccessSecret),
		rest.WithMaxBytes(app_version.MaxUploadBytes(ctx)+(2<<20)),
		rest.WithTimeout(5*time.Minute),
	)

	// 全局请求追踪与慢请求监控中间件
	slowReqThreshold := time.Duration(c.Observability.SlowRequestMs) * time.Millisecond
	server.Use(requestTraceMiddleware(slowReqThreshold))
	// 全局鉴权与 RBAC 中间件
	server.Use(authMiddleware(ctx))

	logx.Infof("Starting server at %s:%d...", c.Host, c.Port)
	server.StartWithOpts(func(svr *http.Server) {
		svr.WriteTimeout = 10 * time.Minute
	})
}
